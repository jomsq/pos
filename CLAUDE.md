# Project Overview
Mini Grocery POS: a point-of-sale for Philippine mini groceries. The counter app (Windows desktop + web) handles PIN login, shifts, checkout with wholesale price tiers, SC/PWD discounts, BIR receipts on ESC/POS printers, and X-readings. The responsive web back office manages products, settings and permissions.
- Design source: claude.ai canvas https://claude.ai/artifact/VWjWoW9mfow8bLn1DC9JVK (phase plan in docs/, API spec in docs/phase1-api.md)
- All price/VAT/discount math lives in src/Pricing (shared by API and UI). Never duplicate it.

## Stack
- UI: Blazor, shared Razor Class Library in /src/UI (pages, components, layouts, client services)
  - Web host: Blazor WebAssembly in /src/Web, served by nginx in Docker
  - Desktop host: .NET MAUI Blazor Hybrid in /src/Desktop (Windows + macOS laptops, installed app)
- Shared contracts: /src/Contracts (DTOs used by the API AND both UIs; no other dependencies)
- Backend: ASP.NET Core Web API (.NET 10), Clean Architecture in /src/Api, /src/Application, /src/Domain, /src/Infrastructure
- Database: PostgreSQL 16 via EF Core (Npgsql provider)
- Email: Mailtrap Email API (official Mailtrap .NET SDK)
- Auth: JWT access tokens + refresh tokens (ASP.NET Core Identity for users)
- Runtime: Docker + docker compose for db, api, and web (see the docker skill)
  The Desktop app is NOT in Docker; it runs on the laptop and calls the API.

## Solution layout
- src/Contracts        DTOs and enums shared by API, Web, Desktop
- src/Pricing          pure tier/VAT/discount/EAN-13/cash math (depends on Contracts only; used by Application and UI)
- src/Domain           entities, domain logic
- src/Application      services, validators, interfaces
- src/Infrastructure   EF Core, migrations, Mailtrap
- src/Api              controllers, middleware, Program.cs
- src/UI               all Blazor pages/components + API client services (Razor Class Library)
- src/Web              Blazor WebAssembly host (startup + browser-specific services only)
- src/Desktop          MAUI Blazor Hybrid host (startup + desktop-specific services only)
- tests/               Application.Tests, Api.Tests, UI.Tests (bUnit)
- docker/              Dockerfiles and nginx template

## Prerequisites
- .NET 10 SDK, Docker, EF tools (`dotnet tool install --global dotnet-ef`)
- Desktop work only: `dotnet workload install maui` (Windows or macOS; MAUI does not build on Linux)

## Docker (main way to run the backend and web app)
- First time: copy .env.example to .env and fill in values.
- Start all: `docker compose up -d --build`
  - Web:  http://localhost:3000
  - API:  http://localhost:5000
  - DB:   localhost:5432
- Logs: `docker compose logs -f api`
- Stop: `docker compose down`
- Reset database (deletes data): `docker compose down -v`

## Production on one Windows PC (no Docker)
- One box runs PostgreSQL, the API, the back office and the counter app; see docs/running-windows.md.
- The API serves the published Blazor app from its own wwwroot, so there is no nginx and no CORS.
- Migrations run on every start. Sample data stays behind Development or `Seed:Enabled`.
- The first Owner and counter come from the `Bootstrap` config section (FirstRunBootstrap); no endpoint can create them.
- Deploy: `powershell -ExecutionPolicy Bypass -File scripts/deploy-windows.ps1`.
- First-time service setup (elevated): `scripts/setup-windows-service.ps1`.
- Verify a deploy: `scripts/smoke-test.ps1` (tests can't: the test host has no wwwroot).
- Owner locked out: `scripts/reset-owner-password.ps1` (elevated); there is no other password reset.
- Shared helpers for these scripts live in `scripts/windows-common.ps1`, so the password rules stay in one place.

## Desktop app
- Start backend first: `docker compose up -d db api`
- Windows: `dotnet build src/Desktop -t:Run -f net10.0-windows10.0.19041.0`
- macOS:   `dotnet build src/Desktop -t:Run -f net10.0-maccatalyst`
- Or run the Desktop project from Visual Studio / Rider.
- In Debug it uses http://localhost:5000 (see the desktop-app skill).

## Hot-reload development
- Start only the database: `docker compose up -d db`
- API: `dotnet watch --project src/Api`
- Web: `dotnet watch --project src/Web` (fixed at http://localhost:5100 in src/Web/Properties/launchSettings.json)
- Local secrets for running the API outside Docker (run once):
  - `dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Database=appdb;Username=postgres;Password=dev" --project src/Api`
  - `dotnet user-secrets set "Mailtrap:ApiToken" "<your-token>" --project src/Api`
  - `dotnet user-secrets set "Jwt:Key" "<long-random-string>" --project src/Api`

## Commands
- Build: `dotnet build` (on Linux/CI without MAUI, build projects individually and skip src/Desktop)
- Test: `dotnet test`
- Format check: `dotnet format --verify-no-changes`
- New migration: `dotnet ef migrations add <Name> --project src/Infrastructure --startup-project src/Api`
- Apply migrations: `dotnet ef database update --project src/Infrastructure --startup-project src/Api`

## Agents
- planner: before any large feature (plans only, no code)
- blazor-dev: UI work in /src/UI, /src/Web, /src/Desktop
- backend-dev: API work in /src/Api, Application, Domain, Infrastructure
- database: entities, migrations, slow queries
- test-writer: tests after a feature is built
- code-reviewer: before every commit
- security-reviewer: before releases and after auth/email/dependency changes
- debugger: errors, failing tests, containers or apps that won't start
- refactor: cleanup, only when tests exist
- devops: Docker, CI/CD, desktop packaging
- docs-writer: after features are finished

## Typical workflow
planner -> database (if schema changes) -> backend-dev (Contracts first) -> blazor-dev
-> test-writer -> code-reviewer -> security-reviewer (if sensitive) -> docs-writer

## Rules
- Never commit secrets. Use .env for Docker, user-secrets for local runs, and a secret store in production.
- Nothing secret goes in src/UI, src/Web, or src/Desktop: WebAssembly DLLs and desktop installers can be decompiled.
- Every feature needs tests (backend + bUnit for UI components).
- API and UI follow the api-contract skill; DTOs live only in src/Contracts.
- Installed desktop apps update slowly, so API changes must stay backward compatible.
