<#
.SYNOPSIS
  One-click local development start: opens LiveKit, the API and the web app, each in its own window.

.DESCRIPTION
  1. Window "ALNoor LiveKit": scripts/livekit-dev.ps1 (also refreshes the LiveKit settings in user-secrets).
  2. Window "ALNoor API": waits until LiveKit is up, then runs the API with the "lan" profile so phones
     on the same Wi-Fi can reach it.
  3. Window "ALNoor Web": installs web packages if missing, then runs the Vite dev server.
  Then it waits for the API health check and opens http://localhost:5173 in the browser.

  A part that is already running (its port is in use) is not started again.
  Stop everything by closing the three windows (or Ctrl+C in each). Development only.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\start-dev.ps1
#>
[CmdletBinding()]
param(
    [switch]$NoBrowser
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent $PSScriptRoot
$DotnetDir = 'C:\Program Files\dotnet'

function Test-PortListening([int]$Port) {
    $null -ne (Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1)
}

function Start-DevWindow([string]$Title, [string]$Command) {
    $full = "`$Host.UI.RawUI.WindowTitle = '$Title'; `$env:Path = '$DotnetDir;' + `$env:Path; `$env:DOTNET_NOLOGO = '1'; $Command"
    Start-Process powershell -ArgumentList @('-NoExit', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', $full) | Out-Null
}

if (-not (Test-Path (Join-Path $RepoRoot '.env'))) {
    throw "No .env file. Do the first-time setup in README.md first."
}

function Get-WifiAddress {
    $route = Get-NetRoute -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue | Sort-Object RouteMetric | Select-Object -First 1
    if ($null -eq $route) { return $null }
    (Get-NetIPAddress -InterfaceIndex $route.InterfaceIndex -AddressFamily IPv4 | Select-Object -First 1).IPAddress
}

# 0. If the PC's network address changed since LiveKit started, phones cannot reach it: restart LiveKit and the API.
$ip = Get-WifiAddress
$liveKit = Get-CimInstance Win32_Process -Filter "Name='livekit-server.exe'" | Select-Object -First 1
if ($liveKit -and $ip -and $liveKit.CommandLine -match '--node-ip\s+(\S+)' -and $Matches[1] -ne $ip) {
    Write-Host "Network address changed ($($Matches[1]) -> $ip). Restarting LiveKit and the API ..." -ForegroundColor Yellow
    Stop-Process -Id $liveKit.ProcessId -Force
    Get-Process ALNoor.Api -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 2
}

# 1. LiveKit
if (Test-PortListening 7880) {
    Write-Host "LiveKit is already running (port 7880)."
} else {
    Write-Host "Starting LiveKit ..."
    Start-DevWindow 'ALNoor LiveKit' "Set-Location '$RepoRoot'; & '.\scripts\livekit-dev.ps1'"
}

# 2. API: start after LiveKit, because livekit-dev.ps1 updates the API's LiveKit settings first.
if (Test-PortListening 5080) {
    Write-Host "API is already running (port 5080). Restart it if your Wi-Fi address changed."
} else {
    Write-Host "Starting API ..."
    $wait = "Write-Host 'Waiting for LiveKit ...'; while (-not (Get-NetTCPConnection -LocalPort 7880 -State Listen -ErrorAction SilentlyContinue)) { Start-Sleep -Seconds 1 }"
    Start-DevWindow 'ALNoor API' "$wait; Set-Location '$RepoRoot\backend'; dotnet run --project src/ALNoor.Api --launch-profile lan"
}

# 3. Web
if (Test-PortListening 5173) {
    Write-Host "Web app is already running (port 5173)."
} else {
    Write-Host "Starting web app ..."
    $install = "if (-not (Test-Path node_modules)) { npm install }"
    Start-DevWindow 'ALNoor Web' "Set-Location '$RepoRoot\web'; $install; npm run dev"
}

# Wait for the API to be healthy (first build can take a minute).
Write-Host "Waiting for the API health check ..."
$healthy = $false
for ($i = 0; $i -lt 120; $i++) {
    try {
        $r = Invoke-WebRequest -Uri 'http://localhost:5080/health' -UseBasicParsing -TimeoutSec 3
        if ($r.StatusCode -eq 200) { $healthy = $true; break }
    } catch { }
    Start-Sleep -Seconds 2
}

$ip = Get-WifiAddress

Write-Host ""
if ($healthy) {
    Write-Host "Ready." -ForegroundColor Green
    Write-Host "  Teacher web app:  http://localhost:5173"
    if ($ip) { Write-Host "  Android phone:    server address http://${ip}:5080  (same Wi-Fi)" }
    Write-Host "  Emulator:         server address http://10.0.2.2:5080"
    Write-Host "Keep the three ALNoor windows open while testing; close them to stop."
    if (-not $NoBrowser) { Start-Process 'http://localhost:5173' }
} else {
    Write-Host "The API did not become healthy within 4 minutes. Look at the 'ALNoor API' window for the error." -ForegroundColor Red
    exit 1
}
