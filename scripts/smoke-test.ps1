#requires -Version 5.1
<#
.SYNOPSIS
  Check that a running Mini Grocery POS service actually serves the API *and* the back office.

.DESCRIPTION
  Needs no elevation. Exits non-zero on the first failing check, so it is safe to chain after a
  deploy. It exists because tests/Api.Tests cannot cover static files: WebApplicationFactory boots
  the API with src/Api as content root and that project has no wwwroot, so the Blazor assets only
  exist in a publish. A middleware-order bug once made every asset return index.html (and all of
  /_framework return 500) while the whole test suite stayed green.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\scripts\smoke-test.ps1
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\scripts\smoke-test.ps1 -BaseUrl http://localhost:5099
#>
param(
  [string]$BaseUrl = "http://localhost:5000",
  [int]   $TimeoutSec = 15
)

$ErrorActionPreference = "Stop"
$BaseUrl = $BaseUrl.TrimEnd('/')
$script:Failures = 0

function Invoke-Probe {
  param([string]$Path, [hashtable]$Headers = @{})
  $uri = "$BaseUrl$Path"
  try {
    $r = Invoke-WebRequest -Uri $uri -UseBasicParsing -TimeoutSec $TimeoutSec -Headers $Headers
    return [pscustomobject]@{
      Status   = [int]$r.StatusCode
      Type     = [string]$r.Headers['Content-Type']
      Encoding = [string]$r.Headers['Content-Encoding']
      Length   = $r.RawContentLength
      Body     = $r.Content
    }
  } catch [Net.WebException] {
    $resp = $_.Exception.Response
    if ($null -eq $resp) { throw }
    return [pscustomobject]@{
      Status   = [int]$resp.StatusCode
      Type     = [string]$resp.Headers['Content-Type']
      Encoding = [string]$resp.Headers['Content-Encoding']
      Length   = 0
      Body     = ''
    }
  }
}

function Test-Endpoint {
  param(
    [string]$Path,
    [int]$ExpectStatus,
    [string]$ExpectTypeLike,
    [string]$RejectTypeLike,
    [hashtable]$Headers = @{},
    [string]$ExpectEncoding
  )
  $label = if ($Path -eq '') { '/' } else { $Path }
  try { $p = Invoke-Probe -Path $Path -Headers $Headers }
  catch {
    Write-Host ("  FAIL  {0,-52} unreachable: {1}" -f $label, $_.Exception.Message.Split([char]10)[0]) -ForegroundColor Red
    $script:Failures++
    return
  }

  $problems = @()
  if ($p.Status -ne $ExpectStatus) { $problems += "status $($p.Status), expected $ExpectStatus" }
  if ($ExpectTypeLike -and $p.Type -notlike $ExpectTypeLike) { $problems += "content-type '$($p.Type)', expected like '$ExpectTypeLike'" }
  if ($RejectTypeLike -and $p.Type -like $RejectTypeLike)    { $problems += "content-type '$($p.Type)' must not match '$RejectTypeLike'" }
  if ($ExpectEncoding -and $p.Encoding -ne $ExpectEncoding)  { $problems += "content-encoding '$($p.Encoding)', expected '$ExpectEncoding'" }

  if ($problems.Count -eq 0) {
    Write-Host ("  ok    {0,-52} {1} {2}" -f $label, $p.Status, $p.Type) -ForegroundColor DarkGreen
  } else {
    Write-Host ("  FAIL  {0,-52} {1}" -f $label, ($problems -join '; ')) -ForegroundColor Red
    $script:Failures++
  }
  return $p
}

Write-Host ""
Write-Host "Smoke-testing $BaseUrl"
Write-Host ""

# --- the API ---------------------------------------------------------------
Write-Host "API:"
Test-Endpoint -Path "/api/meta/client-version" -ExpectStatus 200 -ExpectTypeLike "application/json*" | Out-Null
# The counter and back office poll this, with no token, to notice the server is back after an outage.
Test-Endpoint -Path "/api/health"              -ExpectStatus 200 | Out-Null
# The fallback authorization policy must still protect everything that is not AllowAnonymous.
Test-Endpoint -Path "/api/settings/store"      -ExpectStatus 401 | Out-Null
# Unknown API paths must 404, not 401 (no endpoint) and not HTML (the SPA fallback).
Test-Endpoint -Path "/api/does-not-exist"      -ExpectStatus 404 -RejectTypeLike "text/html*" | Out-Null

# --- the back office -------------------------------------------------------
Write-Host ""
Write-Host "Back office:"
$root = Test-Endpoint -Path "/" -ExpectStatus 200 -ExpectTypeLike "text/html*"

# Served as real JSON, not swallowed by the SPA fallback: the Blazor app reads its ApiUrl from here,
# so a text/html answer means the app boots against the wrong API.
Test-Endpoint -Path "/appsettings.json"        -ExpectStatus 200 -ExpectTypeLike "application/json*" | Out-Null
Test-Endpoint -Path "/_content/UI/css/pos.css" -ExpectStatus 200 -ExpectTypeLike "text/css*" | Out-Null
# A client-side route has no file behind it and must fall back to index.html.
Test-Endpoint -Path "/products"                -ExpectStatus 200 -ExpectTypeLike "text/html*" | Out-Null

# --- the Blazor runtime ----------------------------------------------------
Write-Host ""
Write-Host "Blazor runtime:"
# Read the fingerprinted loader out of the served index.html so this never goes stale.
$loader = $null
if ($root -and $root.Body -match 'src="(_framework/blazor\.webassembly[^"]*\.js)"') { $loader = $Matches[1] }
if (-not $loader) {
  Write-Host "  FAIL  could not find the blazor.webassembly script tag in the served index.html" -ForegroundColor Red
  $script:Failures++
} else {
  Test-Endpoint -Path "/$loader" -ExpectStatus 200 -ExpectTypeLike "*javascript*" | Out-Null
  # Precompressed variants: UseBlazorFrameworkFiles' ContentEncodingNegotiator should hand back the
  # .br file rather than the raw one.
  Test-Endpoint -Path "/$loader" -ExpectStatus 200 -Headers @{ 'Accept-Encoding' = 'br' } -ExpectEncoding 'br' | Out-Null
}

# A .wasm assembly and the ICU globalization data: the two content types plain static files get
# wrong or refuse outright.
$fw = "C:\POS\api\wwwroot\_framework"
if (Test-Path $fw) {
  $wasm = Get-ChildItem $fw -Filter *.wasm -File | Select-Object -First 1
  $dat  = Get-ChildItem $fw -Filter *.dat  -File | Select-Object -First 1
  if ($wasm) { Test-Endpoint -Path "/_framework/$($wasm.Name)" -ExpectStatus 200 -RejectTypeLike "text/html*" | Out-Null }
  if ($dat)  { Test-Endpoint -Path "/_framework/$($dat.Name)"  -ExpectStatus 200 -RejectTypeLike "text/html*" | Out-Null }
} else {
  Write-Host "  (skipped .wasm/.dat checks: $fw not found on this machine)" -ForegroundColor DarkGray
}

# --- result ----------------------------------------------------------------
Write-Host ""
if ($script:Failures -gt 0) {
  Write-Host "$($script:Failures) check(s) FAILED." -ForegroundColor Red
  Write-Host "The Windows Event Log (Application) carries the server-side exception, if there was one."
  exit 1
}
Write-Host "All checks passed." -ForegroundColor Green
exit 0
