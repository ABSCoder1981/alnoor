#!/usr/bin/env bash
# Shared settings for the server scripts. Layout on the server:
#   /opt/alnoor/.env                 secrets (chmod 600), made by configure.sh
#   /opt/alnoor/releases/<commit>/   uploaded source of each deploy (last 3 kept)
#   /opt/alnoor/current              link to the release that is running
#   /opt/alnoor/state/               current tag and deploy history
#   /opt/alnoor/backups/             encrypted database backups
#   /opt/alnoor/app-release/         the published Android app: latest.json + APK (put there by scripts/publish-apk.ps1)
#   /opt/alnoor/backup-cert.pem      PUBLIC certificate backups are encrypted to (the private key stays on the owner's PC)
set -euo pipefail

# ALNOOR_HOME can be changed for the CI test of these scripts; on the server it is always /opt/alnoor.
ALNOOR_HOME="${ALNOOR_HOME:-/opt/alnoor}"
STATE="$ALNOOR_HOME/state"
# shellcheck disable=SC2034 # used by backup.sh, which sources this file
BACKUPS="$ALNOOR_HOME/backups"
ENV_FILE="$ALNOOR_HOME/.env"

log() { echo "$(date -u +%FT%TZ) $*"; }
die() { log "ERROR: $*" >&2; exit 1; }

current_tag() { cat "$STATE/current-tag" 2>/dev/null || true; }

# docker compose for the ALNoor stack. Uses the release in $RELEASE_DIR if set, else the running one.
compose() {
  local dir="${RELEASE_DIR:-$ALNOOR_HOME/current}"
  # Created here, as the deploying user, so the PC can upload the app into it with scp (Docker would make it root-owned).
  mkdir -p "$ALNOOR_HOME/app-release"
  APP_RELEASE_DIR="$ALNOOR_HOME/app-release" ALNOOR_TAG="${ALNOOR_TAG:-$(current_tag)}" \
    docker compose -p alnoor --env-file "$ENV_FILE" -f "$dir/deploy/compose.yml" "$@"
}

# Waits until the API answers its readiness check (database included) inside the Docker network.
wait_for_api() {
  for _ in $(seq 1 60); do
    if compose exec -T caddy wget -q -O /dev/null http://api:8080/health 2>/dev/null; then
      return 0
    fi
    sleep 2
  done
  return 1
}

require_env_file() {
  [ -f "$ENV_FILE" ] || die "$ENV_FILE is missing. Run deploy/server/configure.sh first."
  [ "$(stat -c %a "$ENV_FILE")" = "600" ] || die "$ENV_FILE must be chmod 600."
}
