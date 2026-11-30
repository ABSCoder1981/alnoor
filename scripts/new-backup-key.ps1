<#
.SYNOPSIS
  Creates the key pair for encrypted database backups (PRD section 22.3). Run once, on the owner's PC.

.DESCRIPTION
  backup-cert.pem  PUBLIC. Goes to the server; backups are encrypted to it. The server cannot decrypt them.
  backup-key.pem   PRIVATE, protected by a passphrase you choose now. Needed to restore. Never put it on the server
                   or in Git. Keep a copy somewhere safe besides this PC (e.g. a USB stick), and write the
                   passphrase down separately. Without both, backups cannot be restored.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\new-backup-key.ps1
#>
[CmdletBinding()]
param(
    [string]$Folder = (Join-Path $HOME 'ALNoor-backup-key')
)

$ErrorActionPreference = 'Stop'
$openssl = 'C:\Program Files\Git\usr\bin\openssl.exe'
if (-not (Test-Path $openssl)) { $openssl = (Get-Command openssl -ErrorAction Stop).Source }

$key = Join-Path $Folder 'backup-key.pem'
$cert = Join-Path $Folder 'backup-cert.pem'
if (Test-Path $key) { throw "$key already exists. Keep using it; a new key could not read older backups." }
New-Item -ItemType Directory -Force $Folder | Out-Null

Write-Host 'Choose a passphrase for the backup key (asked twice). It is not shown while you type.'
# Ten years: the certificate only identifies the key; expiry is not checked when decrypting.
& $openssl req -x509 -newkey rsa:4096 -keyout $key -out $cert -days 3650 -subj '/CN=alnoor-backup'
if ($LASTEXITCODE -ne 0) { throw 'openssl failed; nothing was created.' }

# Only the current Windows user may read the private key.
icacls $key /inheritance:r /grant:r "$($env:USERNAME):(R,W)" | Out-Null

Write-Host ''
Write-Host "Created:" -ForegroundColor Green
Write-Host "  Public certificate (for the server): $cert"
Write-Host "  PRIVATE key (keep safe, never share): $key"
Write-Host 'Now copy the folder to a USB stick or other safe place, and store the passphrase separately.'
