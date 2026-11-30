#!/usr/bin/env bash
# Starts the previous version again (or a given one of the last 3):
#   bash /opt/alnoor/current/deploy/server/rollback.sh [commit]
# The database is NOT rolled back: migrations are written to work with the previous version (PRD 22.3).
# To undo data changes as well, restore the pre-deploy backup (docs/deployment.md, "Restore").
set -euo pipefail
# shellcheck source=common.sh
source "$(dirname "$0")/common.sh"
require_env_file

CURRENT="$(current_tag)"
TARGET="${1:-$(awk '{print $2}' "$STATE/history" | tac | awk -v c="$CURRENT" '$0 != c && !seen[$0]++' | head -1)}"
[ -n "$TARGET" ] || die "No earlier version to roll back to."
[ -d "$ALNOOR_HOME/releases/$TARGET" ] || die "Release $TARGET is no longer on the server (only the last 3 are kept)."
docker image inspect "alnoor-api:$TARGET" >/dev/null 2>&1 || die "Image alnoor-api:$TARGET is missing."

log "Rolling back from $CURRENT to $TARGET ..."
export RELEASE_DIR="$ALNOOR_HOME/releases/$TARGET" ALNOOR_TAG="$TARGET"
compose up -d --remove-orphans
wait_for_api || die "$TARGET is not healthy. Look at: docker logs alnoor-api-1"
echo "$TARGET" > "$STATE/current-tag"
echo "$(date -u +%FT%TZ) $TARGET rollback" >> "$STATE/history"
ln -sfn "$RELEASE_DIR" "$ALNOOR_HOME/current"
log "Now running $TARGET."
