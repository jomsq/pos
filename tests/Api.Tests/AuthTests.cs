using System.Net;
using System.Net.Http.Json;
using Api.Tests.Infrastructure;
using Contracts.Auth;
using Contracts.Common;
using Contracts.Settings;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;

namespace Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class AuthTests(PosApiFactory factory)
{
    [Fact]
    public async Task Login_Owner_ReturnsTokensAndUser()
    {
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(PosApiFactory.OwnerEmail, PosApiFactory.OwnerPassword));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        auth!.AccessToken.Should().NotBeNullOrEmpty();
        auth.RefreshToken.Should().NotBeNullOrEmpty();
        auth.User.Role.Should().Be(UserRole.Owner);
        auth.ExpiresAt.Should().BeAfter(DateTime.UtcNow.AddMinutes(25));
    }

    [Fact]
    public async Task Login_WrongPassword_Unauthorized()
    {
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(PosApiFactory.OwnerEmail, "nope-nope-nope"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Login_Cashier_Forbidden()
    {
        using var owner = await factory.OwnerClientAsync();
        var email = $"cashier-{Guid.NewGuid():N}@minigrocery.local";
        var create = await owner.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Carla C.", email, "Cashier#2026pos", UserRole.Cashier, "4321"));
        create.StatusCode.Should().Be(HttpStatusCode.Created);

        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "Cashier#2026pos"));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task PinLogin_WithoutTerminalKey_Unauthorized()
    {
        var key = await factory.CreateTerminalAsync();
        var userId = await factory.CounterUserIdAsync(key, PosApiFactory.CashierName);

        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/pin-login", new PinLoginRequest(userId, PosApiFactory.CashierPin));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task PinLogin_PinNotFourDigits_BadRequestWithFieldError()
    {
        var key = await factory.CreateTerminalAsync();
        var userId = await factory.CounterUserIdAsync(key, PosApiFactory.CashierName);

        var response = await factory.TerminalClient(key).PostAsJsonAsync("/api/auth/pin-login", new PinLoginRequest(userId, "12"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem!.Errors.Should().ContainKey("pin");
    }

    [Fact]
    public async Task PinLogin_ValidPin_ReturnsTokenForCounter()
    {
        var key = await factory.CreateTerminalAsync();

        var (client, auth) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);

        auth.User.Role.Should().Be(UserRole.Cashier);
        var me = await client.GetFromJsonAsync<UserInfo>("/api/auth/me");
        me!.DisplayName.Should().Be(PosApiFactory.CashierName);
    }

    [Fact]
    public async Task PinLogin_FiveWrongPins_LocksUserFor5Minutes()
    {
        using var owner = await factory.OwnerClientAsync();
        var name = "Lock " + Guid.NewGuid().ToString("N")[..6];
        (await owner.PostAsJsonAsync("/api/users", new CreateUserRequest(name, null, null, UserRole.Cashier, "9999")))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        var key = await factory.CreateTerminalAsync();
        var userId = await factory.CounterUserIdAsync(key, name);
        using var client = factory.TerminalClient(key);

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
        {
            statuses.Add((await client.PostAsJsonAsync("/api/auth/pin-login", new PinLoginRequest(userId, "0000"))).StatusCode);
        }

        var afterLock = await client.PostAsJsonAsync("/api/auth/pin-login", new PinLoginRequest(userId, "9999"));

        statuses.Take(4).Should().AllBeEquivalentTo(HttpStatusCode.Unauthorized);
        statuses[4].Should().Be((HttpStatusCode)423);
        afterLock.StatusCode.Should().Be((HttpStatusCode)423);
        var problem = await afterLock.Content.ReadFromJsonAsync<ProblemDetails>();
        problem!.Status.Should().Be(423);
    }

    [Fact]
    public async Task Refresh_RotatesToken_OldTokenRejectedAndChainRevoked()
    {
        var client = factory.CreateClient();
        var login = await (await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest(PosApiFactory.OwnerEmail, PosApiFactory.OwnerPassword))).Content.ReadFromJsonAsync<AuthResponse>();

        var first = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(login!.RefreshToken));
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        var rotated = await first.Content.ReadFromJsonAsync<AuthResponse>();
        rotated!.RefreshToken.Should().NotBe(login.RefreshToken);

        var reuse = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(login.RefreshToken));
        reuse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Reusing the old token revoked the newer one too.
        var afterReuse = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(rotated.RefreshToken));
        afterReuse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_RevokesRefreshToken()
    {
        var client = factory.CreateClient();
        var login = await (await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest(PosApiFactory.OwnerEmail, PosApiFactory.OwnerPassword))).Content.ReadFromJsonAsync<AuthResponse>();
        client.DefaultRequestHeaders.Authorization = new("Bearer", login!.AccessToken);

        (await client.PostAsJsonAsync("/api/auth/logout", new LogoutRequest(login.RefreshToken))).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(login.RefreshToken))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Me_WithoutToken_Unauthorized()
    {
        var response = await factory.CreateClient().GetAsync("/api/auth/me");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ClientVersion_Anonymous_Ok()
    {
        var version = await factory.CreateClient().GetFromJsonAsync<ClientVersionDto>("/api/meta/client-version");

        version!.MinimumVersion.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Branding_Anonymous_ReturnsOnlyTheStoreName()
    {
        using var owner = await factory.OwnerClientAsync();
        var store = await owner.GetFromJsonAsync<StoreSettingsDto>("/api/settings/store");

        var response = await factory.CreateClient().GetAsync("/api/settings/branding");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        json.Should().Be($$"""{"storeName":"{{store!.StoreName}}"}""");
    }

    [Fact]
    public async Task StoreSettings_Anonymous_StillUnauthorized()
    {
        var response = await factory.CreateClient().GetAsync("/api/settings/store");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task UpdatePermissions_LoweringOwner_BadRequest()
    {
        using var owner = await factory.OwnerClientAsync();

        var response = await owner.PutAsJsonAsync("/api/settings/permissions", new UpdatePermissionsRequest(
            [new PermissionDto(UserRole.Owner, PermissionKey.EditProducts, PermissionMode.Denied)]));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
