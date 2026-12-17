using Api.Auth;
using Application.Settings;
using Application.Users;
using Contracts.Common;
using Contracts.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Api.Controllers;

[ApiController]
[Route("api/settings")]
public sealed class SettingsController(ISettingsService settings) : ControllerBase
{
    [HttpGet("store")]
    public Task<StoreSettingsDto> GetStore(CancellationToken ct) => settings.GetStoreAsync(ct);

    /// <summary>Store name for the sign-in screens. Anonymous: it returns only what every receipt already shows.</summary>
    [AllowAnonymous]
    [HttpGet("branding")]
    public Task<StoreBrandingDto> GetBranding(CancellationToken ct) => settings.GetBrandingAsync(ct);

    [Authorize(Policy = Policies.Owner)]
    [HttpPut("store")]
    public Task<StoreSettingsDto> UpdateStore(StoreSettingsDto request, CancellationToken ct) => settings.UpdateStoreAsync(request, ct);

    [HttpGet("permissions")]
    public Task<IReadOnlyList<PermissionDto>> GetPermissions(CancellationToken ct) => settings.GetPermissionsAsync(ct);

    [Authorize(Policy = Policies.Owner)]
    [HttpPut("permissions")]
    public Task<IReadOnlyList<PermissionDto>> UpdatePermissions(UpdatePermissionsRequest request, CancellationToken ct) =>
        settings.UpdatePermissionsAsync(request, ct);
}

[ApiController]
[Route("api/users")]
[Authorize(Policy = Policies.Owner)]
public sealed class UsersController(IUserService users) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<UserDto>> List(CancellationToken ct) => users.ListAsync(ct);

    [HttpPost]
    public async Task<ActionResult<UserDto>> Create(CreateUserRequest request, CancellationToken ct)
    {
        var user = await users.CreateAsync(request, ct);
        return Created($"/api/users/{user.Id}", user);
    }

    [HttpPut("{id:guid}")]
    public Task<UserDto> Update(Guid id, UpdateUserRequest request, CancellationToken ct) => users.UpdateAsync(id, request, ct);

    [HttpPost("{id:guid}/reset-pin")]
    public async Task<IActionResult> ResetPin(Guid id, ResetPinRequest request, CancellationToken ct)
    {
        await users.ResetPinAsync(id, request, ct);
        return NoContent();
    }
}

[ApiController]
[Route("api/meta")]
public sealed class MetaController(IOptions<ClientVersionSettings> versions) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("client-version")]
    public ClientVersionDto ClientVersion() => new(versions.Value.Minimum, versions.Value.Latest);
}
