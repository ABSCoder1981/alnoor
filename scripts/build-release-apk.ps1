<#
.SYNOPSIS
  Builds the signed release APK for students' phones (PRD section 22.3).

.DESCRIPTION
  The first time, it creates the signing key automatically (scripts\new-release-keystore.ps1). Its password is read
  from the DPAPI-protected file next to the key and given only to this one Gradle build (environment variables of
  this process, cleared afterwards). The APK is checked with apksigner and copied to the Desktop.
  The version code is taken from the date and hour, so each new build can be installed over the previous one.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\build-release-apk.ps1 -ApiBaseUrl https://203.0.113.10 -VersionName 1.0.0
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ApiBaseUrl,
    [string]$VersionName = '1.0.0',
    [int]$VersionCode = [int](Get-Date -Format 'yyMMddHH'),
    [string]$Keystore = (Join-Path $HOME 'ALNoor-release-key\alnoor-release.jks'),
    [string]$OutputFolder = [Environment]::GetFolderPath('Desktop')
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent $PSScriptRoot
if ($ApiBaseUrl -notmatch '^https://[^/]+$') { throw 'ApiBaseUrl must be https://<host> (no path), e.g. https://203.0.113.10' }
if (-not $env:JAVA_HOME) { $env:JAVA_HOME = 'C:\Program Files\Android\Android Studio\jbr' }
if (-not (Test-Path $Keystore)) {
    Write-Host 'No app signing key yet: creating it (one time only) ...'
    & (Join-Path $PSScriptRoot 'new-release-keystore.ps1') -Keystore $Keystore
}

$passwordFile = Join-Path (Split-Path $Keystore) 'password.dpapi'
if (Test-Path $passwordFile) {
    $secure = ConvertTo-SecureString (Get-Content $passwordFile -Raw).Trim()
} else {
    $secure = Read-Host 'Release keystore password' -AsSecureString
}
$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
$names = 'ALNOOR_KEYSTORE_FILE', 'ALNOOR_KEYSTORE_PASSWORD', 'ALNOOR_API_BASE_URL', 'ALNOOR_VERSION_CODE', 'ALNOOR_VERSION_NAME'
try {
    $env:ALNOOR_KEYSTORE_PASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
    $env:ALNOOR_KEYSTORE_FILE = $Keystore
    $env:ALNOOR_API_BASE_URL = $ApiBaseUrl
    $env:ALNOOR_VERSION_CODE = "$VersionCode"
    $env:ALNOOR_VERSION_NAME = $VersionName

    Push-Location (Join-Path $RepoRoot 'android')
    try {
        # --no-configuration-cache: the cache would otherwise store the build settings, including the password.
        # --no-daemon: no background Gradle process keeps the password in memory after the build.
        & .\gradlew.bat --no-daemon --no-configuration-cache clean assembleRelease
        if ($LASTEXITCODE -ne 0) { throw 'Gradle build failed.' }
    } finally { Pop-Location }
}
finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
    foreach ($n in $names) { Remove-Item "Env:$n" -ErrorAction SilentlyContinue }
}

$apk = Join-Path $RepoRoot 'android\app\build\outputs\apk\release\app-release.apk'
if (-not (Test-Path $apk)) { throw "Signed APK not found at $apk (is the keystore password right?)." }

$sdk = (Get-Content (Join-Path $RepoRoot 'android\local.properties') | Where-Object { $_ -like 'sdk.dir=*' }) -replace '^sdk.dir=', '' -replace '\\\\', '\' -replace '\\:', ':'
$apksigner = Get-ChildItem (Join-Path $sdk 'build-tools') -Directory | Sort-Object { [version]($_.Name -replace '[^0-9.]', '') } | Select-Object -Last 1 |
    ForEach-Object { Join-Path $_.FullName 'apksigner.bat' }
& $apksigner verify --print-certs $apk | Select-String 'certificate (DN|SHA-256)'
if ($LASTEXITCODE -ne 0) { throw 'apksigner says the APK is not correctly signed.' }

$target = Join-Path $OutputFolder "ALNoor-$VersionName-$VersionCode.apk"
Copy-Item $apk $target -Force
Write-Host "Signed APK: $target" -ForegroundColor Green
Write-Host "Server: $ApiBaseUrl  Version: $VersionName ($VersionCode)"
