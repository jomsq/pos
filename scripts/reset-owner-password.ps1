#requires -Version 5.1
<#
.SYNOPSIS
  Resets the Owner's back-office password (and optionally the counter PIN) on the Windows
  production box. The only way back in when the Owner can't sign in: no screen or endpoint
  changes a password.

.DESCRIPTION
  Must be run from an ELEVATED PowerShell. Prompts for the new password, so nothing sensitive is
  passed as a parameter or left in shell history. It:

    1. writes Bootstrap:Owner { Email, Password, ResetPassword = true } into
       appsettings.Production.json and restarts the service, which makes FirstRunBootstrap reset
       that Owner's password and clear any lockout
    2. signs in through the API with the new password to prove it works
    3. on success, removes the whole Bootstrap section (no password left on disk) and restarts
    4. on any failure, puts the original file back and restarts, so the store is never left
       with a stopped service

  It only ever resets an existing Owner; it cannot create or promote an account.
  See docs/running-windows.md, "Forgot the Owner password".

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\scripts\reset-owner-password.ps1
#>
param(
  [string]$ApiDir      = "C:\POS\api",
  [string]$ServiceName = "MiniGroceryPosApi",
  [string]$BaseUrl     = "http://localhost:5000"
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "windows-common.ps1")

Assert-Elevated

$settingsPath = Join-Path $ApiDir "appsettings.Production.json"
if (-not (Test-Path $settingsPath)) {
  throw "$settingsPath is missing. Run scripts/setup-windows-service.ps1 first."
}
if (-not (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue)) {
  throw "The $ServiceName service is not installed. Run scripts/setup-windows-service.ps1 first."
}

# Kept byte for byte, so any failure below can put the box back exactly as it was.
$original = [IO.File]::ReadAllBytes($settingsPath)
$config = [Text.Encoding]::UTF8.GetString($original) | ConvertFrom-Json

function Restore-Original {
  Write-Warning "Putting the original $settingsPath back and restarting $ServiceName..."
  [IO.File]::WriteAllBytes($settingsPath, $original)
  try { Restart-PosService $ServiceName $BaseUrl } catch { Write-Warning $_.Exception.Message }
}

# ---------------------------------------------------------------- 1. what to reset

Write-Host ""
Write-Host "[1/3] Owner account"
$defaultEmail = $null
if ($config.PSObject.Properties['Bootstrap'] -and $config.Bootstrap.PSObject.Properties['Owner']) {
  $defaultEmail = $config.Bootstrap.Owner.Email
}
do {
  $prompt = if ($defaultEmail) { "      Owner email [$defaultEmail]" } else { "      Owner email" }
  $ownerEmail = (Read-Host $prompt).Trim()
  if (-not $ownerEmail -and $defaultEmail) { $ownerEmail = $defaultEmail }
  $valid = $ownerEmail -match '^[^@\s]+@[^@\s]+$'
  if (-not $valid) { Write-Warning "      Not a valid email address." }
} until ($valid)

$ownerPassword = Read-NewOwnerPassword

do {
  $ownerPin = Read-Secret "      New counter PIN (4 digits), or Enter to keep the current PIN"
  $valid = (-not $ownerPin) -or ($ownerPin -match '^[0-9]{4}$')
  if (-not $valid) { Write-Warning "      The PIN must be exactly 4 digits." }
} until ($valid)

# ---------------------------------------------------------------- 2. reset and prove it

Write-Host ""
Write-Host "[2/3] Resetting the password and restarting $ServiceName..."
$owner = [ordered]@{ Email = $ownerEmail; Password = $ownerPassword; ResetPassword = $true }
if ($ownerPin) { $owner.Pin = $ownerPin }
$bootstrap = [ordered]@{ Owner = $owner }

if ($config.PSObject.Properties['Bootstrap']) { $config.Bootstrap = $bootstrap }
else { $config | Add-Member -NotePropertyName Bootstrap -NotePropertyValue $bootstrap }

# Overwriting the existing file keeps the ACL that setup-windows-service.ps1 put on it.
Write-JsonNoBom $settingsPath $config
try {
  Restart-PosService $ServiceName $BaseUrl
} catch {
  # Most likely FirstRunBootstrap refused: the email is not an Owner, or Identity rejected the
  # password. The reason is in the event log entries printed above.
  Restore-Original
  throw "The reset did not apply; nothing was changed. See the event log entries above."
}

$status = Test-OwnerSignIn $BaseUrl $ownerEmail $ownerPassword
if ($status -ne 200) {
  Restore-Original
  throw "Signing in with the new password returned HTTP $status, so the reset was undone. Check the email address."
}
Write-Host "      signed in as $ownerEmail with the new password."

# ---------------------------------------------------------------- 3. clean up

Write-Host ""
Write-Host "[3/3] Removing the Bootstrap section so no password stays on disk..."
$config.PSObject.Properties.Remove('Bootstrap')
Write-JsonNoBom $settingsPath $config
Restart-PosService $ServiceName $BaseUrl
Remove-Variable ownerPassword, ownerPin, owner, bootstrap

Write-Host ""
Write-Host "Done. Sign in at $BaseUrl as $ownerEmail." -ForegroundColor Green
Write-Host "Type the password yourself; if the browser offers a saved one, replace it."
