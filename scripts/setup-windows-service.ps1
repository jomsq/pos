#requires -Version 5.1
<#
.SYNOPSIS
  One-time elevated setup for the Mini Grocery POS production box: writes the service
  configuration and registers the Windows service. Run AFTER scripts/deploy-windows.ps1.

.DESCRIPTION
  Must be run from an ELEVATED PowerShell. Prompts for every secret, so nothing sensitive is
  passed as a parameter, written into this file, or left in shell history. Specifically it:

    1. restarts PostgreSQL so listen_addresses takes effect, then checks only loopback is bound
    2. prompts for the existing pos_app password and proves it works before writing anything
    3. prompts for the first Owner account (email, password, 4-digit PIN) and validates it
       against the same rules ASP.NET Core Identity will apply
    4. generates the JWT signing key itself
    5. writes C:\POS\api\appsettings.Production.json (UTF-8, no BOM) and locks its ACL
    6. registers, configures and starts the MiniGroceryPosApi service
    7. smoke-tests http://localhost:5000

  It does NOT change the pos_app password and does NOT touch the PostgreSQL logs.
  See docs/running-windows.md.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\scripts\setup-windows-service.ps1
#>
param(
  [string]$ApiDir      = "C:\POS\api",
  [string]$ServiceName = "MiniGroceryPosApi",
  [string]$DbHost      = "localhost",
  [int]   $DbPort      = 5432,
  [string]$Database    = "appdb",
  [string]$DbUser      = "pos_app",
  [string]$PgService   = "postgresql-x64-16",
  [string]$PsqlPath    = "C:\Program Files\PostgreSQL\16\bin\psql.exe",
  [string]$BaseUrl     = "http://localhost:5000",
  [string]$TerminalCode = "T-01",
  [string]$TerminalName = "Counter 1"
)

$ErrorActionPreference = "Stop"

# Read-Secret, Read-NewOwnerPassword, Write-JsonNoBom, Assert-Elevated.
. (Join-Path $PSScriptRoot "windows-common.ps1")

# ADO.NET connection-string quoting: always wrap and double any internal double quote, so a
# password containing ; = ' or " cannot break the connection string apart.
function ConvertTo-ConnValue([string]$Value) { '"' + ($Value -replace '"', '""') + '"' }

# ---------------------------------------------------------------- guards

Assert-Elevated

$exe = Join-Path $ApiDir "Api.exe"
if (-not (Test-Path $exe)) {
  throw "$exe is missing. Run scripts/deploy-windows.ps1 first."
}
if (-not (Test-Path (Join-Path $ApiDir "wwwroot\index.html"))) {
  throw "$ApiDir\wwwroot\index.html is missing. Run scripts/deploy-windows.ps1 first."
}
if (-not (Test-Path $PsqlPath)) {
  throw "psql not found at $PsqlPath. Pass -PsqlPath."
}

$settingsPath = Join-Path $ApiDir "appsettings.Production.json"
if (Test-Path $settingsPath) {
  $answer = Read-Host "$settingsPath already exists. Overwrite? (y/N)"
  if ($answer -ne 'y') { Write-Host "Left unchanged. Nothing to do."; return }
}

# ---------------------------------------------------------------- 1. PostgreSQL

Write-Host ""
Write-Host "[1/7] Restarting $PgService so listen_addresses takes effect..."
Restart-Service -Name $PgService -Force
(Get-Service -Name $PgService).WaitForStatus('Running', '00:02:00')

# Give the postmaster a moment to open its listening sockets before inspecting them.
$deadline = (Get-Date).AddSeconds(30)
do {
  Start-Sleep -Milliseconds 500
  $listeners = @(Get-NetTCPConnection -State Listen -LocalPort $DbPort -ErrorAction SilentlyContinue)
} while ($listeners.Count -eq 0 -and (Get-Date) -lt $deadline)

if ($listeners.Count -eq 0) { throw "Nothing is listening on port $DbPort after restarting $PgService." }
$offBox = @($listeners | Where-Object { $_.LocalAddress -notin @('127.0.0.1', '::1') })
$listeners | ForEach-Object { Write-Host ("      bound: {0}:{1}" -f $_.LocalAddress, $_.LocalPort) }
if ($offBox.Count -gt 0) {
  throw ("PostgreSQL is still bound to {0}. Set listen_addresses = 'localhost' in postgresql.conf and re-run." -f
         (($offBox | ForEach-Object { $_.LocalAddress }) -join ', '))
}
Write-Host "      loopback only - good."

# ---------------------------------------------------------------- 2. database password

Write-Host ""
Write-Host "[2/7] Database credentials for $DbUser@${DbHost}:$DbPort/$Database"
$dbPassword = Read-Secret "      Password for the $DbUser role"
if ([string]::IsNullOrWhiteSpace($dbPassword)) { throw "No password entered." }

$env:PGPASSWORD = $dbPassword
try {
  $probe = & $PsqlPath --host $DbHost --port $DbPort --username $DbUser --dbname $Database `
                       --no-password --tuples-only --no-align --command "SELECT 1"
  $probeExit = $LASTEXITCODE
} finally {
  Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
}
if ($probeExit -ne 0 -or ($probe -join '').Trim() -ne '1') {
  throw "Could not connect to $Database as $DbUser with that password (psql exit $probeExit)."
}
Write-Host "      connection verified."

# ---------------------------------------------------------------- 3. first Owner

Write-Host ""
Write-Host "[3/7] The first Owner account (back-office sign-in and counter PIN)"
do {
  $ownerEmail = (Read-Host "      Owner email").Trim()
  if ($ownerEmail -notmatch '^[^@\s]+@[^@\s]+$') { Write-Warning "      Not a valid email address." }
} until ($ownerEmail -match '^[^@\s]+@[^@\s]+$')

$ownerName = (Read-Host "      Owner display name [Owner]").Trim()
if ([string]::IsNullOrWhiteSpace($ownerName)) { $ownerName = "Owner" }

$ownerPassword = Read-NewOwnerPassword

do {
  $ownerPin = Read-Secret "      Owner counter PIN (exactly 4 digits)"
  $ok = $ownerPin -match '^[0-9]{4}$'
  if (-not $ok) { Write-Warning "      The PIN must be exactly 4 digits." }
} until ($ok)

# ---------------------------------------------------------------- 4-5. configuration

Write-Host ""
Write-Host "[4/7] Generating the JWT signing key..."
# Create().GetBytes, not RandomNumberGenerator::Fill: Windows PowerShell 5.1 runs on .NET
# Framework, which has no Fill overload.
$keyBytes = [byte[]]::new(48)
$rng = [Security.Cryptography.RandomNumberGenerator]::Create()
try { $rng.GetBytes($keyBytes) } finally { $rng.Dispose() }
$jwtKey = [Convert]::ToBase64String($keyBytes)

$connection = "Host=$DbHost;Port=$DbPort;Database=$Database;Username=$DbUser;Password=$(ConvertTo-ConnValue $dbPassword)"

$config = [ordered]@{
  ConnectionStrings = [ordered]@{ Default = $connection }
  Jwt               = [ordered]@{ Key = $jwtKey }
  Hosting           = [ordered]@{ HttpsRedirect = $false }
  Kestrel           = [ordered]@{ Endpoints = [ordered]@{ Http = [ordered]@{ Url = $BaseUrl } } }
  Cors              = [ordered]@{ AllowedOrigins = @() }
  Mailtrap          = [ordered]@{ ApiToken = ""; FromEmail = ""; FromName = "Mini Grocery"; UseSandbox = $false }
  Bootstrap         = [ordered]@{
    Owner    = [ordered]@{ Email = $ownerEmail; Name = $ownerName; Password = $ownerPassword; Pin = $ownerPin }
    Terminal = [ordered]@{ Code = $TerminalCode; Name = $TerminalName }
  }
}

Write-Host "[5/7] Writing $settingsPath..."
Write-JsonNoBom $settingsPath $config

& icacls.exe $settingsPath /inheritance:r /grant "*S-1-5-18:(R)" "*S-1-5-32-544:(F)" | Out-Null
if ($LASTEXITCODE -ne 0) { Write-Warning "icacls returned $LASTEXITCODE; check the file's permissions by hand." }
Write-Host "      written and restricted to SYSTEM (read) and Administrators (full)."

# ---------------------------------------------------------------- 6. the service

Write-Host ""
Write-Host "[6/7] Registering and starting $ServiceName..."
$existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($existing) {
  Write-Host "      service already exists; reusing it."
  if ($existing.Status -ne 'Stopped') {
    Stop-Service -Name $ServiceName -Force
    (Get-Service -Name $ServiceName).WaitForStatus('Stopped', '00:01:00')
  }
} else {
  & sc.exe create $ServiceName binPath= "`"$exe`"" start= auto DisplayName= "Mini Grocery POS API" | Out-Null
  if ($LASTEXITCODE -ne 0) { throw "sc.exe create failed ($LASTEXITCODE)." }
}

& sc.exe description $ServiceName "Mini Grocery POS backend and back office ($BaseUrl)" | Out-Null
& sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/10000/restart/30000 | Out-Null
# Apply those restarts when the service stops with an error, not only when the process crashes.
& sc.exe failureflag $ServiceName 1 | Out-Null
# Start only after PostgreSQL. The API also waits for the database itself, but this keeps the boot order sane.
& sc.exe config $ServiceName depend= $PgService | Out-Null
if ($LASTEXITCODE -ne 0) { throw "sc.exe config depend= $PgService failed ($LASTEXITCODE)." }

# Unset means Production already, but pin it so a machine-wide variable can never redirect the
# service onto Development and seed the sample accounts into the real database.
$regPath = "HKLM:\SYSTEM\CurrentControlSet\Services\$ServiceName"
New-ItemProperty -Path $regPath -Name Environment -PropertyType MultiString `
  -Value @("ASPNETCORE_ENVIRONMENT=Production") -Force | Out-Null

Start-Service -Name $ServiceName
(Get-Service -Name $ServiceName).WaitForStatus('Running', '00:02:00')
Write-Host "      running."

# ---------------------------------------------------------------- 7. smoke test

Write-Host ""
Write-Host "[7/7] Smoke-testing $BaseUrl ..."
$ok = $false
$deadline = (Get-Date).AddSeconds(90)
do {
  Start-Sleep -Seconds 2
  try {
    $r = Invoke-WebRequest -Uri "$BaseUrl/api/meta/client-version" -UseBasicParsing -TimeoutSec 10
    if ($r.StatusCode -eq 200) { $ok = $true }
  } catch { }
} while (-not $ok -and (Get-Date) -lt $deadline -and (Get-Service -Name $ServiceName).Status -eq 'Running')

if ($ok) {
  # The API answering says nothing about the back office. smoke-test.ps1 checks that too, and a
  # middleware-order bug once served index.html for every asset while this check passed.
  Write-Host "      API is up; running the full smoke test..."
  & (Join-Path $PSScriptRoot "smoke-test.ps1") -BaseUrl $BaseUrl
  if ($LASTEXITCODE -ne 0) { throw "smoke-test.ps1 reported failures (see above)." }
}

if (-not $ok) {
  Write-Warning "The API did not answer on $BaseUrl. Recent Application event log entries:"
  Get-WinEvent -LogName Application -MaxEvents 15 -ErrorAction SilentlyContinue |
    Where-Object { $_.ProviderName -match 'Mini Grocery|MiniGroceryPosApi|\.NET' } |
    Select-Object TimeCreated, LevelDisplayName, Message | Format-List
  throw "Setup finished but the service is not serving. Fix the above, then re-run or Start-Service $ServiceName."
}

Write-Host ""
Write-Host "Done. Back office: $BaseUrl"
Write-Host ""
Write-Host "NEXT, and do not skip it:" -ForegroundColor Yellow
Write-Host "  1. Sign in at $BaseUrl as $ownerEmail and confirm it works."
Write-Host "  2. Then remove the 'Bootstrap' section from:"
Write-Host "       $settingsPath"
Write-Host "     and run: Restart-Service $ServiceName"
Write-Host "     That file holds the Owner password in clear text until you do."
Write-Host "     If the sign-in fails, run scripts\reset-owner-password.ps1 instead: it sets a new"
Write-Host "     password, proves it works, and removes the Bootstrap section for you."
Write-Host "  3. Work through docs/running-windows.md section 6 (BIR fields, hardware, counter"
Write-Host "     registration, staff accounts, catalog import)."
