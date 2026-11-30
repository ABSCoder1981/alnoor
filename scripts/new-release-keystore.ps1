<#
.SYNOPSIS
  Creates the private signing key for release Android APKs (PRD section 22.3). Run once, on the owner's PC.

.DESCRIPTION
  Every release APK must be signed with this SAME key, or phones refuse to install the update over the old app
  (students would have to uninstall first and log in again). So:
    - keep a copy of the keystore file somewhere safe besides this PC (e.g. a USB stick),
    - write down the password separately,
    - never put either in Git, chat or email.
  keytool asks for the password itself (twice).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\new-release-keystore.ps1
#>
[CmdletBinding()]
param(
    [string]$Keystore = (Join-Path $HOME 'ALNoor-release-key\alnoor-release.jks')
)

$ErrorActionPreference = 'Stop'
$keytool = 'C:\Program Files\Android\Android Studio\jbr\bin\keytool.exe'
if (-not (Test-Path $keytool)) { $keytool = (Get-Command keytool -ErrorAction Stop).Source }
if (Test-Path $Keystore) { throw "$Keystore already exists. Keep using it: a new key cannot update the installed app." }
New-Item -ItemType Directory -Force (Split-Path $Keystore) | Out-Null

Write-Host 'Choose a strong password for the release key (at least 12 characters). It is not shown.'
& $keytool -genkeypair -keystore $Keystore -storetype PKCS12 -alias alnoor -keyalg RSA -keysize 4096 -validity 10000 -dname 'CN=ALNoor'
if ($LASTEXITCODE -ne 0) { throw 'keytool failed; nothing was created.' }
icacls $Keystore /inheritance:r /grant:r "$($env:USERNAME):(R,W)" | Out-Null

Write-Host ''
Write-Host "Created $Keystore" -ForegroundColor Green
Write-Host 'Copy it to a USB stick or other safe place now, and store the password separately.'
