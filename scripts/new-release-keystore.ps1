<#
.SYNOPSIS
  Creates the signing key for release Android APKs (PRD section 22.3). Runs automatically the first time
  scripts\build-release-apk.ps1 is used; nothing has to be typed.

.DESCRIPTION
  Android installs only signed apps, and an update installs over the old app only if it is signed with the SAME
  key. This script makes that key once:
    %USERPROFILE%\ALNoor-release-key\alnoor-release.jks     the key
    %USERPROFILE%\ALNoor-release-key\password.dpapi         its random password, encrypted with Windows DPAPI:
                                                            only this Windows user on this PC can read it
  Owner decision (2026-11-30): no USB copy. If this PC is lost, a new key is made and students install the new
  app once (uninstall the old one first) and log in again. Never put these files in Git, chat or email.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\new-release-keystore.ps1
#>
[CmdletBinding()]
param(
    [string]$Keystore = (Join-Path $HOME 'ALNoor-release-key\alnoor-release.jks')
)

$ErrorActionPreference = 'Stop'
$folder = Split-Path $Keystore
$passwordFile = Join-Path $folder 'password.dpapi'
$keytool = 'C:\Program Files\Android\Android Studio\jbr\bin\keytool.exe'
if (-not (Test-Path $keytool)) { $keytool = (Get-Command keytool -ErrorAction Stop).Source }
if (Test-Path $Keystore) { throw "$Keystore already exists. Keep using it: a new key cannot update the installed app." }
New-Item -ItemType Directory -Force $folder | Out-Null

# 32 random bytes as hex: strong, and safe to pass through environment variables.
$bytes = New-Object byte[] 32
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
$password = -join ($bytes | ForEach-Object { $_.ToString('x2') })

try {
    # keytool reads the password from an environment variable of its own process (not the command line).
    $env:ALNOOR_NEW_KEY_PASSWORD = $password
    & $keytool -genkeypair -keystore $Keystore -storetype PKCS12 -alias alnoor -keyalg RSA -keysize 4096 `
        -validity 10000 -dname 'CN=ALNoor' -storepass:env ALNOOR_NEW_KEY_PASSWORD
    if ($LASTEXITCODE -ne 0) { throw 'keytool failed; nothing was created.' }
} finally {
    Remove-Item Env:ALNOOR_NEW_KEY_PASSWORD -ErrorAction SilentlyContinue
}

ConvertTo-SecureString $password -AsPlainText -Force | ConvertFrom-SecureString | Set-Content -Encoding ascii $passwordFile
foreach ($f in $Keystore, $passwordFile) { icacls $f /inheritance:r /grant:r "$($env:USERNAME):(R,W)" | Out-Null }

Write-Host "Created the app signing key in $folder" -ForegroundColor Green
