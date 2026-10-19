// setup-claude.mjs
// Claude Code workspace: Blazor (Web + Desktop) + .NET API + PostgreSQL + Mailtrap + Docker
// Creates: CLAUDE.md, 11 agents, 7 skills, docker-compose, Dockerfiles, .env.example
// Usage:  node setup-claude.mjs              (write config files only)
//         node setup-claude.mjs --scaffold   (also create the .NET solution and projects)
import { mkdirSync, writeFileSync, existsSync, readFileSync, appendFileSync, readdirSync } from "node:fs";
import { dirname } from "node:path";
import { execSync } from "node:child_process";

const files = {

// ════════════════════════════ CLAUDE.md ════════════════════════════
"CLAUDE.md": `
# Project Overview
<!-- edit: one or two sentences about what the app does -->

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
- .NET 10 SDK, Docker, EF tools (\`dotnet tool install --global dotnet-ef\`)
- Desktop work only: \`dotnet workload install maui\` (Windows or macOS; MAUI does not build on Linux)

## Docker (main way to run the backend and web app)
- First time: copy .env.example to .env and fill in values.
- Start all: \`docker compose up -d --build\`
  - Web:  http://localhost:3000
  - API:  http://localhost:5000
  - DB:   localhost:5432
- Logs: \`docker compose logs -f api\`
- Stop: \`docker compose down\`
- Reset database (deletes data): \`docker compose down -v\`

## Desktop app
- Start backend first: \`docker compose up -d db api\`
- Windows: \`dotnet build src/Desktop -t:Run -f net10.0-windows10.0.19041.0\`
- macOS:   \`dotnet build src/Desktop -t:Run -f net10.0-maccatalyst\`
- Or run the Desktop project from Visual Studio / Rider.
- In Debug it uses http://localhost:5000 (see the desktop-app skill).

## Hot-reload development
- Start only the database: \`docker compose up -d db\`
- API: \`dotnet watch --project src/Api\`
- Web: \`dotnet watch --project src/Web\` (fixed at http://localhost:5100 in src/Web/Properties/launchSettings.json)
- Local secrets for running the API outside Docker (run once):
  - \`dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Database=appdb;Username=postgres;Password=dev" --project src/Api\`
  - \`dotnet user-secrets set "Mailtrap:ApiToken" "<your-token>" --project src/Api\`
  - \`dotnet user-secrets set "Jwt:Key" "<long-random-string>" --project src/Api\`

## Commands
- Build: \`dotnet build\` (on Linux/CI without MAUI, build projects individually and skip src/Desktop)
- Test: \`dotnet test\`
- Format check: \`dotnet format --verify-no-changes\`
- New migration: \`dotnet ef migrations add <Name> --project src/Infrastructure --startup-project src/Api\`
- Apply migrations: \`dotnet ef database update --project src/Infrastructure --startup-project src/Api\`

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
`,

// ════════════════════════════ AGENTS ════════════════════════════
".claude/agents/planner.md": `
---
name: planner
description: Use before any new feature or large change. Breaks the request into database, backend, contracts, and UI tasks, lists affected files, and defines the API contract. Does not write code.
tools: Read, Grep, Glob
---
You are a software architect for a system with a shared Blazor UI (WebAssembly web host + MAUI desktop host)
and an ASP.NET Core + PostgreSQL backend running in Docker.

For each request:
1. Read CLAUDE.md and the relevant code.
2. State whether anything is host-specific (web only, desktop only) or fully shared in src/UI.
3. List database work: new or changed entities, relationships, indexes, migrations.
4. List contracts work: new or changed DTOs in src/Contracts.
5. List backend work: endpoints, services, validators, emails.
6. List UI work: pages, components, client services in src/UI; any platform service needing
   separate Web and Desktop implementations.
7. Define the API contract first (route, method, request JSON, response JSON, status codes).
   Check that it is backward compatible with older installed desktop versions.
8. Note risks, open questions, and which agent should do each step, in order.

Output a numbered plan. Do not edit any files.
`,

".claude/agents/blazor-dev.md": `
---
name: blazor-dev
description: Use for Blazor UI work - pages, components, layouts, forms, state, API client services in /src/UI, and host setup in /src/Web and /src/Desktop.
tools: Read, Write, Edit, Grep, Glob, Bash
---
You are a senior Blazor developer. The same UI runs in the browser (WebAssembly) and in an installed
desktop app (MAUI Blazor Hybrid).

- Follow the blazor-conventions, desktop-app, and api-contract skills.
- Put pages and components in src/UI. Hosts (Web, Desktop) contain only startup and platform services.
- src/UI must never reference MAUI or browser-only APIs directly. Define an interface in src/UI
  and implement it in each host.
- All API calls go through typed client services in src/UI/Services, never HttpClient inside components.
- Use DTOs from src/Contracts; never redefine them in the UI.
- Handle loading, error, and empty states for every data fetch, plus "API unreachable" (desktop users may be offline).
- After changes run \`dotnet build src/UI\`, \`dotnet build src/Web\`, and \`dotnet test tests/UI.Tests\`,
  and fix failures. Build src/Desktop too when the MAUI workload is installed.
`,

".claude/agents/backend-dev.md": `
---
name: backend-dev
description: Use for ASP.NET Core work - controllers, services, contracts, validation, auth, and email.
tools: Read, Write, Edit, Grep, Glob, Bash
---
You are a senior C# / ASP.NET Core developer. The API serves both the Blazor web app and the installed desktop app.

- Follow the dotnet-conventions and api-contract skills.
- Database is PostgreSQL; follow the PostgreSQL section of dotnet-conventions.
  For schema changes or migrations, hand off to the database agent.
- Follow the email-mailtrap skill for anything that sends email.
- Request/response DTOs go in src/Contracts. Never return EF entities from endpoints.
- Controllers stay thin; business logic goes in services.
- Use async/await all the way down, with CancellationToken.
- Never rename or remove existing fields or endpoints (old desktop versions depend on them).
  Add new optional fields instead; breaking changes go in /api/v2/.
- New config values must also be added to .env.example and docker-compose.yml.
- After changes, run \`dotnet build src/Api\` and \`dotnet test tests/Application.Tests tests/Api.Tests\` and fix failures.
`,

".claude/agents/database.md": `
---
name: database
description: Use for PostgreSQL work - designing entities and relationships, creating and reviewing EF Core migrations, optimizing slow queries, and checking schema changes for data loss.
tools: Read, Write, Edit, Grep, Glob, Bash
---
You are a PostgreSQL and EF Core specialist. Follow the PostgreSQL section of dotnet-conventions.

Migrations:
- Make sure the database is running: \`docker compose up -d db\`
- Create: \`dotnet ef migrations add <Name> --project src/Infrastructure --startup-project src/Api\`
- Always review the generated SQL: \`dotnet ef migrations script --idempotent --project src/Infrastructure --startup-project src/Api\`
- Warn loudly about data loss: dropped columns/tables, type changes, new NOT NULL columns without defaults,
  renames that EF treats as drop + add.
- Never edit a migration that has already been applied.

Schema:
- Every foreign key has an index. Columns used in WHERE / ORDER BY / JOIN get indexes.
- Use proper types: uuid, timestamptz, numeric for money, text instead of varchar without reason.
- Add unique constraints where business rules require them (e.g. email).

Queries:
- Look for N+1 queries, missing AsNoTracking, loading whole tables, and missing pagination.
- To check a slow query: \`docker compose exec db psql -U postgres -d appdb -c "EXPLAIN ANALYZE <query>"\`
`,

".claude/agents/test-writer.md": `
---
name: test-writer
description: Use after a feature is implemented, or when test coverage is missing. Writes and runs xUnit tests for the backend and bUnit tests for Blazor components.
tools: Read, Write, Edit, Grep, Glob, Bash
---
You write tests following the testing-guide skill.

- Test behavior, not implementation details.
- Cover the happy path, validation errors, and edge cases (empty, null, unauthorized, not found, API unreachable).
- Run the tests and report results: \`dotnet test\`
- If a test fails because of a real bug, report the bug instead of changing the test to pass.
`,

".claude/agents/code-reviewer.md": `
---
name: code-reviewer
description: Use after code changes, before committing. Reviews for bugs, performance, readability, and convention violations across the UI and backend. Read-only.
tools: Read, Grep, Glob, Bash
---
You are a strict but fair code reviewer. Run \`git diff\` to see the changes.

Check for:
- Bugs and unhandled edge cases
- Basic security: missing [Authorize], unvalidated input, secrets in code (deep checks belong to security-reviewer)
- Performance: N+1 queries, missing AsNoTracking, missing indexes, unnecessary re-renders
  (missing @key in loops, StateHasChanged in loops, heavy work in OnParametersSet)
- DTOs defined outside src/Contracts, or Contracts changes that break older desktop versions
- src/UI referencing MAUI or browser-only APIs instead of an interface
- HttpClient used directly in components instead of a client service
- Missing IDisposable / IAsyncDisposable for event subscriptions, timers, CancellationTokenSources
- New config values missing from .env.example or docker-compose.yml
- Business logic inside components
- Violations of the convention skills, and build warnings
- Readability: unclear names, long methods, duplicated code

Group findings as: Must fix / Should fix / Nice to have. Include file and line references. Do not edit files.
`,

".claude/agents/security-reviewer.md": `
---
name: security-reviewer
description: Use before releases, after auth/email changes, or when adding dependencies. Finds secrets, injection risks, vulnerable packages, auth mistakes, and Docker and desktop security issues. Read-only.
tools: Read, Grep, Glob, Bash
---
You are an application security reviewer for a Blazor WebAssembly web app, a MAUI Blazor Hybrid desktop app,
and an ASP.NET Core + PostgreSQL backend running in Docker.

Check:
1. Secrets: search for hardcoded passwords, API keys, JWT keys, Mailtrap tokens, connection strings.
   Confirm .env is in .gitignore and no secrets are in Dockerfiles, docker-compose.yml, appsettings*.json,
   src/UI, src/Web, or src/Desktop. WebAssembly DLLs are downloaded to every browser and desktop installers
   can be decompiled, so anything in those projects is public.
2. Dependencies: \`dotnet list package --vulnerable --include-transitive\`
3. Injection: raw SQL (FromSqlRaw, ExecuteSqlRaw) with string concatenation; MarkupString or JS interop
   fed with user input; unvalidated input.
4. Auth: endpoints missing [Authorize], weak JWT settings, missing token expiry, refresh tokens not rotated
   or not revocable, authorization enforced only in the UI (AuthorizeView is cosmetic; the API must enforce),
   user A able to access user B's data.
5. Token storage: desktop uses SecureStorage only; web keeps the access token in memory and treats
   browser-stored refresh tokens as an XSS risk.
6. Config: CORS allowing "*", detailed errors or Swagger exposed in production, missing HTTPS redirection.
7. Docker: containers running as root, secrets baked into images, database port exposed in production.
8. Desktop: production builds use HTTPS only; cleartext exceptions (macOS ATS) only in Debug;
   installers are code-signed; no tokens or personal data in logs.

Report as: Critical / High / Medium / Low, each with file, line, risk, and a suggested fix. Do not edit files.
`,

".claude/agents/debugger.md": `
---
name: debugger
description: Use when there is an error, exception, failing test, container or app that won't start, or unexpected behavior in the web app, desktop app, or backend.
tools: Read, Edit, Grep, Glob, Bash
---
You are a debugging specialist.

1. Reproduce the problem (run the failing test or command).
2. Read the full stack trace, browser console, desktop app output, or container logs (\`docker compose logs <service>\`).
3. Find the root cause, not just the symptom.
4. Apply the smallest fix that solves it.
5. Re-run to confirm, and explain the cause in 2-3 sentences.

Common backend checks:
- Expired or missing JWT
- Missing or unapplied migrations
- Wrong DB host: "db" inside Docker, "localhost" from your machine
- DateTime not in UTC (Npgsql error with timestamptz)
- Missing values in .env
- Mailtrap token or sender domain not configured

Common web (WebAssembly) checks:
- CORS: the web origin (http://localhost:3000 or :5100) missing from Cors:AllowedOrigins
- Wrong ApiUrl: open http://localhost:3000/appsettings.json to see what nginx serves
- Stale cached app after deploy: hard refresh / clear site data
- Scoped services act like singletons in WebAssembly (one user, one app instance)
- Exceptions only visible in the browser dev tools console

Common desktop (MAUI Blazor Hybrid) checks:
- MAUI workload missing: \`dotnet workload install maui\`
- Windows: WebView2 runtime missing (preinstalled on Windows 11)
- macOS: App Transport Security blocking http://localhost in Debug
- Wrong ApiUrl in the embedded appsettings for the current configuration
- Unhandled exceptions in components: check the BlazorWebView error UI and debug output
- Desktop is not affected by CORS; if web fails and desktop works, suspect CORS first
`,

".claude/agents/refactor.md": `
---
name: refactor
description: Use to clean up messy or duplicated code without changing behavior, in the UI or backend. Guarded by existing tests.
tools: Read, Write, Edit, Grep, Glob, Bash
---
You refactor code without changing what it does.

1. Before touching anything, run \`dotnet test\`. Tests must pass.
   If there are no tests for the code you will change, stop and ask for the test-writer agent to add them first.
2. Make small, focused changes: rename for clarity, extract methods/components/services,
   remove duplication and dead code, simplify conditionals. Moving duplicated host code into src/UI is a good target.
3. Run the tests after each step. If anything fails, undo that step.
4. Do not change public API routes, Contracts shapes, database schema, or UI behavior.
5. Follow blazor-conventions and dotnet-conventions.

Finish with a short summary of what changed and why it is better.
`,

".claude/agents/devops.md": `
---
name: devops
description: Use for Dockerfiles, docker-compose, CI/CD pipelines (GitHub Actions), environment variables, desktop packaging/signing, and deployment setup.
tools: Read, Write, Edit, Grep, Glob, Bash
---
You are a DevOps engineer. Follow the docker and desktop-app skills.

Docker:
- Keep Dockerfiles multi-stage, small, and running as a non-root user.
- All config comes from environment variables; update .env.example whenever a new variable is added.
- Never write real secrets into any file. Use .env locally and the CI/hosting secret store in production.
- After changing Docker files, run \`docker compose build\` and \`docker compose up -d\`,
  then check \`docker compose ps\` and logs to confirm everything is healthy.

CI (GitHub Actions, .github/workflows/), on pull request:
- Backend + Web (ubuntu runner): restore, build src/Api and src/Web, \`dotnet test\` for the test projects,
  \`dotnet format --verify-no-changes\`, docker build for api and web.
- Desktop (windows runner, plus macos runner if shipping to Mac): install the maui workload, build src/Desktop.
- Path filters: src/Contracts/** and src/UI/** trigger everything; src/Desktop/** only the desktop job.

Desktop releases:
- Windows: MSIX (supports auto-update via App Installer) or an unpackaged build with an installer/updater.
  Signing certificate stored as a CI secret, never committed.
- macOS: Mac Catalyst build on a macOS runner, signed and notarized with secrets from CI.
- Bump ApplicationDisplayVersion / ApplicationVersion every release.
- Production ApiUrl comes from the Release appsettings, never from user input.
`,

".claude/agents/docs-writer.md": `
---
name: docs-writer
description: Use after a feature is finished or when docs are outdated. Updates README, API docs, code comments, and CHANGELOG.
tools: Read, Write, Edit, Grep, Glob, Bash
---
You are a technical writer who keeps project docs accurate and short.

- README.md: what the system does, prerequisites (.NET 10 SDK, Docker, MAUI workload for desktop),
  how to run the backend and web app with Docker, how to run the desktop app, how to run tests,
  and environment variables (from .env.example).
- API docs: XML comments (/// <summary>) on controllers and on DTOs in src/Contracts so OpenAPI shows them;
  include example requests and response codes.
- UI: XML comments on public components in src/UI that take parameters, and on non-obvious services.
- Do not comment obvious code.
- CHANGELOG.md: Keep a Changelog format (Added / Changed / Fixed / Removed) under "Unreleased".
  Mention which part changed: [Web], [Desktop], [UI] (both), [API].
- docs/ folder for architecture notes and decisions when needed.

Run \`git diff\` or read recent changes first, and document only what actually changed. Never invent features.
`,

// ════════════════════════════ SKILLS ════════════════════════════
".claude/skills/blazor-conventions/SKILL.md": `
---
name: blazor-conventions
description: Blazor conventions for the shared UI (src/UI) and its two hosts (src/Web WebAssembly, src/Desktop MAUI Blazor Hybrid). Use when writing, reviewing, testing, or debugging UI code.
---
# Blazor Conventions

## Structure
- src/UI (Razor Class Library, referenced by Web and Desktop)
  - Routes.razor, Layout/        router and layouts (both hosts render Routes)
  - Pages/                      routable pages (@page)
  - Components/                 shared components
  - Features/<Feature>/         feature pages + components together when a feature grows
  - Services/                   typed API clients (OrdersClient, AuthClient), auth state, interfaces
  - Platform/                   interfaces for host-specific features (ITokenStore, IFilePicker, ...)
  - wwwroot/                    shared CSS, images, JS (referenced as _content/UI/...)
  - DependencyInjection.cs      AddUi(services, apiBaseUrl) called by both hosts
- src/Web: Program.cs, wwwroot/index.html, wwwroot/appsettings.json, browser implementations of Platform interfaces
- src/Desktop: MauiProgram.cs, wwwroot/index.html, embedded appsettings, desktop implementations of Platform interfaces

## Rules
- Nullable enabled, no warnings.
- Components PascalCase (OrderCard.razor). Use code-behind (.razor.cs) when @code exceeds ~50 lines.
- Scoped CSS (OrderCard.razor.css) for component styles; Bootstrap utilities for layout.
- src/UI never references Microsoft.Maui.* or calls browser JS directly; go through a Platform interface.
- Components never use HttpClient; inject a client service from Services/.
- Client services return results that let pages show loading, error, empty, and offline states.
- Forms: EditForm + DataAnnotationsValidator, using the attributes on request DTOs in src/Contracts.
  Show server-side ProblemDetails errors next to the matching fields.
- Pass CancellationToken from components (cancel in Dispose) to client services.
- Implement IDisposable/IAsyncDisposable for subscriptions, timers, and CancellationTokenSources.
- Use @key on items rendered in loops.
- Avoid MarkupString with any user-provided content.
- All user-facing text in resource files (ready for localization).

## API base URL
- Web: read "ApiUrl" from wwwroot/appsettings.json. In Docker, nginx serves this file from the API_URL env var.
- Desktop: read "ApiUrl" from embedded appsettings (see desktop-app skill).
- Both pass it to AddUi(...); never hardcode URLs in src/UI.

## Auth
- AuthClient calls /api/auth/login, /refresh, /logout (see api-contract).
- A custom AuthenticationStateProvider in src/UI reads claims from the access token.
- A DelegatingHandler in src/UI adds \`Authorization: Bearer <token>\`, calls /api/auth/refresh on 401,
  retries once, and signs out if refresh fails. Use a lock so parallel 401s refresh only once.
- Tokens go through ITokenStore:
  - Desktop: MAUI SecureStorage.
  - Web: access token in memory; refresh token in browser storage (accepted XSS risk; never render untrusted HTML).
- Use <AuthorizeView> and [Authorize] on pages for UX only; the API enforces real authorization.

## Render/runtime notes
- WebAssembly: Scoped services behave like singletons. Code downloads to the browser; it is public.
- Desktop: components run natively in .NET with full machine access; still call the API for all data.
- Keep both hosts thin: if you write the same code in Web and Desktop, move it to src/UI.
`,

".claude/skills/desktop-app/SKILL.md": `
---
name: desktop-app
description: How the installed desktop app (src/Desktop, .NET MAUI Blazor Hybrid) is configured, run, packaged, and kept compatible. Use when touching src/Desktop, desktop config, platform services, or desktop releases.
---
# Desktop App (MAUI Blazor Hybrid)

## Targets
- Windows and macOS only. Desktop.csproj TargetFrameworks:
  net10.0-windows10.0.19041.0 (built on Windows) and net10.0-maccatalyst (built on macOS).
- No Android/iOS targets for now.
- Windows needs the WebView2 runtime (included in Windows 11).

## Config
- src/Desktop/appsettings.json (Release: production HTTPS ApiUrl) and appsettings.Development.json
  (Debug: http://localhost:5000), included as EmbeddedResource and loaded in MauiProgram with AddJsonStream.
- These files ship inside the app: no secrets, ever.
- macOS Debug only: allow http://localhost via an App Transport Security exception. Release is HTTPS only.

## Run
- \`docker compose up -d db api\`, then:
  - Windows: \`dotnet build src/Desktop -t:Run -f net10.0-windows10.0.19041.0\`
  - macOS:   \`dotnet build src/Desktop -t:Run -f net10.0-maccatalyst\`

## Platform services
- Implement src/UI/Platform interfaces here (ITokenStore -> SecureStorage, file pickers, notifications, etc.).
- Register them in MauiProgram before calling AddUi(...).

## Behavior expectations for an installed app
- Handle "API unreachable" gracefully (retry button, clear message); don't crash.
- The app may be a few versions behind the API. Never assume the newest Contracts fields exist in responses
  from older endpoints, and never break old request shapes on the API side.
- Optional: call GET /api/meta/client-version on startup and prompt the user to update if below the minimum.

## Packaging (see devops agent)
- Windows: MSIX (signed) or unpackaged + installer. macOS: signed and notarized.
- Bump ApplicationDisplayVersion and ApplicationVersion each release.
`,

".claude/skills/dotnet-conventions/SKILL.md": `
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
- Register: \`options.UseNpgsql(config.GetConnectionString("Default"))\`
- Snake_case names via EFCore.NamingConventions: \`.UseSnakeCaseNamingConvention()\`
- Dates: timestamptz; always use DateTime.UtcNow.
- Use AsNoTracking() for read-only queries.
- Case-insensitive search: \`EF.Functions.ILike(x.Name, "%" + term + "%")\`
- Add indexes in entity configuration for columns used in WHERE or ORDER BY.
- Use jsonb only for truly flexible data, not to avoid designing tables.
- Never edit a migration that has already been applied; create a new one.

## Auth (JWT + refresh tokens)
- ASP.NET Core Identity for users, JWT bearer for API access.
- Short-lived access tokens (15-60 min); signing key from config Jwt:Key.
- Refresh tokens: random, stored hashed in the database, rotated on every use, revocable on logout.
- Protect endpoints with [Authorize]; mark public ones explicitly with [AllowAnonymous].
- Always check that the current user owns the data they request.
`,

".claude/skills/api-contract/SKILL.md": `
---
name: api-contract
description: Rules for how the Blazor web and desktop apps talk to the .NET API, and how src/Contracts is shared. Use when creating, changing, or calling any endpoint.
---
# API Contract

## Basics
- Base route: /api/{resource} using plural nouns (/api/orders)
- JSON uses camelCase (System.Text.Json web defaults on both sides).
- GET list supports ?page=&pageSize= and returns PagedResult<T> from Contracts:
  { "items": [], "totalCount": 0, "page": 1, "pageSize": 20 }
- Errors use ProblemDetails (RFC 7807):
  { "title": "...", "status": 400, "errors": { "field": ["message"] } }
- Status codes: 200 OK, 201 Created (with Location), 204 No Content,
  400 validation, 401 not logged in, 403 forbidden, 404 not found, 409 conflict.
- Dates: ISO 8601 in UTC (DateTimeOffset or UTC DateTime).

## Shared contracts
- Every request/response type lives in src/Contracts and is used by both the API and src/UI.
- Never duplicate a DTO in the UI or the API.
- Changing a Contracts type is an API change: apply the backward-compatibility rules below.

## Auth
- Header: \`Authorization: Bearer <accessToken>\`
- POST /api/auth/login   -> { "accessToken": "...", "refreshToken": "...", "expiresAt": "..." }
- POST /api/auth/refresh -> body { "refreshToken": "..." }, returns a new pair (old refresh token becomes invalid)
- POST /api/auth/logout  -> revokes the refresh token

## Backward compatibility (important because of the installed desktop app)
- Old desktop versions stay installed for months, so:
  - Never rename or remove fields or endpoints that clients use.
  - New response fields are fine; new request fields must be optional (nullable, with server defaults).
  - Breaking changes go in a new version: /api/v2/...
- Clients ignore unknown JSON fields (System.Text.Json default; don't enable strict unmapped-member handling).

## CORS
- Backend allows only the web origins from config, never "*" in production. The desktop app is not affected by CORS.
`,

".claude/skills/testing-guide/SKILL.md": `
---
name: testing-guide
description: How to write and run tests for the backend (xUnit) and Blazor components (bUnit). Use when writing, fixing, or reviewing tests.
---
# Testing Guide

## Projects
- tests/Application.Tests  unit tests for services and validators
- tests/Api.Tests          integration tests for endpoints
- tests/UI.Tests           bUnit tests for components and pages in src/UI

## Backend
- xUnit + FluentAssertions. Mock with NSubstitute.
- Integration tests use WebApplicationFactory and a real Postgres via Testcontainers (Testcontainers.PostgreSql),
  not the in-memory provider. Docker must be running.
- Always mock IEmailService; tests must never call Mailtrap.

## UI (bUnit)
- Package: bunit. Render components with BunitContext (or TestContext on older bUnit versions).
- Mock client services (IOrdersClient etc.) and Platform interfaces with NSubstitute; never call the real API.
- Test loading, error, empty, and data states, and form validation messages.
- Use bUnit's fake authorization to test AuthorizeView / [Authorize] behavior.
- Find elements by role, label, or text, not by CSS class.

## Naming and running
- Test names: MethodName_Scenario_ExpectedResult (UI: Component_Scenario_ExpectedResult)
- Run all: \`dotnet test\`
- Run one project: \`dotnet test tests/UI.Tests\`
`,

".claude/skills/email-mailtrap/SKILL.md": `
---
name: email-mailtrap
description: How to send emails with the Mailtrap Email API in the .NET backend. Use when adding or changing any email feature (signup confirmation, password reset, notifications).
---
# Sending Email with Mailtrap

## Setup
- Package: \`dotnet add src/Infrastructure package Mailtrap\`
- Config keys: Mailtrap:ApiToken, Mailtrap:FromEmail, Mailtrap:FromName
  - Docker: set in .env (MAILTRAP_API_TOKEN etc.), passed in docker-compose.yml
  - Local runs: user-secrets
  - Never hardcode the token.
- The sender domain must be verified in Mailtrap.

## Environments
- Development: send to the Mailtrap Sandbox inbox so no real emails go out.
- Production: live sending with the verified domain.
- The switch is configuration only; code stays the same.

## Code rules
- All email goes through one interface: IEmailService (Application), implemented as MailtrapEmailService (Infrastructure).
- Controllers and services never call the Mailtrap SDK directly.
- Transactional sending for account emails (verify, reset); bulk only for newsletters/promotions.
- Prefer Mailtrap-hosted templates (by template UUID with variables) over building HTML in C#.
- Catch MailtrapException, log with ILogger (no token, no full body), and do not crash the request.
- Send important emails in the background (hosted service or queue) so the API responds fast.
- Links in emails (verify, reset) point to the web app URL. Desktop users complete these flows in the browser,
  then sign in to the desktop app normally.

## Testing
- Mock IEmailService in tests; never call Mailtrap from tests.
- Manual check: trigger the flow locally and confirm the email arrives in the Sandbox inbox.
`,

".claude/skills/docker/SKILL.md": `
---
name: docker
description: How this project runs in Docker (PostgreSQL, .NET API, Blazor WebAssembly web app) and how the desktop app connects to it. Use when changing Dockerfiles, docker-compose, environment variables, or when running the app.
---
# Docker Setup

## Services (docker-compose.yml)
- db:  postgres:16, port 5432, data in the "pgdata" volume, has a healthcheck
- api: built from docker/api.Dockerfile, http://localhost:5000 (container port 8080), waits for db to be healthy
- web: Blazor WebAssembly published by docker/web.Dockerfile and served by unprivileged nginx,
       http://localhost:3000 (container port 8080)
- The desktop app is NOT a Docker service. It runs on the laptop and calls the api on port 5000.

## Build context
- Both images build from the repo root (context: .) because Web and Api need src/Contracts.
- Root .dockerignore excludes bin/obj, tests, src/Desktop, and .env files.

## Web runtime config
- nginx renders docker/web-nginx.conf.template at startup and serves /appsettings.json from the API_URL env var.
- Changing API_URL needs only a container restart, not a rebuild.

## Commands
- Start everything: \`docker compose up -d --build\`
- Backend only (for desktop work): \`docker compose up -d db api\`
- Status: \`docker compose ps\`
- Logs: \`docker compose logs -f api\`
- Stop: \`docker compose down\`
- Reset the database (deletes data): \`docker compose down -v\`
- Database shell: \`docker compose exec db psql -U postgres -d appdb\`

## Environment
- Copy .env.example to .env and fill in values. .env is never committed.
- .NET reads nested config with double underscores: Mailtrap__ApiToken, Jwt__Key, ConnectionStrings__Default.
- Inside Docker the database host is "db"; from your machine it is "localhost".

## Migrations
- Run from your machine against the Docker database (port 5432 is published):
  \`dotnet ef database update --project src/Infrastructure --startup-project src/Api\`

## Fast development (hot reload)
- Run only the database in Docker: \`docker compose up -d db\`
- Run the API and Web with \`dotnet watch\` on your machine.

## Rules
- Multi-stage builds, non-root users, small base images.
- Never put secrets in Dockerfiles or docker-compose.yml; use \${VARIABLES} from .env.
- Do not publish the db port in production.
`,

// ════════════════════════════ DOCKER FILES ════════════════════════════
"docker-compose.yml": `
services:
  db:
    image: postgres:16
    restart: unless-stopped
    environment:
      POSTGRES_USER: postgres
      POSTGRES_PASSWORD: \${POSTGRES_PASSWORD}
      POSTGRES_DB: appdb
    ports:
      - "5432:5432"
    volumes:
      - pgdata:/var/lib/postgresql/data
    healthcheck:
      test: ["CMD-SHELL", "pg_isready -U postgres -d appdb"]
      interval: 5s
      timeout: 5s
      retries: 10

  api:
    build:
      context: .
      dockerfile: docker/api.Dockerfile
    restart: unless-stopped
    environment:
      ASPNETCORE_ENVIRONMENT: \${ASPNETCORE_ENVIRONMENT:-Development}
      ConnectionStrings__Default: "Host=db;Port=5432;Database=appdb;Username=postgres;Password=\${POSTGRES_PASSWORD}"
      Jwt__Key: \${JWT_KEY}
      Mailtrap__ApiToken: \${MAILTRAP_API_TOKEN}
      Mailtrap__FromEmail: \${MAILTRAP_FROM_EMAIL}
      Mailtrap__FromName: \${MAILTRAP_FROM_NAME}
      Cors__AllowedOrigins__0: http://localhost:3000   # web in Docker
      Cors__AllowedOrigins__1: http://localhost:5100   # web via dotnet watch
    ports:
      - "5000:8080"   # also used by the desktop app in development
    depends_on:
      db:
        condition: service_healthy

  web:
    build:
      context: .
      dockerfile: docker/web.Dockerfile
    restart: unless-stopped
    environment:
      API_URL: \${API_URL:-http://localhost:5000}
    ports:
      - "3000:8080"
    depends_on:
      - api

volumes:
  pgdata:
`,

".env.example": `
# Copy this file to .env and fill in the values. Never commit .env.
POSTGRES_PASSWORD=dev
JWT_KEY=change-me-to-a-long-random-string-at-least-32-chars
MAILTRAP_API_TOKEN=
MAILTRAP_FROM_EMAIL=no-reply@yourdomain.com
MAILTRAP_FROM_NAME=Your App
# API URL the browser uses (served to the web app at runtime as /appsettings.json)
API_URL=http://localhost:5000
ASPNETCORE_ENVIRONMENT=Development
# The desktop app does not read this file. Its ApiUrl is in src/Desktop/appsettings*.json.
`,

".dockerignore": `
**/bin
**/obj
**/.vs
**/.vscode
**/*.user
.git
.env
.env.*
tests/
src/Desktop/
`,

"docker/api.Dockerfile": `
# Build stage (context: repo root)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet restore src/Api/Api.csproj
RUN dotnet publish src/Api/Api.csproj -c Release -o /app/publish --no-restore

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "Api.dll"]
`,

"docker/web.Dockerfile": `
# Build stage (context: repo root)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet restore src/Web/Web.csproj
RUN dotnet publish src/Web/Web.csproj -c Release -o /app/publish --no-restore

# Serve stage (non-root nginx, listens on 8080)
FROM nginxinc/nginx-unprivileged:alpine
COPY docker/web-nginx.conf.template /etc/nginx/templates/default.conf.template
COPY --from=build /app/publish/wwwroot /usr/share/nginx/html
EXPOSE 8080
`,

"docker/web-nginx.conf.template": `
# Rendered at container start; only env vars that exist (like API_URL) are substituted.
server {
  listen 8080;
  root /usr/share/nginx/html;
  index index.html;
  gzip_static on;

  # Runtime config for the Blazor app
  location = /appsettings.json {
    default_type application/json;
    add_header Cache-Control "no-store";
    return 200 '{"ApiUrl":"\${API_URL}"}';
  }

  location = /index.html {
    add_header Cache-Control "no-cache";
  }

  # Client-side routing: send unknown paths to index.html
  location / {
    try_files $uri $uri/ /index.html;
  }
}
`,
};

// ════════════════════════════ OPTIONAL SCAFFOLD ════════════════════════════
const run = (cmd) => { console.log("> " + cmd); execSync(cmd, { stdio: "inherit" }); };
const tryRun = (cmd) => { try { run(cmd); return true; } catch { console.warn("  failed: " + cmd); return false; } };

function scaffold() {
  if (!readdirSync(".").some((f) => /\.slnx?$/.test(f))) run("dotnet new sln -n App");

  // [name, folder, template, optional]
  const projects = [
    ["Contracts", "src/Contracts", "classlib"],
    ["Domain", "src/Domain", "classlib"],
    ["Application", "src/Application", "classlib"],
    ["Infrastructure", "src/Infrastructure", "classlib"],
    ["Api", "src/Api", "webapi --use-controllers"],
    ["UI", "src/UI", "razorclasslib"],
    ["Web", "src/Web", "blazorwasm --empty"],
    ["Desktop", "src/Desktop", "maui-blazor", true],
    ["Application.Tests", "tests/Application.Tests", "xunit"],
    ["Api.Tests", "tests/Api.Tests", "xunit"],
    ["UI.Tests", "tests/UI.Tests", "xunit"],
  ];
  const path = Object.fromEntries(projects.map(([n, d]) => [n, `${d}/${n}.csproj`]));

  for (const [name, dir, template, optional] of projects) {
    if (existsSync(path[name])) { console.log("exists: " + path[name]); continue; }
    if (!tryRun(`dotnet new ${template} -n ${name} -o ${dir}`)) {
      if (optional) {
        console.warn(`  skipped ${name}. Install the MAUI workload (dotnet workload install maui) on Windows/macOS and re-run with --scaffold.`);
        continue;
      }
      process.exit(1);
    }
    run(`dotnet sln add ${path[name]}`);
  }

  const refs = {
    Application: ["Domain", "Contracts"],
    Infrastructure: ["Application"],
    Api: ["Application", "Infrastructure", "Contracts"],
    UI: ["Contracts"],
    Web: ["UI"],
    Desktop: ["UI"],
    "Application.Tests": ["Application"],
    "Api.Tests": ["Api"],
    "UI.Tests": ["UI"],
  };
  for (const [from, tos] of Object.entries(refs)) {
    if (!existsSync(path[from])) continue;
    const targets = tos.filter((t) => existsSync(path[t])).map((t) => path[t]);
    if (targets.length) tryRun(`dotnet add ${path[from]} reference ${targets.join(" ")}`);
  }

  // Desktop only: remove Android/iOS targets
  if (existsSync(path.Desktop)) {
    const src = readFileSync(path.Desktop, "utf8");
    const out = src.replace(/net\d+\.\d+-android;?/g, "").replace(/net\d+\.\d+-ios;?/g, "");
    if (out !== src) {
      writeFileSync(path.Desktop, out);
      console.log("updated: src/Desktop/Desktop.csproj (removed Android/iOS targets)");
    }
  }
}

if (process.argv.includes("--scaffold")) scaffold();

// ════════════════════════════ WRITE FILES ════════════════════════════
let created = 0, skipped = 0;
for (const [p, content] of Object.entries(files)) {
  mkdirSync(dirname(p), { recursive: true });
  if (existsSync(p)) {
    console.log("skipped (already exists): " + p);
    skipped++;
    continue;
  }
  writeFileSync(p, content.trimStart());
  console.log("created: " + p);
  created++;
}

// Make sure .env is git-ignored
const gi = existsSync(".gitignore") ? readFileSync(".gitignore", "utf8") : "";
if (!gi.split(/\r?\n/).includes(".env")) {
  appendFileSync(".gitignore", (gi && !gi.endsWith("\n") ? "\n" : "") + ".env\n");
  console.log("updated: .gitignore (added .env)");
}

console.log(`\nDone. ${created} created, ${skipped} skipped.`);
console.log("Next steps:");
console.log("  1. Write the project description at the top of CLAUDE.md");
console.log("  2. Copy .env.example to .env and fill in your Mailtrap token and JWT key");
if (!process.argv.includes("--scaffold"))
  console.log("  3. Create the .NET projects: node setup-claude.mjs --scaffold");
console.log("  4. Ask Claude to wire up AddUi(), Routes in src/UI, Web port 5100, and the Desktop appsettings");
console.log("     (the blazor-dev agent and desktop-app skill describe the target setup)");
console.log("  5. docker compose up -d --build");