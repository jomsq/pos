using Api;
using Api.Auth;
using Api.Errors;
using Api.Hosting;
using Application;
using Application.Auth;
using Application.Common;
using Contracts.Common;
using Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// No-op unless the process really was started by the Windows service control manager, so
// dotnet watch, the tests and the Docker image are unaffected. Also wires Event Log logging.
if (OperatingSystem.IsWindows())
{
    builder.Services.AddWindowsService();
}

// Waits for PostgreSQL, migrates, seeds and bootstraps. Registered first so it is the first hosted service
// to start; the web server always starts after every hosted service, so nothing is served before it is done.
builder.Services.AddHostedService<DatabaseStartupService>();

builder.Services.AddOptions<JwtOptions>().BindConfiguration(JwtOptions.Section).ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<CorsSettings>().BindConfiguration(CorsSettings.Section);
builder.Services.AddOptions<ClientVersionSettings>().BindConfiguration(ClientVersionSettings.Section);

builder.Services.AddApplication();
builder.Services.AddInfrastructure();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddSingleton<IAccessTokenService, JwtTokenService>();

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();
builder.Services.AddControllers();
builder.Services.Replace(ServiceDescriptor.Singleton<IObjectModelValidator, DataAnnotationsObjectValidator>());
builder.Services.AddOpenApi();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) =>
    {
        var jwt = jwtOptions.Value;
        bearer.MapInboundClaims = false;
        bearer.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = JwtTokenService.SigningKey(jwt),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = PosClaims.Name,
            RoleClaimType = PosClaims.Role,
        };
    });

builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
    .AddPolicy(Policies.Owner, p => p.RequireRole(nameof(UserRole.Owner)))
    .AddPolicy(Policies.ManagerOrOwner, p => p.RequireRole(nameof(UserRole.Owner), nameof(UserRole.Manager)));

builder.Services.AddCors();
builder.Services.AddOptions<CorsOptions>().Configure<IOptions<CorsSettings>>((cors, settings) =>
    cors.AddDefaultPolicy(policy => policy
        .WithOrigins(settings.Value.AllowedOrigins)
        .AllowAnyMethod()
        .WithHeaders("Authorization", "Content-Type", "Accept", PosHeaders.TerminalKey)
        .WithExposedHeaders("Content-Disposition")));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

var inContainer = string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase);

// Hosting:HttpsRedirect=false for a plain-HTTP deployment bound to loopback; without it every
// request logs "failed to determine the https port for redirect".
if (!inContainer && app.Configuration.GetValue("Hosting:HttpsRedirect", true))
{
    app.UseHttpsRedirection();
}

// Serves the back office when src/Web has been published into wwwroot (see scripts/deploy-windows.ps1).
// UseBlazorFrameworkFiles sets the content types for _framework assets, including the ICU .dat
// globalization files that plain static files would reject. No-op in Docker: that image has no wwwroot.
app.UseBlazorFrameworkFiles();
// UseStaticFiles alone never serves a directory's default document, so without this "/" matches no
// endpoint at all and the fallback authorization policy below answers it with 401.
app.UseDefaultFiles();
app.UseStaticFiles();

// Explicit, and it must stay BELOW the static files above. Mapping endpoints without calling this
// makes WebApplication insert UseRouting at the very front of the pipeline, ahead of these
// middlewares; routing then matches the catch-all fallback for every non-/api path, and
// StaticFileMiddleware skips whenever an endpoint is already selected. The result is that no static
// file is served at all: /_framework/** dies in the isolated branch UseBlazorFrameworkFiles creates
// (it has no UseEndpoints of its own) and every other asset is answered with index.html.
app.UseRouting();

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

// The client apps poll this while the server is unreachable, to notice when it is back. No database
// call: it answers as soon as the web server listens, which is after migrations have finished.
app.MapGet("/api/health", () => Results.Ok()).AllowAnonymous();

// An unmatched /api path would otherwise reach no endpoint, and the fallback authorization policy
// applies to endpoint-less requests too, so it would answer 401. Controller attribute routes are
// more specific than this catch-all, so real endpoints still win.
app.Map("/api/{**rest}", () => Results.NotFound()).AllowAnonymous();

// The back office is a client-routed SPA, so unknown paths return index.html. AllowAnonymous is
// required: the fallback authorization policy above applies to endpoints, and this is one, so
// without it index.html answers 401 and the app never loads. The constraint keeps /api paths on the
// 404 above rather than serving them HTML.
app.MapFallbackToFile("{*path:regex(^(?!api/).*$)}", "index.html").AllowAnonymous();

// Migrations, seeding and the first-run bootstrap run in DatabaseStartupService, before the web server
// starts listening.
await app.RunAsync();

/// <summary>Entry point; public so integration tests can use WebApplicationFactory&lt;Program&gt;.</summary>
public partial class Program;
