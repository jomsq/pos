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
- A DelegatingHandler in src/UI adds `Authorization: Bearer <token>`, calls /api/auth/refresh on 401,
  retries once, and signs out if refresh fails. Use a lock so parallel 401s refresh only once.
- Tokens go through ITokenStore:
  - Desktop: MAUI SecureStorage.
  - Web: access token in memory; refresh token in browser storage (accepted XSS risk; never render untrusted HTML).
- Use <AuthorizeView> and [Authorize] on pages for UX only; the API enforces real authorization.

## Render/runtime notes
- WebAssembly: Scoped services behave like singletons. Code downloads to the browser; it is public.
- Desktop: components run natively in .NET with full machine access; still call the API for all data.
- Keep both hosts thin: if you write the same code in Web and Desktop, move it to src/UI.
