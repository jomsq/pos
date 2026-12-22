using System.Text.RegularExpressions;
using Application.Common;
using Contracts.Common;
using Domain.Entities;
using Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Infrastructure.Seed;

/// <summary>
/// Production first run: creates the first Owner and the first counter from the "Bootstrap" configuration
/// section, because neither can be created through the API (POST /api/users needs an Owner token and there
/// is no create-terminal endpoint). Does nothing unless the section is present, and never touches a database
/// that already has an Owner, so restarting the service cannot resurrect or reset an account. The one exception
/// is Bootstrap:Owner:ResetPassword=true, which resets that existing Owner's password (see ResetOwnerAsync).
/// Delete the section from configuration once the Owner exists.
/// </summary>
public sealed partial class FirstRunBootstrap(
    PosDbContext db,
    UserManager<AppUser> userManager,
    IPasswordHasher<AppUser> hasher,
    IConfiguration configuration,
    ILogger<FirstRunBootstrap> logger)
{
    public const string Section = "Bootstrap";

    public const string DefaultTerminalCode = "T-01";
    public const string DefaultTerminalName = "Counter 1";

    public async Task RunAsync(CancellationToken ct = default)
    {
        var section = configuration.GetSection(Section);
        if (!section.Exists())
        {
            return;
        }

        await EnsureOwnerAsync(section.GetSection("Owner"), ct);
        await EnsureTerminalAsync(section.GetSection("Terminal"), ct);
    }

    private async Task EnsureOwnerAsync(IConfigurationSection owner, CancellationToken ct)
    {
        if (!owner.Exists())
        {
            return;
        }

        if (await db.Users.AnyAsync(u => u.Role == UserRole.Owner, ct))
        {
            if (owner.GetValue<bool>("ResetPassword"))
            {
                await ResetOwnerAsync(owner);
            }
            else
            {
                logger.LogInformation("Bootstrap skipped: an Owner account already exists");
            }

            return;
        }

        var email = Required(owner, "Email");
        var password = RequiredPassword(owner);
        var pin = Required(owner, "Pin");
        var name = owner["Name"] is { Length: > 0 } configured ? configured.Trim() : "Owner";

        if (!PinPattern().IsMatch(pin))
        {
            throw new InvalidOperationException($"{Section}:Owner:Pin must be exactly 4 digits.");
        }

        var user = new AppUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            DisplayName = name,
            Initials = Names.Initials(name),
            Role = UserRole.Owner,
            IsActive = true,
            LockoutEnabled = true,
            CreatedAt = DateTime.UtcNow,
        };
        user.PinHash = hasher.HashPassword(user, pin);

        var result = await userManager.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Creating the bootstrap Owner failed: {Describe(result)}");
        }

        logger.LogWarning(
            "Bootstrap created the first Owner account ({Email}). Remove the {Section} configuration section now.",
            email,
            Section);
    }

    /// <summary>
    /// The only way back in when the Owner password is lost: no endpoint changes a password, and PIN sign-in
    /// needs a counter that only a signed-in Owner can register. Runs only with
    /// Bootstrap:Owner:ResetPassword=true, set in a file only Administrators can write, and only for an
    /// existing Owner: it never creates, promotes or touches any other account. Also clears a lockout, and
    /// re-hashes the PIN when one is configured.
    /// </summary>
    private async Task ResetOwnerAsync(IConfigurationSection owner)
    {
        var email = Required(owner, "Email");
        var password = RequiredPassword(owner);
        var pin = owner["Pin"] is { Length: > 0 } configuredPin ? configuredPin.Trim() : null;

        if (pin is not null && !PinPattern().IsMatch(pin))
        {
            throw new InvalidOperationException($"{Section}:Owner:Pin must be exactly 4 digits.");
        }

        var user = await userManager.FindByEmailAsync(email);
        if (user is null || user.Role != UserRole.Owner)
        {
            throw new InvalidOperationException(
                $"{Section}:Owner:ResetPassword is set, but {email} is not an Owner account. Nothing was changed.");
        }

        // Validate before removing anything, so a rejected password never leaves the Owner with none.
        foreach (var validator in userManager.PasswordValidators)
        {
            var check = await validator.ValidateAsync(userManager, user, password);
            if (!check.Succeeded)
            {
                throw new InvalidOperationException($"Resetting the Owner password failed: {Describe(check)}");
            }
        }

        if (pin is not null)
        {
            user.PinHash = hasher.HashPassword(user, pin);
        }

        // Remove then add rather than a reset token (there is no email channel to deliver one); this also
        // rotates the security stamp. Both save the same tracked user, so the PIN change above goes with them.
        var removed = await userManager.RemovePasswordAsync(user);
        var result = removed.Succeeded ? await userManager.AddPasswordAsync(user, password) : removed;
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Resetting the Owner password failed: {Describe(result)}");
        }

        await userManager.SetLockoutEndDateAsync(user, null);
        await userManager.ResetAccessFailedCountAsync(user);

        logger.LogWarning(
            "Bootstrap reset the Owner password for {Email}. Remove the {Section} configuration section now.",
            email,
            Section);
    }

    /// <summary>
    /// The counter the desktop app registers against. No key is issued here: the Owner issues one from
    /// /counter/register (POST /api/terminals/{id}/register), so no credential is ever written from config.
    /// OwnsSequence stays false; an offline-capable counter is a deliberate choice, made per terminal.
    /// </summary>
    private async Task EnsureTerminalAsync(IConfigurationSection terminal, CancellationToken ct)
    {
        if (await db.Terminals.AnyAsync(ct))
        {
            return;
        }

        var code = terminal["Code"] is { Length: > 0 } configuredCode ? configuredCode.Trim() : DefaultTerminalCode;
        var name = terminal["Name"] is { Length: > 0 } configuredName ? configuredName.Trim() : DefaultTerminalName;

        db.Terminals.Add(new Terminal
        {
            Id = Guid.CreateVersion7(),
            Code = code,
            Name = name,
            PaperWidth = PaperWidth.Mm58,
            AutoCut = true,
            DrawerViaPrinter = true,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Bootstrap created counter {TerminalCode} with no key; register it to issue one", code);
    }

    private static string Required(IConfigurationSection section, string key) =>
        section[key] is { Length: > 0 } value && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : throw new InvalidOperationException($"{Section}:{section.Key}:{key} is required to bootstrap the first Owner.");

    /// <summary>
    /// Never trimmed, unlike <see cref="Required"/>: a space at either end is part of the password the user
    /// types at sign-in, and trimming it here stores a password nobody can enter.
    /// </summary>
    private static string RequiredPassword(IConfigurationSection section) =>
        section["Password"] is { Length: > 0 } value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"{Section}:{section.Key}:Password is required to bootstrap the first Owner.");

    private static string Describe(IdentityResult result) =>
        string.Join("; ", result.Errors.Select(e => e.Description));

    [GeneratedRegex("^[0-9]{4}$")]
    private static partial Regex PinPattern();
}
