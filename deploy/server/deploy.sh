#!/usr/bin/env bash
# Deploys the release this script belongs to (PRD 22.3). Normally started by scripts/deploy.ps1 on the PC:
#   bash /opt/alnoor/releases/<commit>/deploy/server/deploy.sh <commit>
#   bash /opt/alnoor/current/deploy/server/deploy.sh --restart     # re-read .env, same version
# Steps: build image -> back up database -> apply migrations -> start new API -> health check.
# If the new API is not healthy, the previous version is started again automatically.
set -euo pipefail
# shellcheck source=common.sh
source "$(dirname "$0")/common.sh"
require_env_file

if [ "${1:-}" = "--restart" ]; then
  compose up -d
  wait_for_api || die "API is not healthy after restart. Look at: docker logs alnoor-api-1"
  log "Restarted $(current_tag)."
  exit 0
fi

TAG="${1:?usage: deploy.sh <commit>}"
[[ "$TAG" =~ ^[0-9a-f]{7,40}$ ]] || die "Tag must be a commit id."
RELEASE_DIR="$(cd "$(dirname "$0")/../.." && pwd)"
export RELEASE_DIR
PREVIOUS="$(current_tag)"
[ "$PREVIOUS" != "$TAG" ] || log "Version $TAG is already running; deploying it again."

log "Building alnoor-api:$TAG (takes a few minutes the first time) ..."
docker build --pull -t "alnoor-api:$TAG" "$RELEASE_DIR/backend"

if [ -n "$PREVIOUS" ] && docker ps --format '{{.Names}}' | grep -q '^alnoor-postgres-1$'; then
  log "Backing up the database before changing it ..."
  bash "$RELEASE_DIR/deploy/server/backup.sh" predeploy
fi

export ALNOOR_TAG="$TAG"
compose up -d --wait postgres
log "Applying database migrations ..."
# The bundle reads the connection string from the same environment as the API.
compose run --rm --no-deps -T --entrypoint /app/efbundle api

log "Starting the new version ..."
compose up -d --remove-orphans
if ! wait_for_api; then
  log "The new version is not healthy. Its last log lines:"
  docker logs --tail 30 alnoor-api-1 2>&1 | sed 's/^/  /' || true
  if [ -n "$PREVIOUS" ]; then
    log "Rolling back to $PREVIOUS ..."
    RELEASE_DIR="$ALNOOR_HOME/releases/$PREVIOUS" ALNOOR_TAG="$PREVIOUS" compose up -d --remove-orphans
    wait_for_api && log "Rolled back; $PREVIOUS is running again." || log "Rollback is not healthy either. Check the server."
  fi
  die "Deploy of $TAG failed."
fi

# Record the new version, then keep only the last 3 releases and images (PRD 22.3 rollback).
echo "$TAG" > "$STATE/current-tag"
echo "$(date -u +%FT%TZ) $TAG" >> "$STATE/history"
ln -sfn "$RELEASE_DIR" "$ALNOOR_HOME/current"
keep="$(awk '{print $2}' "$STATE/history" | tac | awk '!seen[$0]++' | head -3)"
for dir in "$ALNOOR_HOME"/releases/*/; do
  name="$(basename "$dir")"
  grep -qx "$name" <<<"$keep" || rm -rf "$dir"
done
docker images alnoor-api --format '{{.Tag}}' | while read -r t; do
  grep -qx "$t" <<<"$keep" || docker rmi "alnoor-api:$t" >/dev/null || true
done
docker image prune -f >/dev/null
log "Deployed $TAG. https://$(sed -n 's/^API_HOST=//p' "$ENV_FILE")/health"
