using System.Net;
using System.Net.Http.Json;
using Application.Common;
using Application.Email;
using Contracts.Auth;
using Contracts.Common;
using FluentAssertions;
using Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Testcontainers.PostgreSql;

namespace Api.Tests;

/// <summary>
/// The no-Docker production first run (docs/running-windows.md): migrations apply without
/// Seed:Enabled, no sample data lands, and the Bootstrap section creates the one Owner and the one
/// counter that no endpoint can create.
/// </summary>
public sealed class ProductionBootstrapTests(ProductionBootstrapFixture fixture) : IClassFixture<ProductionBootstrapFixture>
{
    [Fact]
    public async Task Migrations_apply_without_Seed_Enabled()
    {
        var pending = await fixture.Api.WithDbAsync(db => db.Database.GetPendingMigrationsAsync());

        pending.Should().BeEmpty();
    }

    [Fact]
    public async Task Creates_exactly_one_owner_and_no_sample_users()
    {
        var users = await fixture.Api.WithDbAsync(db => db.Users.ToListAsync());

        users.Should().ContainSingle();
        users[0].Role.Should().Be(UserRole.Owner);
        users[0].Email.Should().Be(ProductionBootstrapFixture.OwnerEmail);
        users[0].PinHash.Should().NotBeNull("the Owner must be able to PIN-login at the counter");
    }

    [Fact]
    public async Task Bootstrap_owner_can_sign_in()
    {
        using var client = fixture.Api.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(ProductionBootstrapFixture.OwnerEmail, ProductionBootstrapFixture.OwnerPassword));

        response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync());
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        auth!.AccessToken.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Creates_one_unregistered_counter()
    {
        var terminals = await fixture.Api.WithDbAsync(db => db.Terminals.ToListAsync());

        terminals.Should().ContainSingle();
        terminals[0].Code.Should().Be(ProductionBootstrapFixture.TerminalCode);
        terminals[0].KeyHash.Should().BeNull("the Owner issues the key from /counter/register");
        terminals[0].OwnsSequence.Should().BeFalse();
    }

    [Fact]
    public async Task Seeds_what_production_needs_and_nothing_else()
    {
        await fixture.Api.WithDbAsync(async db =>
        {
            (await db.StoreSettings.CountAsync()).Should().Be(1);
            (await db.RolePermissions.CountAsync()).Should().Be(PermissionDefaults.All().Count());
            (await db.Wallets.CountAsync()).Should().Be(3);
            (await db.Wallets.AllAsync(w => w.Balance == 0m)).Should().BeTrue();

            (await db.Products.CountAsync()).Should().Be(0, "a production database starts with no catalog");
            (await db.Suppliers.CountAsync()).Should().Be(0);
            (await db.PurchaseOrders.CountAsync()).Should().Be(0);
            return true;
        });
    }

    [Fact]
    public async Task Restarting_does_not_reset_the_owner()
    {
        // The Owner changes their password after first run; a later service start must not undo that.
        var hashBefore = await fixture.Api.WithDbAsync(db => db.Users
            .Where(u => u.Email == ProductionBootstrapFixture.OwnerEmail)
            .Select(u => u.PasswordHash)
            .SingleAsync());

        await using var restarted = new ProductionApiFactory(fixture.ConnectionString);
        _ = restarted.Server;

        var users = await restarted.WithDbAsync(db => db.Users.ToListAsync());
        users.Should().ContainSingle();
        users[0].PasswordHash.Should().Be(hashBefore);
        (await restarted.WithDbAsync(db => db.Terminals.CountAsync())).Should().Be(1);
    }

    [Fact]
    public async Task Unknown_api_route_is_not_shadowed_by_the_spa_fallback()
    {
        using var client = fixture.Api.CreateClient();

        var response = await client.GetAsync("/api/does-not-exist");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.Should().NotBe("text/html");
    }

    /// <summary>The apps poll this, with no token and no terminal key, to notice the server is back.</summary>
    [Fact]
    public async Task Health_answers_without_a_token()
    {
        using var client = fixture.Api.CreateClient();

        var response = await client.GetAsync("/api/health");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>
    /// "/" must not be answered by the fallback authorization policy. The test host has no wwwroot
    /// (the Blazor assets only exist in a publish), so this cannot assert 200 — but 401 here is
    /// exactly the regression that once shipped, when routing pre-empted the static file
    /// middleware and left "/" with no endpoint. Full static-file coverage is in
    /// scripts/smoke-test.ps1, which runs against the deployed service.
    /// </summary>
    [Fact]
    public async Task Root_is_not_answered_with_401()
    {
        using var client = fixture.Api.CreateClient();

        var response = await client.GetAsync("/");

        response.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Protected_endpoints_still_require_a_token()
    {
        using var client = fixture.Api.CreateClient();

        var response = await client.GetAsync("/api/settings/store");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}

/// <summary>One PostgreSQL container and one production-style host for the whole class.</summary>
public sealed class ProductionBootstrapFixture : IAsyncLifetime
{
    public const string OwnerEmail = "owner@bootstrap.test";
    public const string OwnerPassword = "Bootstrap#2026pos";
    public const string OwnerPin = "4321";
    public const string TerminalCode = "T-09";

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:16-alpine").Build();

    public ProductionApiFactory Api { get; private set; } = null!;

    public string ConnectionString => _db.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        Api = new ProductionApiFactory(ConnectionString);
        _ = Api.Server; // starts the host: migrations, the production seed and the bootstrap run here
    }

    public async Task DisposeAsync()
    {
        await Api.DisposeAsync();
        await _db.DisposeAsync();
    }
}

/// <summary>The API booted the way the Windows service boots it: Production, no sample data, Bootstrap set.</summary>
public sealed class ProductionApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("ConnectionStrings:Default", connectionString);
        builder.UseSetting("Jwt:Key", "production-bootstrap-signing-key-0123456789-abcdefghij");
        builder.UseSetting("Hosting:HttpsRedirect", "false");
        builder.UseSetting("Bootstrap:Owner:Email", ProductionBootstrapFixture.OwnerEmail);
        builder.UseSetting("Bootstrap:Owner:Password", ProductionBootstrapFixture.OwnerPassword);
        builder.UseSetting("Bootstrap:Owner:Pin", ProductionBootstrapFixture.OwnerPin);
        builder.UseSetting("Bootstrap:Terminal:Code", ProductionBootstrapFixture.TerminalCode);
        builder.ConfigureTestServices(services =>
        {
            // Tests never call Mailtrap.
            services.RemoveAll<IEmailQueue>();
            services.AddSingleton(Substitute.For<IEmailQueue>());
            services.RemoveAll<IEmailService>();
            services.AddSingleton(Substitute.For<IEmailService>());
        });
    }

    public async Task<T> WithDbAsync<T>(Func<PosDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<PosDbContext>());
    }
}
