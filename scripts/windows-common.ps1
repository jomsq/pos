#requires -Version 5.1
# Helpers shared by the elevated Windows production scripts. Dot-source it:
#   . (Join-Path $PSScriptRoot "windows-common.ps1")
# Everything here must run on Windows PowerShell 5.1, which is .NET Framework, not .NET.

function Assert-Elevated {
  $principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
  if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "This script must be run from an elevated PowerShell (Run as administrator)."
  }
}

function Read-Secret([string]$Prompt) {
  $secure = Read-Host -Prompt $Prompt -AsSecureString
  $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
  try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr) }
  finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
}

# The rules ASP.NET Core Identity will enforce, plus the ones a browser sign-in needs.
# src/Infrastructure/DependencyInjection.cs sets only RequiredLength = 8, so every other Identity
# default still applies. The first three checks are not Identity's: a hidden prompt shows nothing,
# so a paste that injects a control character (Ctrl+V in some consoles), a non-ASCII look-alike or
# a stray space is invisible here, gets confirmed by the same paste, and produces a password that
# can never be typed at the sign-in page. Refusing those turns a locked-out Owner into a warning now.
function Test-IdentityPassword([string]$Password, [ref]$Reason) {
  if ($Password -match '[\x00-\x1F\x7F]') { $Reason.Value = "contains an invisible control character; type it, do not paste it"; return $false }
  if ($Password -match '[^\x20-\x7E]')    { $Reason.Value = "may use only keyboard characters (no accents or symbols from other layouts)"; return $false }
  if ($Password -ne $Password.Trim())     { $Reason.Value = "must not start or end with a space"; return $false }
  if ($Password.Length -lt 8)             { $Reason.Value = "must be at least 8 characters"; return $false }
  if ($Password -cnotmatch '[a-z]')       { $Reason.Value = "must contain a lowercase letter"; return $false }
  if ($Password -cnotmatch '[A-Z]')       { $Reason.Value = "must contain an uppercase letter"; return $false }
  if ($Password -notmatch '[0-9]')        { $Reason.Value = "must contain a digit"; return $false }
  if ($Password -notmatch '[^a-zA-Z0-9]') { $Reason.Value = "must contain a non-alphanumeric character"; return $false }
  return $true
}

# Prompts until a valid password is entered twice. Returns it as plain text.
function Read-NewOwnerPassword {
  Write-Host "      Type the password; do not paste it. Rules: 8+ characters, upper and lower case,"
  Write-Host "      a digit, a symbol, keyboard characters only, no space at either end."
  do {
    $password = Read-Secret "      Owner password"
    $reason = ""
    $ok = Test-IdentityPassword $password ([ref]$reason)
    if (-not $ok) { Write-Warning "      Password $reason." }
    elseif ((Read-Secret "      Confirm password") -cne $password) {
      Write-Warning "      Passwords did not match."
      $ok = $false
    }
  } until ($ok)
  return $password
}

# UTF-8 WITHOUT a BOM: Set-Content and Out-File in Windows PowerShell 5.1 add one, and
# JsonConfigurationProvider refuses to parse a file that starts with a BOM.
function Write-JsonNoBom([string]$Path, $Value) {
  $json = $Value | ConvertTo-Json -Depth 8
  [IO.File]::WriteAllText($Path, $json, (New-Object Text.UTF8Encoding $false))
}

# Signs in through the API exactly as the back office does. Returns the HTTP status (200 on success).
function Test-OwnerSignIn([string]$BaseUrl, [string]$Email, [string]$Password) {
  $body = @{ email = $Email; password = $Password } | ConvertTo-Json
  try {
    Invoke-RestMethod -Uri "$BaseUrl/api/auth/login" -Method Post -ContentType 'application/json' `
                      -Body $body -TimeoutSec 15 | Out-Null
    return 200
  } catch {
    $response = $_.Exception.Response
    if ($response) { return [int]$response.StatusCode }
    return 0
  }
}

# Restarts the service and waits until the API answers, or throws with the recent event log.
function Restart-PosService([string]$ServiceName, [string]$BaseUrl) {
  Restart-Service -Name $ServiceName -Force
  (Get-Service -Name $ServiceName).WaitForStatus('Running', '00:02:00')
  $deadline = (Get-Date).AddSeconds(90)
  do {
    Start-Sleep -Seconds 2
    try {
      $r = Invoke-WebRequest -Uri "$BaseUrl/api/meta/client-version" -UseBasicParsing -TimeoutSec 10
      if ($r.StatusCode -eq 200) { return }
    } catch { }
  } while ((Get-Date) -lt $deadline -and (Get-Service -Name $ServiceName).Status -eq 'Running')

  Write-Warning "$ServiceName did not come back on $BaseUrl. Recent Application event log entries:"
  Get-WinEvent -LogName Application -MaxEvents 15 -ErrorAction SilentlyContinue |
    Where-Object { $_.ProviderName -match '^Api$|MiniGroceryPosApi|\.NET Runtime' } |
    Select-Object TimeCreated, LevelDisplayName, Message | Format-List
  throw "$ServiceName is not serving."
}
