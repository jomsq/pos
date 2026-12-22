using System.Net;
using System.Net.Http.Json;
using Contracts.Auth;
using Contracts.Common;
using Domain.Entities;
using FluentAssertions;
using Infrastructure.Seed;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

/// <summary>
/// Bootstrap:Owner:ResetPassword, the only way back in when the Owner can't sign in
/// (scripts/reset-owner-password.ps1). Its own class, so its own database: every test here changes
/// the Owner's password, which would race the sign-in tests in <see cref="ProductionBootstrapTests"/>.
/// </summary>
public sealed class OwnerPasswordResetTests(ProductionBootstrapFixture fixture) : IClassFixture<ProductionBootstrapFixture>
{
    private const string OwnerEmail = ProductionBootstrapFixture.OwnerEmail;

    [Fact]
    public async Task Reset_replaces_the_password_and_lifts_a_lockout()
    {
        await using (var scope = fixture.Api.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var owner = await users.FindByEmailAsync(OwnerEmail);
            await users.SetLockoutEndDateAsync(owner!, DateTimeOffset.UtcNow.AddHours(1));
        }

        var current = await CurrentPasswordHashAsync();
        await RunBootstrapAsync(Reset(OwnerEmail, "Recovered#2026a"));

        (await SignInAsync("Recovered#2026a")).Should().Be(HttpStatusCode.OK, "the lockout must be cleared too");
        (await CurrentPasswordHashAsync()).Should().NotBe(current);
    }

    [Fact]
    public async Task Reset_makes_the_old_password_stop_working()
    {
        await RunBootstrapAsync(Reset(OwnerEmail, "First#2026reset"));
        await RunBootstrapAsync(Reset(OwnerEmail, "Second#2026reset"));

        (await SignInAsync("First#2026reset")).Should().Be(HttpStatusCode.Unauthorized);
        (await SignInAsync("Second#2026reset")).Should().Be(HttpStatusCode.OK);
    }

    /// <summary>
    /// The bootstrap once trimmed passwords, which stores one nobody can type: a user whose password
    /// ends in a space is rejected at sign-in, forever.
    /// </summary>
    [Fact]
    public async Task Password_is_stored_exactly_as_configured_including_edge_spaces()
    {
        await RunBootstrapAsync(Reset(OwnerEmail, " Spaced#2026pw "));

        (await SignInAsync(" Spaced#2026pw ")).Should().Be(HttpStatusCode.OK);
        (await SignInAsync("Spaced#2026pw")).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Reset_also_re_hashes_the_pin_when_one_is_configured()
    {
        var pinBefore = await fixture.Api.WithDbAsync(db =>
            db.Users.Where(u => u.Email == OwnerEmail).Select(u => u.PinHash).SingleAsync());

        await RunBootstrapAsync(Reset(OwnerEmail, "WithPin#2026pw", pin: "9876"));

        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<AppUser>>();
        var owner = await users.FindByEmailAsync(OwnerEmail);
        owner!.PinHash.Should().NotBe(pinBefore);
        hasher.VerifyHashedPassword(owner, owner.PinHash!, "9876").Should().NotBe(PasswordVerificationResult.Failed);
    }

    [Fact]
    public async Task Reset_refuses_an_account_that_is_not_an_Owner_and_changes_nothing()
    {
        const string managerEmail = "manager@reset.test";
        await using (var scope = fixture.Api.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            if (await users.FindByEmailAsync(managerEmail) is null)
            {
                var manager = new AppUser
                {
                    Id = Guid.CreateVersion7(),
                    UserName = managerEmail,
                    Email = managerEmail,
                    EmailConfirmed = true,
                    DisplayName = "Manager",
                    Initials = "M",
                    Role = UserRole.Manager,
                    IsActive = true,
                    LockoutEnabled = true,
                    CreatedAt = DateTime.UtcNow,
                };
                (await users.CreateAsync(manager, "Manager#2026pw")).Succeeded.Should().BeTrue();
            }
        }

        var hashes = await AllPasswordHashesAsync();

        var act = () => RunBootstrapAsync(Reset(managerEmail, "Hijack#2026pw"));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*not an Owner account*");
        (await AllPasswordHashesAsync()).Should().Equal(hashes);
        (await fixture.Api.WithDbAsync(db => db.Users.SingleAsync(u => u.Email == managerEmail)))
            .Role.Should().Be(UserRole.Manager, "a reset must never promote anyone");
    }

    [Fact]
    public async Task Reset_rejects_a_password_identity_would_refuse_and_keeps_the_old_one()
    {
        var current = await CurrentPasswordHashAsync();

        var act = () => RunBootstrapAsync(Reset(OwnerEmail, "short"));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("Resetting the Owner password failed*");
        (await CurrentPasswordHashAsync()).Should().Be(current, "a rejected password must never leave the Owner with none");
    }

    [Fact]
    public async Task Without_the_flag_an_existing_owner_is_left_alone()
    {
        var current = await CurrentPasswordHashAsync();

        await RunBootstrapAsync(new Dictionary<string, string?>
        {
            ["Bootstrap:Owner:Email"] = OwnerEmail,
            ["Bootstrap:Owner:Password"] = "Ignored#2026pw",
            ["Bootstrap:Owner:Pin"] = "1111",
        });

        (await CurrentPasswordHashAsync()).Should().Be(current);
    }

    private static Dictionary<string, string?> Reset(string email, string password, string? pin = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Bootstrap:Owner:Email"] = email,
            ["Bootstrap:Owner:Password"] = password,
            ["Bootstrap:Owner:ResetPassword"] = "true",
        };
        if (pin is not null)
        {
            settings["Bootstrap:Owner:Pin"] = pin;
        }

        return settings;
    }

    /// <summary>Runs the bootstrap as a service start would, but with the given configuration.</summary>
    private async Task RunBootstrapAsync(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var bootstrap = ActivatorUtilities.CreateInstance<FirstRunBootstrap>(scope.ServiceProvider, (IConfiguration)configuration);
        await bootstrap.RunAsync();
    }

    private async Task<HttpStatusCode> SignInAsync(string password)
    {
        using var client = fixture.Api.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(OwnerEmail, password));
        return response.StatusCode;
    }

    private Task<string?> CurrentPasswordHashAsync() =>
        fixture.Api.WithDbAsync(db => db.Users.Where(u => u.Email == OwnerEmail).Select(u => u.PasswordHash).SingleAsync());

    private Task<List<string?>> AllPasswordHashesAsync() =>
        fixture.Api.WithDbAsync(db => db.Users.OrderBy(u => u.Id).Select(u => u.PasswordHash).ToListAsync());
}
