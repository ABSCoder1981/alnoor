#!/usr/bin/env bash
# Loads a DECRYPTED backup (made by backup.sh, decrypted on the owner's PC by scripts/restore-backup.ps1).
#   restore.sh test <file.dump>       loads it into a temporary database, prints row counts, drops it
#   restore.sh replace <file.dump>    REPLACES the live database (takes a safety backup first, stops the API meanwhile)
# The file is deleted afterwards in both cases.
set -euo pipefail
# shellcheck source=common.sh
source "$(dirname "$0")/common.sh"

MODE="${1:?usage: restore.sh test|replace <file.dump>}"
FILE="${2:?usage: restore.sh test|replace <file.dump>}"
[ -f "$FILE" ] || die "$FILE not found."
trap 'shred -u "$FILE" 2>/dev/null || rm -f "$FILE"' EXIT
chmod 600 "$FILE"

counts() {
  compose exec -T postgres psql -U alnoor -d "$1" -c "
    select 'users' as table, count(*) from \"Users\"
    union all select 'classes', count(*) from \"Classes\"
    union all select 'sessions', count(*) from \"ClassSessions\"
    union all select 'attendance', count(*) from \"Attendance\""
}

case "$MODE" in
  test)
    compose exec -T postgres dropdb -U alnoor --if-exists restore_test
    compose exec -T postgres createdb -U alnoor restore_test
    compose exec -T postgres pg_restore -U alnoor -d restore_test --no-owner --exit-on-error < "$FILE"
    counts restore_test
    compose exec -T postgres dropdb -U alnoor restore_test
    log "RESTORE TEST PASSED (live database not touched)."
    ;;
  replace)
    bash "$(dirname "$0")/backup.sh" predeploy
    compose stop api
    compose exec -T postgres pg_restore -U alnoor -d alnoor --clean --if-exists --no-owner --single-transaction \
      --exit-on-error < "$FILE" || { compose start api; die "Restore failed; the database was not changed."; }
    counts alnoor
    compose start api
    wait_for_api || die "API is not healthy after the restore."
    log "Live database replaced from the backup."
    ;;
  *) die "usage: restore.sh test|replace <file.dump>" ;;
esac
