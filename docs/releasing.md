# Releasing the Desktop app (Windows MSIX)

The desktop app is a .NET MAUI Blazor Hybrid app (`src/Desktop`). Windows releases ship
as an **MSIX** built and signed by the `Desktop (Windows MSIX)` GitHub Actions workflow
(`.github/workflows/desktop-windows.yml`). macOS ships as a signed + notarized Mac Catalyst
build (not yet automated — see the bottom of this doc).

CI (`.github/workflows/ci.yml`) builds and tests everything **except** `src/Desktop`
(MAUI does not build on Linux). The desktop workflow is the only thing that builds the app.

## 1. Cut a release

1. Bump **both** version properties in `src/Desktop/Desktop.csproj` (bump every release):
   - `<ApplicationDisplayVersion>` — the human version, e.g. `1.0.0` -> `1.1.0`.
   - `<ApplicationVersion>` — the integer build number, e.g. `1` -> `2`.
2. Update `Identity/@Version` in `src/Desktop/Platforms/Windows/Package.appxmanifest` to
   the matching 4-part version, e.g. `1.1.0.0`. Keep it consistent with
   `ApplicationDisplayVersion`.
3. Commit, then tag and push:
   ```bash
   git tag v1.1.0
   git push origin main --tags
   ```
4. The push of the tag `v*` (or a push to `main`, or a manual **Run workflow**) triggers
   `Desktop (Windows MSIX)`. When it finishes, download the **MiniGroceryPOS-msix**
   artifact. It contains the `.msix` and the public `.cer`.

## 2. How the MSIX is built

The workflow runs on `windows-latest`, installs the MAUI workload, and publishes:

```
dotnet publish src/Desktop/Desktop.csproj \
  -f net10.0-windows10.0.19041.0 \
  -c Release \
  -p:RuntimeIdentifierOverride=win10-x64 \
  -p:WindowsPackageType=MSIX \
  -p:GenerateAppxPackageOnBuild=true \
  -p:AppxPackageSigningEnabled=false \
  -p:AppxBundle=Never
```

`Desktop.csproj` keeps `WindowsPackageType=None` as its default so the **local dev run**
stays unpackaged and keeps working:

```
dotnet build src/Desktop -t:Run -f net10.0-windows10.0.19041.0
```

Only the publish above opts into MSIX (via `-p:WindowsPackageType=MSIX`), which flips on
the packaging property group in the csproj. The publish produces an **unsigned** `.msix`;
the workflow then signs it with `signtool` (see signing below).

## 3. Signing

- **Dev / test (default):** when no signing secret is set, the workflow generates a
  **self-signed** certificate with subject `CN=Quintara Med` (which must match
  `Identity/@Publisher` in the manifest), signs the MSIX, and uploads the public `.cer`
  alongside it.
- **Production (real cert):** add two repo secrets and the workflow uses them automatically:
  - `BASE64_PFX` — your `.pfx` code-signing certificate, base64-encoded.
  - `PFX_PASSWORD` — the password for that `.pfx`.
  Create `BASE64_PFX` from a `.pfx` with:
  ```bash
  base64 -i your-cert.pfx | tr -d '\n'        # macOS/Linux
  ```
  ```powershell
  [Convert]::ToBase64String([IO.File]::ReadAllBytes("your-cert.pfx"))   # Windows
  ```
  The real certificate's **Subject must exactly match** `Identity/@Publisher` in
  `Package.appxmanifest`. If your cert subject differs, update that `Publisher` value
  (and the `CERT_SUBJECT` env in the workflow is only used for the self-signed path).
  Never commit the `.pfx` or the password — they live only in the GitHub secret store.

## 4. Installing the MSIX on a test machine

The self-signed (and an unproven real) cert is not trusted by Windows yet, so trust the
public cert first, then install:

1. Trust the certificate (one time per machine), using the `.cer` from the artifact:
   - GUI: right-click `MiniGroceryPOS.cer` -> **Install Certificate** -> **Local Machine**
     -> **Place all certificates in the following store** -> **Trusted People**.
   - PowerShell (admin):
     ```powershell
     Import-Certificate -FilePath .\MiniGroceryPOS.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
     ```
2. Install the app:
   - Double-click the `.msix` (opens **App Installer**), or
     ```powershell
     Add-AppxPackage -Path .\MiniGroceryPOS_1.1.0.0_x64.msix
     ```
   MSIX supports auto-update via App Installer once you host the package + an
   `.appinstaller` file; for now distribution is manual.

With a real, publicly-trusted certificate, step 1 is unnecessary.

## 5. Runtime requirements and first-run setup

- **WebView2 runtime** is required. It is bundled in Windows 11. On Windows 10 install the
  Evergreen WebView2 runtime if missing.
- **API must be reachable.** The `ApiUrl` is baked into the app when it is built and is never
  taken from user input. Windows builds use `src/Desktop/appsettings.Windows.json`:
  `http://localhost:5000`, because each Windows counter runs the API in Docker on the same PC.
  Any API on another machine must be **HTTPS**: change that file before you build the release.
  macOS builds use the shared `src/Desktop/appsettings.json`.
- **Counter PC API: not production-ready yet.** Out of the box, `docker compose up -d` is a
  development setup:
  - `ASPNETCORE_ENVIRONMENT` defaults to `Development`, which seeds sample users with known
    PINs/passwords and the fixed dev terminal key, and exposes OpenAPI.
  - The API port is published on every network interface, so other machines on the store LAN
    can reach the plain-HTTP API (including PIN login). To keep it on the PC only, set
    `API_PORT=127.0.0.1:5000` in `.env` (Docker then binds `127.0.0.1:5000:8080`).
  - With `ASPNETCORE_ENVIRONMENT=Production` the API neither migrates the database nor creates
    a first owner account (only `Seed:Enabled`, which loads the same sample users). A
    production first-run setup still has to be built before real store use.
- **Offline selling** requires, on the terminal:
  1. The terminal registered as offline-capable (`OwnsSequence`), and
  2. A first **online sync** so the catalog is cached locally.
  Without both, the terminal cannot sell offline.

## 6. macOS (Mac Catalyst) — not yet automated

Build on a macOS runner, target `net10.0-maccatalyst`, then sign and notarize with the
Apple Developer ID certificate + notarization credentials stored as CI secrets. Bump the
same two version properties. (Add a `desktop-macos.yml` workflow when Mac distribution
starts.)
