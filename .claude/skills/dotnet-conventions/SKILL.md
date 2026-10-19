---
name: dotnet-conventions
description: C# and ASP.NET Core conventions for the backend projects (Api, Application, Domain, Infrastructure) and src/Contracts, including PostgreSQL and JWT rules. Use when writing or reviewing backend code.
---
# .NET Conventions

## Structure (Clean Architecture)
- src/Contracts       request/response DTOs, shared enums. No dependencies on other projects or heavy packages.
- src/Domain          entities, enums, domain logic
- src/Application     services, validators, interfaces (references Domain, Contracts)
- src/Infrastructure  EF Core DbContext, configurations, migrations, external services (email)
- src/Api             controllers, middleware, Program.cs
- tests/              xUnit test projects

## Rules
- .NET 10, nullable reference types enabled, warnings treated seriously.
- PascalCase for public members, _camelCase for private fields.
- DTOs are records in src/Contracts. Basic validation as DataAnnotations on request DTOs (shared with the UI);
  rules needing the database or other services use FluentValidation in Application.
- Enums in Contracts are serialized as strings: [JsonConverter(typeof(JsonStringEnumConverter<T>))].
- Register services with dependency injection in Program.cs.
- Global exception middleware returns ProblemDetails.
- Logging with ILogger<T>; never log passwords, tokens, or API keys.
- Use the Options pattern (IOptions<T>) for config sections like Jwt, Mailtrap, and Cors.
- CORS allowed origins come from Cors:AllowedOrigins (needed only for the web app; the desktop app is not affected).

## PostgreSQL (EF Core + Npgsql)
- Package: Npgsql.EntityFrameworkCore.PostgreSQL
- Register: `options.UseNpgsql(config.GetConnectionString("Default"))`
- Snake_case names via EFCore.NamingConventions: `.UseSnakeCaseNamingConvention()`
- Dates: timestamptz; always use DateTime.UtcNow.
- Use AsNoTracking() for read-only queries.
- Case-insensitive search: `EF.Functions.ILike(x.Name, "%" + term + "%")`
- Add indexes in entity configuration for columns used in WHERE or ORDER BY.
- Use jsonb only for truly flexible data, not to avoid designing tables.
- Never edit a migration that has already been applied; create a new one.

## Auth (JWT + refresh tokens)
- ASP.NET Core Identity for users, JWT bearer for API access.
- Short-lived access tokens (15-60 min); signing key from config Jwt:Key.
- Refresh tokens: random, stored hashed in the database, rotated on every use, revocable on logout.
- Protect endpoints with [Authorize]; mark public ones explicitly with [AllowAnonymous].
- Always check that the current user owns the data they request.
