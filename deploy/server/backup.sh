#!/usr/bin/env bash
# Encrypted database backup (PRD 22.3): pg_dump -> encrypted to the owner's PUBLIC certificate -> file.
#   backup.sh daily       nightly (cron): keeps 7 daily + 4 weekly (Sunday) copies, sends a copy off-site
#   backup.sh predeploy   before each deploy: keeps the last 3
# The server can make backups but cannot read them: only the private key on the owner's PC can decrypt.
# Optional files:
#   /opt/alnoor/backup-upload-url   write-only "pre-authenticated request" URL of an Oracle Object Storage bucket
#   /opt/alnoor/backup-ping-url     URL opened after each successful nightly backup (e.g. healthchecks.io)
set -euo pipefail
# shellcheck source=common.sh
source "$(dirname "$0")/common.sh"

KIND="${1:-daily}"
CERT="$ALNOOR_HOME/backup-cert.pem"
case "$KIND" in daily|predeploy) ;; *) die "usage: backup.sh daily|predeploy" ;; esac
# Backups are OFF unless the owner puts a backup certificate on the server (owner decision 2026-11-30:
# no backups for the pilot). To turn them on: docs/deployment.md section 8.
if [ ! -f "$CERT" ]; then
  log "Backups are turned off (no $CERT). Nothing was backed up."
  exit 0
fi

dir="$BACKUPS/$KIND"
file="$dir/alnoor-$(date -u +%Y%m%d-%H%M%S).dump.cms"
umask 077
# pipefail: a failing pg_dump fails the backup, even though openssl would still write a (useless) file.
compose exec -T postgres pg_dump -U alnoor -d alnoor --format=custom --compress=9 \
  | openssl cms -encrypt -binary -aes256 -stream -outform DER -out "$file.part" "$CERT"
mv "$file.part" "$file"
log "Backup written: $file ($(du -h "$file" | cut -f1))"

# Keeps the newest N backups in a folder. An empty folder is fine (ls finds nothing; that is not an error).
keep() { { ls -1t "$1"/*.dump.cms 2>/dev/null || true; } | tail -n +"$(( $2 + 1 ))" | xargs -r rm -f; }
if [ "$KIND" = predeploy ]; then
  keep "$dir" 3
  exit 0
fi

[ "$(date -u +%u)" != 7 ] || cp "$file" "$BACKUPS/weekly/"
keep "$BACKUPS/daily" 7
keep "$BACKUPS/weekly" 4

if [ -f "$ALNOOR_HOME/backup-upload-url" ]; then
  curl -fsS --retry 3 --max-time 300 --upload-file "$file" "$(cat "$ALNOOR_HOME/backup-upload-url")$(basename "$file")" \
    || die "Off-site copy failed (the local backup is kept)."
  log "Off-site copy uploaded."
fi

used="$(df --output=pcent / | tail -1 | tr -dc '0-9')"
[ "$used" -lt 80 ] || log "WARNING: disk is ${used}% full."

if [ -f "$ALNOOR_HOME/backup-ping-url" ]; then
  curl -fsS --retry 3 --max-time 30 "$(cat "$ALNOOR_HOME/backup-ping-url")" >/dev/null || log "Could not send the backup ping."
fi
