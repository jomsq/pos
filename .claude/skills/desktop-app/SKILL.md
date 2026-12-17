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
- src/Desktop/appsettings.Windows.json (Windows builds only, loaded after appsettings.json): ApiUrl
  http://localhost:5000, because Windows counters run the API in Docker on the same PC. Loopback only.
- These files ship inside the app: no secrets, ever.
- macOS Debug only: allow http://localhost via an App Transport Security exception. Release is HTTPS only.

## Run
- `docker compose up -d db api`, then:
  - Windows: `dotnet build src/Desktop -t:Run -f net10.0-windows10.0.19041.0`
  - macOS:   `dotnet build src/Desktop -t:Run -f net10.0-maccatalyst`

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
