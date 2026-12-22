#requires -Version 5.1
<#
.SYNOPSIS
  Publish Mini Grocery POS to this Windows PC: the API (with the back office inside it) and the
  desktop counter app. No Docker.

.DESCRIPTION
  Builds self-contained, so the machine needs no shared .NET runtime and the Windows service does
  not depend on a per-user SDK install. Publishes in this order, which matters:

    1. src/Api            -> $ApiDir            (cleared first, except the settings file)
    2. src/Web            -> $ApiDir\wwwroot    (the Blazor back office, served by the API)
    3. src/Desktop        -> $CounterDir        (unpackaged MAUI app, no MSIX/signing)

  $ApiDir\appsettings.Production.json is preserved across redeploys: it holds the connection
  string and the JWT key and is never written by this script. See docs/running-windows.md.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File ./scripts/deploy-windows.ps1
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File ./scripts/deploy-windows.ps1 -SkipDesktop
#>
param(
  [string]$ApiDir      = "C:\POS\api",
  [string]$CounterDir  = "C:\POS\counter",
  [string]$ServiceName = "MiniGroceryPosApi",
  [string]$Rid         = "win-x64",
  [string]$DesktopTfm  = "net10.0-windows10.0.19041.0",
  [switch]$SkipDesktop
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
Push-Location $repo
try {
  $settings = Join-Path $ApiDir "appsettings.Production.json"
  $savedSettings = $null
  if (Test-Path $settings) {
    $savedSettings = Join-Path ([IO.Path]::GetTempPath()) "pos-appsettings-$([guid]::NewGuid().ToString('N')).json"
    Copy-Item $settings $savedSettings
    Write-Host "Preserving existing appsettings.Production.json"
  }

  $service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
  if ($service -and $service.Status -ne 'Stopped') {
    Write-Host "Stopping $ServiceName..."
    Stop-Service -Name $ServiceName -Force
    (Get-Service -Name $ServiceName).WaitForStatus('Stopped', '00:01:00')
  }

  # dotnet publish -o overwrites but never deletes, so clear the target first. Without this, the
  # Blazor fingerprinted assets of every past deploy pile up in wwwroot and never leave.
  if (Test-Path $ApiDir) { Remove-Item "$ApiDir\*" -Recurse -Force }

  Write-Host "Publishing the API to $ApiDir..."
  # ReadyToRun precompiles the API, so less is compiled while Windows is still booting. On a PC with a
  # spinning disk the service once took longer than Windows' start timeout right after a restart.
  dotnet publish src/Api/Api.csproj -c Release -r $Rid --self-contained true -p:PublishReadyToRun=true -o $ApiDir
  if ($LASTEXITCODE -ne 0) { throw "API publish failed ($LASTEXITCODE)." }

  Write-Host "Publishing the back office into $ApiDir\wwwroot..."
  $webTmp = Join-Path ([IO.Path]::GetTempPath()) "pos-web-$([guid]::NewGuid().ToString('N'))"
  try {
    dotnet publish src/Web/Web.csproj -c Release -o $webTmp
    if ($LASTEXITCODE -ne 0) { throw "Web publish failed ($LASTEXITCODE)." }

    $wwwroot = Join-Path $ApiDir "wwwroot"
    New-Item -ItemType Directory -Force -Path $wwwroot | Out-Null
    Copy-Item -Path (Join-Path $webTmp "wwwroot\*") -Destination $wwwroot -Recurse -Force
  } finally {
    if (Test-Path $webTmp) { Remove-Item $webTmp -Recurse -Force }
  }

  if ($savedSettings) {
    Copy-Item $savedSettings $settings -Force
    Remove-Item $savedSettings -Force
    Write-Host "Restored appsettings.Production.json"
  }

  if (-not $SkipDesktop) {
    if (Test-Path $CounterDir) { Remove-Item "$CounterDir\*" -Recurse -Force }

    Write-Host "Publishing the counter app to $CounterDir..."
    dotnet publish src/Desktop/Desktop.csproj `
      -f $DesktopTfm `
      -c Release `
      -p:WindowsPackageType=None `
      -p:RuntimeIdentifierOverride=$Rid `
      --self-contained true `
      -o $CounterDir
    if ($LASTEXITCODE -ne 0) { throw "Desktop publish failed ($LASTEXITCODE)." }
  }

  if ($service) {
    Write-Host "Starting $ServiceName..."
    Start-Service -Name $ServiceName
    (Get-Service -Name $ServiceName).WaitForStatus('Running', '00:02:00')
  }

  Write-Host ""
  Write-Host "Done."
  Write-Host "  API + back office: $ApiDir  (http://localhost:5000)"
  if (-not $SkipDesktop) { Write-Host "  Counter app:       $CounterDir" }
  if (-not (Test-Path $settings)) {
    Write-Warning "$settings does not exist yet. The API will not start without it - see docs/running-windows.md."
  }
  if (-not $service) {
    Write-Host "Service '$ServiceName' is not registered yet - see docs/running-windows.md step 4."
  }
} finally {
  Pop-Location
}
