<#
.SYNOPSIS
  Deploys the committed code to the production server (PRD section 22). Run from the PC.

.DESCRIPTION
  Normal deploy:
    1. Checks the working tree is clean, the commit is pushed to origin/main and CI passed for it
       ("never deploy untested code").
    2. Uploads that exact commit (git archive) to the server over SSH.
    3. Runs deploy/server/deploy.sh there: build image, backup, migrations, start, health check,
       automatic rollback if the new version is unhealthy.

  First time (-Setup): prepares the server (setup.sh), uploads the backup certificate and asks for the
  production settings on the server (configure.sh; the LiveKit secret is typed at a hidden prompt there).

  Nothing secret is stored in this script or passed on a command line.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\deploy.ps1 -Setup -WebOrigin https://alnoor.pages.dev
  powershell -ExecutionPolicy Bypass -File scripts\deploy.ps1
#>
[CmdletBinding()]
param(
    # Server address. Default: PUBLIC_IP in ~/.oci/alnoor-ids.env (written when the server was created).
    [string]$Server,
    [string]$SshKey = (Join-Path $HOME '.ssh\alnoor_oracle'),
    [switch]$Setup,
    # Public name of the API. Default: the server's IP address (free Let's Encrypt IP certificate; no domain needed).
    [string]$ApiHost,
    [string]$WebOrigin,
    # Optional. Public certificate for encrypted backups (scripts/new-backup-key.ps1). Without it backups are off
    # (owner decision 2026-11-30).
    [string]$BackupCert = (Join-Path $HOME 'ALNoor-backup-key\backup-cert.pem'),
    # Emergency only: deploy a commit whose CI result is not green.
    [switch]$SkipCiCheck
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent $PSScriptRoot
$Repo = 'ABSCoder1981/alnoor'

function Invoke-Native([string]$Exe, [string[]]$Arguments) {
    & $Exe @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Exe failed (exit code $LASTEXITCODE)." }
}

if (-not $Server) {
    $ids = Join-Path $HOME '.oci\alnoor-ids.env'
    if (Test-Path $ids) {
        $line = Get-Content $ids | Where-Object { $_ -like 'PUBLIC_IP=*' } | Select-Object -Last 1
        if ($line) { $Server = $line.Substring('PUBLIC_IP='.Length).Trim() }
    }
    if (-not $Server) { throw 'Server address unknown. Pass -Server <ip>.' }
}
if (-not (Test-Path $SshKey)) { throw "SSH key not found: $SshKey" }
$Target = "ubuntu@$Server"
$SshOptions = @('-i', $SshKey, '-o', 'StrictHostKeyChecking=accept-new')

Push-Location $RepoRoot
try {
    # 1. Only committed, pushed and tested code.
    if (git status --porcelain) { throw 'There are uncommitted changes. Commit and push first.' }
    Invoke-Native git @('fetch', '--quiet', 'origin', 'main')
    $commit = (git rev-parse HEAD).Trim()
    git merge-base --is-ancestor $commit origin/main
    if ($LASTEXITCODE -ne 0) { throw "Commit $commit is not on origin/main. Push it first." }
    $tag = $commit.Substring(0, 12)

    if (-not $SkipCiCheck) {
        $runs = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repo/actions/runs?head_sha=$commit&event=push" -Headers @{ 'User-Agent' = 'alnoor-deploy' }
        $ci = $runs.workflow_runs | Where-Object { $_.name -eq 'CI' } | Select-Object -First 1
        if (-not $ci) { throw "No CI run found for $tag yet. Wait for it on GitHub (Actions tab)." }
        if ($ci.status -ne 'completed') { throw "CI for $tag is still running. Try again when it is finished." }
        if ($ci.conclusion -ne 'success') { throw "CI for $tag did not pass ($($ci.conclusion)). Fix it before deploying." }
        Write-Host "CI passed for $tag."
    } else {
        Write-Warning 'Skipping the CI check (emergency use only).'
    }

    # 2. Upload exactly this commit.
    $archive = Join-Path ([IO.Path]::GetTempPath()) "alnoor-$tag.tar.gz"
    Invoke-Native git @('archive', '--format=tar.gz', '-o', $archive, $commit)
    Write-Host "Uploading $tag to $Server ..."
    Invoke-Native scp ($SshOptions + @('-q', $archive, "${Target}:/tmp/alnoor-$tag.tar.gz"))
    Remove-Item $archive

    if ($Setup) {
        if (-not $WebOrigin) { throw 'Pass -WebOrigin, e.g. https://alnoor.pages.dev' }
        if (-not $ApiHost) { $ApiHost = $Server }

        Write-Host 'Preparing the server (packages, Docker, firewall) ...'
        Invoke-Native ssh ($SshOptions + @('-t', $Target,
            "set -e; rm -rf /tmp/alnoor-setup; mkdir /tmp/alnoor-setup; tar -xzf /tmp/alnoor-$tag.tar.gz -C /tmp/alnoor-setup; sudo bash /tmp/alnoor-setup/deploy/server/setup.sh"))
        if (Test-Path $BackupCert) {
            Invoke-Native scp ($SshOptions + @('-q', $BackupCert, "${Target}:/opt/alnoor/backup-cert.pem"))
        } else {
            Write-Host 'No backup certificate: database backups stay turned off.'
        }
        Write-Host 'Production settings (you will be asked for the LiveKit API key and secret on the server) ...'
        # A new SSH session, so the docker group from setup.sh applies.
        Invoke-Native ssh ($SshOptions + @('-t', $Target,
            "bash /tmp/alnoor-setup/deploy/server/configure.sh --api-host '$ApiHost' --web-origin '$WebOrigin' && rm -rf /tmp/alnoor-setup"))
    }

    # 3. Deploy on the server.
    Invoke-Native ssh ($SshOptions + @('-t', $Target,
        "set -e; d=/opt/alnoor/releases/$tag; rm -rf `$d; mkdir -p `$d; tar -xzf /tmp/alnoor-$tag.tar.gz -C `$d; rm /tmp/alnoor-$tag.tar.gz; bash `$d/deploy/server/deploy.sh $tag"))
    Write-Host "Deployed $tag." -ForegroundColor Green
}
finally {
    Pop-Location
}
