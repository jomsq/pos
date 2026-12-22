# Running the POS on one Windows PC (no Docker)

This is the **production** setup for a single store PC that is the server *and* the counter:
PostgreSQL, the API, the back office and the desktop app all on one machine, reachable only from
that machine, over plain HTTP.

For development use Docker instead (`docker compose up -d --build`, see the `docker` skill).
`docker-compose.yml` is a development setup: it defaults to `ASPNETCORE_ENVIRONMENT=Development`,
which seeds the sample accounts in [dev-accounts.md](dev-accounts.md) and exposes OpenAPI.

```
Windows service "MiniGroceryPosApi"  ->  Kestrel http://localhost:5000
  /api/**                            ->  the Web API
  everything else                    ->  the Blazor WebAssembly back office (from wwwroot)
PostgreSQL 16                        ->  localhost:5432, database appdb, role pos_app
C:\POS\counter\Desktop.exe          ->  the counter app, calls http://localhost:5000
```

The back office is served by the API itself, so the browser is same-origin with the API and
**no CORS configuration is needed**. There is no nginx.

**No internet needed.** Because both apps call `localhost`, they ignore the PC's network and internet
state: selling, e-services, end of day and the back office work with the cable unplugged. They show
"Offline" only when the POS service itself doesn't answer, poll `GET /api/health` every 5 seconds,
and come back by themselves once it does. The only feature that needs the internet is outgoing email.

## 1. Prerequisites

| What | Notes |
|---|---|
| .NET 10 SDK | Needed to build. A per-user install (`dotnet-install.ps1 -Channel 10.0`) is fine — the publishes are self-contained, so the service does not depend on it. |
| MAUI workload | `dotnet workload install maui`. Only for the desktop app. |
| PostgreSQL 16 | **Needs an elevated install.** |
| WebView2 runtime | Required by the desktop app. Bundled in Windows 11; on Windows 10 install the Evergreen runtime. |

Not needed: Docker, nginx, Node, IIS, the Windows SDK, or a code-signing certificate.

Do not install two PostgreSQL major versions side by side, and pin the one you install: an
unattended upgrade across a major version will not open the old data directory.

## 2. PostgreSQL

Install PostgreSQL 16, then, as the `postgres` superuser:

```sql
CREATE ROLE pos_app LOGIN PASSWORD '<strong password>';
CREATE DATABASE appdb OWNER pos_app;
```

`pos_app` owns the database because the API applies EF Core migrations on startup, which needs DDL
rights. It is deliberately **not** a superuser.

Run each statement **once**. PostgreSQL writes the full text of a *failed* statement to its log, so
re-running `CREATE ROLE ... PASSWORD '...'` against a role that already exists puts the password
into `data\log\postgresql-*.log` in clear text. If that has happened, rotate with
`ALTER ROLE pos_app WITH PASSWORD '...'` (which is not logged on success) and delete the log file.

In `postgresql.conf` set `listen_addresses = 'localhost'`, then **restart** `postgresql-x64-16` —
`listen_addresses` is a postmaster-level setting, so a reload is not enough and the server stays
bound to every interface until a full restart. Check it took effect:

```powershell
Get-NetTCPConnection -State Listen -LocalPort 5432 | Select-Object LocalAddress
```

Only `127.0.0.1` and `::1` should appear. Leave `pg_hba.conf` on `scram-sha-256` for host
connections. Nothing is exposed to the LAN, so no Windows Firewall rule is needed for PostgreSQL
or for the API.

## 3. Configuration

`scripts/setup-windows-service.ps1` (step 5) writes this file for you, prompting for each secret,
and is the recommended route. This section documents what it produces, and is what to follow if you
would rather write it by hand.

Create `C:\POS\api\appsettings.Production.json`. It is **not** in the repository (`.gitignore`
excludes the filename) and the deploy script preserves it across redeploys:

```jsonc
{
  "ConnectionStrings": {
    "Default": "Host=localhost;Port=5432;Database=appdb;Username=pos_app;Password=<...>"
  },
  "Jwt": { "Key": "<48+ random characters>" },
  "Hosting": { "HttpsRedirect": false },
  "Kestrel": { "Endpoints": { "Http": { "Url": "http://localhost:5000" } } },
  "Mailtrap": { "ApiToken": "", "FromEmail": "", "FromName": "Mini Grocery", "UseSandbox": false },

  // Delete this section once the Owner exists (see step 6).
  "Bootstrap": {
    "Owner": { "Email": "owner@example.local", "Name": "Owner", "Password": "<8+ chars>", "Pin": "<4 digits>" },
    "Terminal": { "Code": "T-01", "Name": "Counter 1" }
  }
}
```

Notes:

- Use `http://localhost:5000`, not `http://127.0.0.1:5000`. Kestrel binds both loopback families
  for `localhost`, so the desktop app still connects when `localhost` resolves to `::1`.
- `Hosting:HttpsRedirect: false` suppresses a "failed to determine the https port" warning on
  every request. Only correct because everything stays on loopback.
- **Save it as UTF-8 without a BOM.** `Set-Content` and `Out-File` in Windows PowerShell 5.1 write
  a BOM (or ANSI), and .NET's `JsonConfigurationProvider` will not parse a file that starts with
  one. Use `[IO.File]::WriteAllText($path, $json, (New-Object Text.UTF8Encoding $false))`, or save
  as "UTF-8" (not "UTF-8 with BOM") from an editor.
- The Owner password must satisfy ASP.NET Core Identity's defaults — 8+ characters with an
  uppercase letter, a lowercase letter, a digit and a non-alphanumeric character.
  `src/Infrastructure/DependencyInjection.cs` overrides only `RequiredLength`, so the rest still
  apply, and `FirstRunBootstrap` throws on a password they reject, which stops the service.
  The scripts also refuse control characters, non-keyboard characters and a space at either end:
  the prompt hides what is typed, so a paste that adds any of those goes unnoticed and leaves a
  password nobody can enter at the sign-in page. **Type the password; don't paste it.**
- The PIN must be exactly 4 digits (`^[0-9]{4}$`, per `src/Contracts/Auth/AuthDtos.cs`).
- Get the database password right. The API migrates before Kestrel starts listening, so a bad
  password is an unhandled exception at startup: the service goes Running, then stops seconds
  later, and the reason is only in the Event Log.
- `Cors:AllowedOrigins` stays empty: the back office is same-origin.
- Mailtrap may stay blank. Without a token the API logs purchase-order emails and skips sending.
- The service runs as LocalSystem, so lock the file down:
  ```powershell
  icacls C:\POS\api\appsettings.Production.json /inheritance:r /grant "SYSTEM:(R)" "Administrators:(F)"
  ```

`ASPNETCORE_ENVIRONMENT` does not need to be set: unset means Production, which is what loads
`appsettings.Production.json`. Set it explicitly only if something on the machine sets it to
something else — for a service, via the `Environment` `REG_MULTI_SZ` value under
`HKLM\SYSTEM\CurrentControlSet\Services\MiniGroceryPosApi`.

## 4. Publish

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\deploy-windows.ps1
```

Publishes the API to `C:\POS\api`, the back office into `C:\POS\api\wwwroot`, and the counter app
to `C:\POS\counter`. Both publishes are self-contained, so the machine needs no shared .NET
runtime. Re-run it for every redeploy; migrations are applied on the next service start.

Give the counter a shortcut: point it at `C:\POS\counter\Desktop.exe` and name it "Mini Grocery
POS". The unpackaged publish names the executable after the assembly, not the display name.

## 5. Set up and register the service (elevated)

From an **elevated** PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\setup-windows-service.ps1
```

It restarts PostgreSQL so `listen_addresses` takes effect and checks only loopback is bound,
prompts for the `pos_app` password and proves it works with `psql` before writing anything, prompts
for the first Owner (validating the password and PIN against the rules above), generates the JWT
key itself, writes and ACL-locks `appsettings.Production.json`, registers and starts the service,
and smoke-tests the API. Every secret is read with `Read-Host -AsSecureString`, so none of them
reach a command line, a parameter, or the shell history. Re-running it is safe: it asks before
overwriting the settings file and reuses the service if it already exists.

It deliberately leaves one thing to you — removing the `Bootstrap` section once the Owner has
signed in (step 6).

Doing it by hand instead, after writing the settings file from step 3:

```powershell
sc.exe create MiniGroceryPosApi binPath= "C:\POS\api\Api.exe" start= auto DisplayName= "Mini Grocery POS API"
sc.exe description MiniGroceryPosApi "Mini Grocery POS backend and back office (http://localhost:5000)"
sc.exe failure MiniGroceryPosApi reset= 86400 actions= restart/5000/restart/10000/restart/30000
sc.exe failureflag MiniGroceryPosApi 1
sc.exe config MiniGroceryPosApi depend= postgresql-x64-16
Start-Service MiniGroceryPosApi
```

**Starting after a reboot.** Windows gives a service 45 seconds to report that it has started, and
treats a service that misses that as *failed to start*, which the restart rules above do not cover;
it just stays stopped. This happened on a PC with a spinning disk right after a restart. So:
`depend=` makes Windows start the API only after PostgreSQL; the API tells Windows it has started
before it touches the database, then waits up to 3 minutes for PostgreSQL to accept connections
(`Hosting:DatabaseWaitSeconds`, default 180) before migrating; and `failureflag 1` makes the restart
rules apply if it then stops with an error. The web port only opens once the database is ready. After
any restart, check with `Get-Service MiniGroceryPosApi`; the Event Log shows "Waiting for the
database" and "Database is ready".

Mind the space after each `=` — `sc.exe` requires it. The API logs to the Windows Event Log
(Application); look there first if the service will not start.

## 6. First run

On first start the API migrates the database, seeds the store settings row, the permission matrix,
the catalog version and the e-service wallets at zero, and then — from the `Bootstrap` section —
creates the first Owner and the first counter. Neither can be created through the API: `POST
/api/users` requires an Owner token and there is no create-terminal endpoint.

`FirstRunBootstrap` does nothing if an Owner already exists, so a restart can never reset the
account. The one exception is `Bootstrap:Owner:ResetPassword`, below. **Once the Owner exists,
delete the `Bootstrap` section and restart the service** so the credentials no longer sit on disk.

### Forgot the Owner password

There is no forgot-password flow and no screen that changes a password. PIN sign-in needs a counter
that only a signed-in Owner can register, so an Owner who can't sign in locks everyone out. From an
**elevated** PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\reset-owner-password.ps1
```

It prompts for the new password (type it, don't paste it) and optionally a new PIN. It writes them
with `Bootstrap:Owner:ResetPassword=true` and restarts the service, which resets that Owner's
password and clears any lockout. It then signs in through the API to prove the new password works,
removes the `Bootstrap` section, and restarts again. If anything fails it puts the original settings
file back and restarts, so the store is never left without a running service. The reset only ever
applies to an existing Owner: it cannot create an account or promote one.

Five wrong passwords lock an account for 5 minutes (HTTP 423, "Too many tries"). The lock lifts on
its own; the reset also clears it.

Then open <http://localhost:5000> and sign in as the Owner:

1. **Settings → Store** — replace every BIR placeholder (`[OPERATOR NAME]`, `[STORE ADDRESS]`,
   `[VAT REG TIN]`, `[POS PROVIDER]`, `[ACCREDITATION NO]`). Receipts are not BIR-valid until these
   are real.
2. **Settings → Hardware** — paper width and drawer-via-printer. Leaving the printer unset
   auto-picks the installed receipt printer.
3. **Counter** — set `MachineId`, `SerialNo` and `PtuNo` on the counter.
4. Start the counter app, choose **Register counter**, sign in with the Owner email and password
   and pick the counter. This issues its terminal key and stores it in Windows secure storage.
   PIN login does not work before this.
5. **Settings → Users** — create the real cashier and manager accounts.
6. Import the real catalog. The production seed deliberately leaves products empty.

## 7. Operations

- **Back up the database.** This is sales and BIR data. A scheduled `pg_dump` to a second drive,
  keeping about 14 days, and at least one rehearsed restore into a scratch database to prove the
  dumps are good.
- **Redeploy:** re-run `scripts/deploy-windows.ps1`, then `scripts/smoke-test.ps1` (no elevation
  needed). The smoke test checks the back office as well as the API: that `/` loads, that Blazor's
  `_framework` files, CSS and `appsettings.json` come back with their real content types, that
  Brotli is negotiated, and that an unknown `/api` path is a 404 rather than a 401. The scripts are
  written for Windows PowerShell 5.1, which is what ships with Windows 10; `pwsh` is not required.
- **Single point of failure:** this PC is the database, the API and the till. If it dies the store
  cannot sell. The backups are the only mitigation in this setup.
- **Plain HTTP is only safe on loopback.** The moment a second device needs the back office, this
  needs a certificate — the desktop app enforces HTTPS for any non-localhost API by design.

### Known risk on the current box

`CREATE ROLE pos_app ... PASSWORD` was run twice during setup. The second attempt failed, and
PostgreSQL logs the text of a failed statement, so the `pos_app` password sits in clear text in
`C:\Program Files\PostgreSQL\16\data\log\postgresql-2026-12-22_153355.log`. It has deliberately
been left in place. Any local account that can read the PostgreSQL data directory can read it.
To close it later:

```sql
ALTER ROLE pos_app WITH PASSWORD '<new strong password>';
```

then update `ConnectionStrings:Default` in `C:\POS\api\appsettings.Production.json`, delete that
log file, and `Restart-Service MiniGroceryPosApi`.
