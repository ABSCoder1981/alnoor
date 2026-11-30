<#
.SYNOPSIS
  Restore test (monthly, PRD 22.3 / AC-11) or full restore of an encrypted production backup.

.DESCRIPTION
  The backup is downloaded and decrypted on this PC (the private key never leaves it), then the decrypted copy is
  sent over SSH and loaded on the server. The decrypted copy is deleted on both sides afterwards.

  -Mode Test     Loads the newest backup into a temporary database "restore_test", prints row counts, drops it.
                 The live database is not touched.
  -Mode Replace  Disaster recovery: REPLACES the live database with the backup. Stops the API meanwhile.
                 Everything after the backup time is lost. Requires -Confirm REPLACE.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\restore-backup.ps1 -Mode Test
  powershell -ExecutionPolicy Bypass -File scripts\restore-backup.ps1 -Mode Replace -Backup daily/alnoor-20270101-213000.dump.cms -Confirm REPLACE
#>
[CmdletBinding()]
param(
    [ValidateSet('Test', 'Replace')][string]$Mode = 'Test',
    # Path below /opt/alnoor/backups on the server, e.g. daily/alnoor-20270101-213000.dump.cms. Default: newest daily.
    [string]$Backup,
    [string]$Confirm,
    [string]$Server,
    [string]$SshKey = (Join-Path $HOME '.ssh\alnoor_oracle'),
    [string]$PrivateKey = (Join-Path $HOME 'ALNoor-backup-key\backup-key.pem')
)

$ErrorActionPreference = 'Stop'
if ($Mode -eq 'Replace' -and $Confirm -ne 'REPLACE') { throw 'Replace overwrites the live database. Add -Confirm REPLACE if that is really what you want.' }
if (-not (Test-Path $PrivateKey)) { throw "Private backup key not found: $PrivateKey" }
if (-not $Server) {
    $line = Get-Content (Join-Path $HOME '.oci\alnoor-ids.env') -ErrorAction SilentlyContinue | Where-Object { $_ -like 'PUBLIC_IP=*' } | Select-Object -Last 1
    if ($line) { $Server = $line.Substring('PUBLIC_IP='.Length).Trim() } else { throw 'Pass -Server <ip>.' }
}
$openssl = 'C:\Program Files\Git\usr\bin\openssl.exe'
if (-not (Test-Path $openssl)) { $openssl = (Get-Command openssl -ErrorAction Stop).Source }
$Target = "ubuntu@$Server"
$SshOptions = @('-i', $SshKey, '-o', 'StrictHostKeyChecking=accept-new')

function Invoke-Native([string]$Exe, [string[]]$Arguments) {
    & $Exe @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Exe failed (exit code $LASTEXITCODE)." }
}

if (-not $Backup) {
    $Backup = (& ssh @SshOptions $Target 'cd /opt/alnoor/backups && ls -1t daily/*.dump.cms | head -1').Trim()
    if (-not $Backup) { throw 'No backups found on the server.' }
}
if ($Backup -notmatch '^(daily|weekly|predeploy)/alnoor-[0-9-]+\.dump\.cms$') { throw "Unexpected backup name: $Backup" }
Write-Host "Backup: $Backup"

$work = Join-Path ([IO.Path]::GetTempPath()) ("alnoor-restore-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
$encrypted = Join-Path $work 'backup.cms'
$plain = Join-Path $work 'backup.dump'
try {
    Invoke-Native scp ($SshOptions + @('-q', "${Target}:/opt/alnoor/backups/$Backup", $encrypted))
    Write-Host 'Decrypting (enter the backup key passphrase) ...'
    Invoke-Native $openssl @('cms', '-decrypt', '-binary', '-inform', 'DER', '-inkey', $PrivateKey, '-in', $encrypted, '-out', $plain)
    Invoke-Native scp ($SshOptions + @('-q', $plain, "${Target}:/tmp/alnoor-restore.dump"))

    # restore.sh deletes the decrypted copy on the server when it finishes.
    $serverMode = $Mode.ToLowerInvariant()
    Invoke-Native ssh ($SshOptions + @($Target, "bash /opt/alnoor/current/deploy/server/restore.sh $serverMode /tmp/alnoor-restore.dump"))
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
