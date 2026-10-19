using System.Net.Http.Headers;
using System.Net.Http.Json;
using Application.Email;
using Contracts.Auth;
using Contracts.Common;
using Domain.Entities;
using FluentAssertions;
using Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Testcontainers.PostgreSql;

namespace Api.Tests.Infrastructure;

/// <summary>The API running against a real PostgreSQL in Docker, migrated and seeded once per test run.</summary>
public sealed class PosApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string OwnerEmail = "owner@minigrocery.local";
    public const string OwnerPassword = "Owner#2026pos";
    public const string ManagerName = "Liza M.";
    public const string ManagerEmail = "liza@minigrocery.local";
    public const string ManagerPassword = "Manager#2026pos";
    public const string ManagerPin = "2222";
    public const string CashierName = "Ana R.";
    public const string CashierPin = "1234";

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:16-alpine").Build();

    /// <summary>Emails the API queued (nothing is sent; IEmailService is a substitute too).</summary>
    public RecordingEmailQueue Emails { get; } = new();

    public IEmailService EmailService { get; } = Substitute.For<IEmailService>();

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        _ = Server; // starts the host: migrations and seed run here
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _db.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", _db.GetConnectionString());
        builder.UseSetting("Jwt:Key", "integration-tests-signing-key-0123456789-abcdefghij");
        builder.UseSetting("Seed:Enabled", "true");
        builder.ConfigureTestServices(services =>
        {
            // Tests never call Mailtrap.
            services.RemoveAll<IEmailQueue>();
            services.AddSingleton<IEmailQueue>(Emails);
            services.RemoveAll<IEmailService>();
            services.AddSingleton(EmailService);
        });
    }

    public async Task<T> WithDbAsync<T>(Func<PosDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<PosDbContext>());
    }

    public Task<HttpClient> OwnerClientAsync() => EmailClientAsync(OwnerEmail, OwnerPassword);

    public Task<HttpClient> ManagerClientAsync() => EmailClientAsync(ManagerEmail, ManagerPassword);

    private async Task<HttpClient> EmailClientAsync(string email, string password)
    {
        var client = CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        response.EnsureSuccessStatusCode();
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }

    /// <summary>A new counter with its own key, so SI numbers and shifts are isolated per test.</summary>
    public async Task<string> CreateTerminalAsync(bool ownsSequence = false)
    {
        var id = Guid.NewGuid();
        await WithDbAsync(async db =>
        {
            db.Terminals.Add(new Terminal
            {
                Id = id,
                Code = "X-" + id.ToString("N")[..6],
                Name = "Test counter",
                MachineId = "MIN-TEST",
                SerialNo = "SN-TEST",
                PtuNo = "PTU-TEST",
                OwnsSequence = ownsSequence,
                CreatedAt = DateTime.UtcNow,
            });
            return await db.SaveChangesAsync();
        });

        using var owner = await OwnerClientAsync();
        var response = await owner.PostAsync($"/api/terminals/{id}/register", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<RegisterTerminalResponse>())!.TerminalKey;
    }

    public HttpClient TerminalClient(string terminalKey)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(PosHeaders.TerminalKey, terminalKey);
        return client;
    }

    public async Task<Guid> CounterUserIdAsync(string terminalKey, string displayName)
    {
        using var client = TerminalClient(terminalKey);
        var users = await client.GetFromJsonAsync<List<CounterUserDto>>("/api/terminals/current/users");
        return users!.Single(u => u.DisplayName == displayName).Id;
    }

    /// <summary>Signs a user in with their PIN on the given counter and returns a client carrying the token and key.</summary>
    public async Task<(HttpClient Client, AuthResponse Auth)> PinClientAsync(string terminalKey, string displayName, string pin)
    {
        var client = TerminalClient(terminalKey);
        var userId = await CounterUserIdAsync(terminalKey, displayName);
        var response = await client.PostAsJsonAsync("/api/auth/pin-login", new PinLoginRequest(userId, pin));
        response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync());
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (client, auth);
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<PosApiFactory>
{
    public const string Name = "api";
}
