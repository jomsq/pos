using Application.Common;
using Contracts.Common;
using Contracts.Settings;
using Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Application.Users;

public interface IUserService
{
    Task<IReadOnlyList<UserDto>> ListAsync(CancellationToken ct);
    Task<UserDto> CreateAsync(CreateUserRequest request, CancellationToken ct);
    Task<UserDto> UpdateAsync(Guid id, UpdateUserRequest request, CancellationToken ct);
    Task ResetPinAsync(Guid id, ResetPinRequest request, CancellationToken ct);
}

public sealed class UserService(
    IAppDbContext db,
    UserManager<AppUser> userManager,
    PinChecker pinChecker,
    ICurrentUser currentUser,
    TimeProvider clock) : IUserService
{
    public async Task<IReadOnlyList<UserDto>> ListAsync(CancellationToken ct)
    {
        var users = await db.Users.AsNoTracking().OrderBy(u => u.Role).ThenBy(u => u.DisplayName).ToListAsync(ct);
        return users.Select(ToDto).ToList();
    }

    public async Task<UserDto> CreateAsync(CreateUserRequest request, CancellationToken ct)
    {
        var email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
        if (email is not null && await userManager.FindByEmailAsync(email) is not null)
        {
            throw new ConflictException($"{email} is already used by another user.");
        }

        if (email is null != string.IsNullOrEmpty(request.Password))
        {
            throw new BadRequestException("password", "Email sign-in needs both an email and a password.");
        }

        var id = Guid.CreateVersion7();
        var user = new AppUser
        {
            Id = id,
            UserName = email ?? $"user-{id:N}",
            Email = email,
            EmailConfirmed = email is not null,
            DisplayName = request.DisplayName.Trim(),
            Initials = Names.Initials(request.DisplayName),
            Role = request.Role,
            IsActive = true,
            LockoutEnabled = true,
            CreatedAt = clock.GetUtcNow().UtcDateTime,
        };
        user.PinHash = pinChecker.Hash(user, request.Pin);

        var result = string.IsNullOrEmpty(request.Password)
            ? await userManager.CreateAsync(user)
            : await userManager.CreateAsync(user, request.Password);
        ThrowIfFailed(result);
        return ToDto(user);
    }

    public async Task<UserDto> UpdateAsync(Guid id, UpdateUserRequest request, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw new NotFoundException("User not found.");
        if (id == currentUser.UserId && (!request.IsActive || request.Role != user.Role))
        {
            throw new BadRequestException("role", "You cannot change your own role or deactivate yourself.");
        }

        user.DisplayName = request.DisplayName.Trim();
        user.Initials = Names.Initials(request.DisplayName);
        user.Role = request.Role;
        user.IsActive = request.IsActive;
        await db.SaveChangesAsync(ct);

        if (!user.IsActive)
        {
            await db.RefreshTokens.Where(t => t.UserId == id && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, clock.GetUtcNow().UtcDateTime), ct);
        }

        return ToDto(user);
    }

    public async Task ResetPinAsync(Guid id, ResetPinRequest request, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw new NotFoundException("User not found.");
        user.PinHash = pinChecker.Hash(user, request.Pin);
        user.PinFailedCount = 0;
        user.PinLockedUntil = null;
        await db.SaveChangesAsync(ct);
    }

    private static UserDto ToDto(AppUser u) => new(u.Id, u.DisplayName, u.Initials, u.Email, u.Role, u.IsActive, u.LastLoginAt);

    private static void ThrowIfFailed(IdentityResult result)
    {
        if (result.Succeeded)
        {
            return;
        }

        var error = result.Errors.First();
        if (error.Code is "DuplicateEmail" or "DuplicateUserName")
        {
            throw new ConflictException(error.Description);
        }

        throw new BadRequestException(error.Code.StartsWith("Password", StringComparison.Ordinal) ? "password" : "user", error.Description);
    }
}
