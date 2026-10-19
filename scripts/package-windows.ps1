#requires -Version 5.1
<#
.SYNOPSIS
  Build + sign the Mini Grocery POS desktop app as an MSIX locally (Windows only).

.DESCRIPTION
  Mirrors .github/workflows/desktop-windows.yml for local testing. Publishes an unsigned
  MSIX, then signs it with a self-signed DEV certificate (subject must match the
  Package.appxmanifest Identity/@Publisher). The local dev run flow is unaffected because
  WindowsPackageType=None stays the Desktop.csproj default; this script overrides it to MSIX.

.EXAMPLE
  pwsh ./scripts/package-windows.ps1
#>
param(
  [string]$Tfm        = "net10.0-windows10.0.19041.0",
  [string]$Rid        = "win10-x64",
  [string]$Project    = "src/Desktop/Desktop.csproj",
  [string]$CertSubject = "CN=Quintara Med"
)

$ErrorActionPreference = "Stop"

Write-Host "Installing MAUI workload (no-op if already installed)..."
dotnet workload install maui

Write-Host "Publishing unsigned MSIX..."
dotnet publish $Project `
  -f $Tfm `
  -c Release `
  -p:RuntimeIdentifierOverride=$Rid `
  -p:WindowsPackageType=MSIX `
  -p:GenerateAppxPackageOnBuild=true `
  -p:AppxPackageSigningEnabled=false `
  -p:AppxBundle=Never

$msix = Get-ChildItem -Recurse -Path "src/Desktop/bin/Release/$Tfm" -Filter *.msix |
  Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $msix) { throw "No .msix produced." }
Write-Host "MSIX: $($msix.FullName)"

Write-Host "Generating self-signed DEV certificate ($CertSubject)..."
$cert = New-SelfSignedCertificate `
  -Type Custom -Subject $CertSubject -KeyUsage DigitalSignature `
  -FriendlyName "Mini Grocery POS (DEV self-signed)" `
  -CertStoreLocation "Cert:\CurrentUser\My" `
  -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")

$pfx = Join-Path $env:TEMP "minigrocerypos-dev.pfx"
$cer = Join-Path (Split-Path $msix.FullName) "MiniGroceryPOS.cer"
$pwd = "dev-$([guid]::NewGuid().ToString('N'))"
$sec = ConvertTo-SecureString -String $pwd -Force -AsPlainText
Export-PfxCertificate -Cert $cert -FilePath $pfx -Password $sec | Out-Null
Export-Certificate -Cert $cert -FilePath $cer | Out-Null

$signtool = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin\*\x64\signtool.exe" |
  Sort-Object FullName -Descending | Select-Object -First 1
if (-not $signtool) { throw "signtool.exe not found (install the Windows 10/11 SDK)." }

Write-Host "Signing..."
& $signtool.FullName sign /fd SHA256 /f $pfx /p $pwd $msix.FullName
if ($LASTEXITCODE -ne 0) { throw "signtool failed ($LASTEXITCODE)." }

Write-Host ""
Write-Host "Done."
Write-Host "  MSIX: $($msix.FullName)"
Write-Host "  Cert: $cer"
Write-Host "Install cert into Trusted People, then double-click the .msix. See docs/releasing.md."
