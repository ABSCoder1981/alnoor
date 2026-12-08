<#
.SYNOPSIS
  Publishes a signed APK, so every phone that has the app offers "Please update" (PRD FR-APP-01).

.DESCRIPTION
  1. Checks the APK: signed (apksigner), the ALNoor app, a release build (not a debug build).
  2. Refuses a version that is not newer than the one already published.
  3. Uploads the APK and a small latest.json (version, size, SHA-256, notes) to the server's app-release folder.
     The APK goes first and latest.json last, so a phone never sees a new version before its file is there.
  4. Downloads it back from the server over HTTPS and checks it is byte for byte the same.

  Phones check on start and when the app is opened again. A version published with -Required cannot be postponed:
  the phone asks again until the update is installed (use it only for a change old apps cannot work with).

  The signing key is not used here (the APK is already signed by build-release-apk.ps1) and nothing secret is
  uploaded or printed. Only the 2 newest APKs are kept on the server.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\publish-apk.ps1 -Notes "Front and back camera."
  powershell -ExecutionPolicy Bypass -File scripts\publish-apk.ps1 -Apk C:\Users\me\Desktop\ALNoor-1.0.4-26121001.apk -Required
#>
[CmdletBinding()]
param(
    # The APK to publish. Default: the newest ALNoor-*.apk in the folder build-release-apk.ps1 writes to (the Desktop).
    [string]$Apk,
    # Shown to the user in the update dialog ("What's new"). Plain text, up to 500 characters.
    [string]$Notes = '',
    # Phones may not postpone this update.
    [switch]$Required,
    # Server address. Default: PUBLIC_IP in ~/.oci/alnoor-ids.env (written when the server was created).
    [string]$Server,
    [string]$SshKey = (Join-Path $HOME '.ssh\alnoor_oracle'),
    [string]$ApkFolder = [Environment]::GetFolderPath('Desktop')
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent $PSScriptRoot
$RemoteDir = '/opt/alnoor/app-release'
$PackageName = 'com.alnoor.app'

function Invoke-Native([string]$Exe, [string[]]$Arguments) {
    & $Exe @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Exe failed (exit code $LASTEXITCODE)." }
}

if (-not $Apk) {
    $newest = Get-ChildItem -Path $ApkFolder -Filter 'ALNoor-*.apk' -File | Sort-Object LastWriteTime | Select-Object -Last 1
    if (-not $newest) { throw "No ALNoor-*.apk in $ApkFolder. Build one with scripts\build-release-apk.ps1 first." }
    $Apk = $newest.FullName
}
if (-not (Test-Path $Apk)) { throw "APK not found: $Apk" }
$Apk = (Resolve-Path $Apk).Path
if ($Notes.Length -gt 500) { throw 'Notes are longer than 500 characters.' }

if (-not $Server) {
    $ids = Join-Path $HOME '.oci\alnoor-ids.env'
    if (Test-Path $ids) {
        $line = Get-Content $ids | Where-Object { $_ -like 'PUBLIC_IP=*' } | Select-Object -Last 1
        if ($line) { $Server = $line.Substring('PUBLIC_IP='.Length).Trim() }
    }
    if (-not $Server) { throw 'Server address unknown. Pass -Server <ip>.' }
}
if (-not (Test-Path $SshKey)) { throw "SSH key not found: $SshKey" }
# apksigner is a Java program; use Android Studio's Java when none is set (as build-release-apk.ps1 does).
if (-not $env:JAVA_HOME) { $env:JAVA_HOME = 'C:\Program Files\Android\Android Studio\jbr' }
$Target = "ubuntu@$Server"
$SshOptions = @('-i', $SshKey, '-o', 'StrictHostKeyChecking=accept-new')

# --- 1. Check the APK ---------------------------------------------------------------------------------------
$sdk = (Get-Content (Join-Path $RepoRoot 'android\local.properties') | Where-Object { $_ -like 'sdk.dir=*' }) -replace '^sdk.dir=', '' -replace '\\\\', '\' -replace '\\:', ':'
$tools = Get-ChildItem (Join-Path $sdk 'build-tools') -Directory | Sort-Object { [version]($_.Name -replace '[^0-9.]', '') } | Select-Object -Last 1
& (Join-Path $tools.FullName 'apksigner.bat') verify --print-certs $Apk | Select-String 'certificate (DN|SHA-256)'
if ($LASTEXITCODE -ne 0) { throw 'apksigner says the APK is not correctly signed (or Java was not found).' }

$badging = & (Join-Path $tools.FullName 'aapt2.exe') dump badging $Apk
if ($LASTEXITCODE -ne 0) { throw 'aapt2 could not read the APK.' }
$package = $badging | Select-String "^package: name='([^']+)' versionCode='(\d+)' versionName='([^']+)'" | Select-Object -First 1
if (-not $package) { throw 'Could not read the version from the APK.' }
$name = $package.Matches[0].Groups[1].Value
$versionCode = [int]$package.Matches[0].Groups[2].Value
$versionName = $package.Matches[0].Groups[3].Value
if ($name -ne $PackageName) { throw "This APK is '$name', not the ALNoor app ($PackageName)." }
if ($badging | Select-String '^application-debuggable') { throw 'This is a debug build. Publish only the signed release APK (build-release-apk.ps1).' }
if ($versionName -notmatch '^[0-9A-Za-z][0-9A-Za-z._+-]{0,29}$') { throw "Version name '$versionName' has characters the server does not accept." }
$sha256 = (Get-FileHash -Algorithm SHA256 -Path $Apk).Hash.ToLowerInvariant()
$size = (Get-Item $Apk).Length
Write-Host "APK: $Apk"
Write-Host "Version $versionName ($versionCode), $([math]::Round($size / 1MB, 1)) MB, SHA-256 $sha256"

# --- 2. What is published now? ------------------------------------------------------------------------------
$currentJson = & ssh @SshOptions $Target "cat $RemoteDir/latest.json 2>/dev/null || true"
$minVersionCode = 0
if ($currentJson) {
    try {
        $current = ($currentJson -join "`n") | ConvertFrom-Json
        if ($versionCode -le [int]$current.versionCode) {
            throw "Version code $versionCode is not newer than the published $($current.versionName) ($($current.versionCode)). Build a new version first (the version code comes from the date and hour)."
        }
        $minVersionCode = [int]$current.minVersionCode
    } catch [System.ArgumentException] {
        Write-Warning 'The published latest.json could not be read; it will be replaced.'
    }
}
if ($Required) { $minVersionCode = $versionCode }

# --- 3. Upload: APK first, latest.json last -----------------------------------------------------------------
$remoteApk = "alnoor-$versionCode.apk"
Write-Host "Uploading to $Server ..."
Push-Location (Split-Path $Apk)
try {
    Invoke-Native scp ($SshOptions + @('-q', (Split-Path $Apk -Leaf), "${Target}:$RemoteDir/$remoteApk.part"))
}
finally { Pop-Location }

$manifest = [ordered]@{
    versionCode    = $versionCode
    versionName    = $versionName
    minVersionCode = $minVersionCode
    file           = $remoteApk
    sha256         = $sha256
    releaseNotes   = $Notes.Trim()
} | ConvertTo-Json
$manifestFile = Join-Path ([IO.Path]::GetTempPath()) 'alnoor-latest.json'
# UTF-8 without a byte-order mark (Windows PowerShell's Set-Content would add one).
[IO.File]::WriteAllText($manifestFile, $manifest, (New-Object Text.UTF8Encoding($false)))
try {
    Invoke-Native scp ($SshOptions + @('-q', $manifestFile, "${Target}:$RemoteDir/latest.json.part"))
}
finally { Remove-Item $manifestFile -ErrorAction SilentlyContinue }

# Same-folder renames are atomic, so the API never reads a half-written file. Keep the 2 newest APKs.
Invoke-Native ssh ($SshOptions + @($Target,
    "set -e; cd $RemoteDir; chmod 644 $remoteApk.part latest.json.part; mv -f $remoteApk.part $remoteApk; mv -f latest.json.part latest.json; ls -1t alnoor-*.apk | tail -n +3 | xargs -r rm -f --"))

# --- 4. Verify from the outside, as a phone would -----------------------------------------------------------
$check = Join-Path ([IO.Path]::GetTempPath()) 'alnoor-published-check.apk'
try {
    $latest = (& curl.exe -s --fail --max-time 30 "https://$Server/api/app/latest") | ConvertFrom-Json
    if ([int]$latest.versionCode -ne $versionCode -or $latest.sha256 -ne $sha256) { throw 'The server does not report the version just uploaded.' }
    Invoke-Native curl.exe @('-s', '--fail', '--max-time', '600', '-o', $check, "https://$Server/api/app/download")
    $downloaded = (Get-FileHash -Algorithm SHA256 -Path $check).Hash.ToLowerInvariant()
    if ($downloaded -ne $sha256) { throw 'The file downloaded from the server is not the file that was uploaded.' }
}
finally { Remove-Item $check -ErrorAction SilentlyContinue }

$mode = if ($Required) { 'REQUIRED (cannot be postponed)' } else { 'optional (users can choose Later)' }
Write-Host "Published $versionName ($versionCode), $mode." -ForegroundColor Green
Write-Host "Phones with the update feature offer it the next time the app is opened."
Write-Host "Download link for a first install (open it on the phone): https://$Server/api/app/download"
