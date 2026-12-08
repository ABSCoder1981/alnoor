#!/usr/bin/env bash
# CI test of the production stack and the server scripts (deploy, backup, restore, rollback, automatic rollback).
# Runs on a disposable Linux machine with Docker (GitHub Actions). Never run it on the real server.
#   bash deploy/test/deploy-test.sh
set -Eeuo pipefail # -E: the ERR trap below also fires inside functions
REPO="$(cd "$(dirname "$0")/../.." && pwd)"
ALNOOR_HOME="$(mktemp -d)/alnoor"
export ALNOOR_HOME
WORK="$(mktemp -d)"
CURRENT_STEP="start"
step() { CURRENT_STEP="$*"; echo; echo "=== $*"; }
# "::error::" lines become GitHub annotations, readable on the commit without opening the log.
annotate() { [ -z "${GITHUB_ACTIONS:-}" ] || echo "::error title=deploy test::$(printf '%s' "$*" | sed ':a;N;$!ba;s/%/%25/g;s/\n/%0A/g')"; }
fail() { echo "TEST FAILED: $*" >&2; annotate "Step '$CURRENT_STEP': $*"; exit 1; }
# Runs a server script, keeping its output so a failure can be shown in the annotation.
logged() { "$@" 2>&1 | tee "$WORK/last-command.log"; }
trap 'annotate "Step [$CURRENT_STEP]: command failed (line $LINENO): $BASH_COMMAND
$(tail -n 40 "$WORK/last-command.log" 2>/dev/null | cut -c1-400)"' ERR

cleanup() {
  status=$?
  if [ $status -ne 0 ]; then
    echo "--- container logs"; docker compose -p alnoor ls || true
    for c in alnoor-api-1 alnoor-caddy-1 alnoor-postgres-1; do
      echo "--- $c"; docker logs --tail 40 "$c" 2>&1 || true
      annotate "Last log lines of $c:
$(docker logs --tail 15 "$c" 2>&1 | cut -c1-300 || true)"
    done
  fi
  docker compose -p alnoor down -v --remove-orphans >/dev/null 2>&1 || true
  exit $status
}
trap cleanup EXIT

release() { # release <tag>: puts the committed source where scripts/deploy.ps1 puts it on the server
  mkdir -p "$ALNOOR_HOME/releases/$1"
  git -C "$REPO" archive HEAD | tar -x -C "$ALNOOR_HOME/releases/$1"
}
api() { curl -sk --resolve localhost:443:127.0.0.1 "$@"; }

step "Server folders, secrets and backup certificate (what setup.sh and configure.sh create)"
mkdir -p "$ALNOOR_HOME"/{releases,state,logs,backups/{daily,weekly,predeploy}}
openssl req -x509 -newkey rsa:2048 -noenc -keyout "$WORK/backup-key.pem" -out "$ALNOOR_HOME/backup-cert.pem" \
  -days 1 -subj /CN=alnoor-backup-test 2>/dev/null
cat > "$ALNOOR_HOME/.env" <<EOF
API_HOST=localhost
TLS_KIND=local
WEB_ORIGIN=https://app.test.example
LIVEKIT_URL=wss://livekit.test.example
LIVEKIT_API_KEY=test-key
LIVEKIT_API_SECRET=test-secret-0123456789-abcdefghijklmnop
POSTGRES_PASSWORD=$(openssl rand -hex 24)
JWT_SIGNING_KEY=$(openssl rand -base64 48 | tr -d '\n')
EOF
chmod 600 "$ALNOOR_HOME/.env"

TAG1="$(git -C "$REPO" rev-parse --short HEAD)"
TAG2=abcdef1
TAG_BAD=badbad1

step "First deploy ($TAG1)"
release "$TAG1"
logged bash "$ALNOOR_HOME/releases/$TAG1/deploy/server/deploy.sh" "$TAG1"
[ "$(cat "$ALNOOR_HOME/state/current-tag")" = "$TAG1" ] || fail "current tag not recorded"
[ "$(api https://localhost/health)" = "Healthy" ] || fail "health through Caddy (HTTPS)"
# Phones and browsers send no server name (SNI) to an IP address; the handshake must still work.
# (curl sends no SNI for an IP in the URL; the Host header still names the site, as API_HOST does in production.)
[ "$(curl -sk -H 'Host: localhost' https://127.0.0.1/health)" = "Healthy" ] || fail "HTTPS without SNI (client connecting to an IP address)"
docker port alnoor-postgres-1 >/dev/null 2>&1 && [ -n "$(docker port alnoor-postgres-1)" ] && fail "PostgreSQL port is published"

step "Admin command in the container: create the teacher, then log in through Caddy"
# shellcheck source=../server/common.sh
source "$ALNOOR_HOME/current/deploy/server/common.sh"
PASSWORD="Test-password-$(openssl rand -hex 4)"
compose run --rm --no-deps -T -e ALNOOR_ADMIN_PASSWORD="$PASSWORD" api seed-teacher --name "CI Teacher" --phone +919800000001
code=$(api -o "$WORK/login.json" -w '%{http_code}' -H 'Content-Type: application/json' \
  -d "{\"phoneNumber\":\"+919800000001\",\"password\":\"$PASSWORD\"}" https://localhost/api/auth/login)
[ "$code" = 200 ] || fail "login returned $code: $(cat "$WORK/login.json")"
grep -q accessToken "$WORK/login.json" || fail "no access token"
code=$(api -o /dev/null -w '%{http_code}' -H 'Content-Type: application/json' \
  -d '{"phoneNumber":"+919800000001","password":"wrong-password-123"}' https://localhost/api/auth/login)
[ "$code" = 401 ] || fail "wrong password returned $code"
docker logs alnoor-api-1 2>&1 | grep -q "$PASSWORD" && fail "password found in logs"

step "Published Android app: the update check and the download work through Caddy (what scripts/publish-apk.ps1 puts there)"
code=$(api -o /dev/null -w '%{http_code}' https://localhost/api/app/latest)
[ "$code" = 404 ] || fail "update check before any release returned $code"
head -c 200000 /dev/urandom > "$WORK/fake.apk"
apk_sha="$(sha256sum "$WORK/fake.apk" | cut -d' ' -f1)"
cp "$WORK/fake.apk" "$ALNOOR_HOME/app-release/alnoor-26120900.apk"
printf '{"versionCode":26120900,"versionName":"1.0.3","minVersionCode":0,"file":"alnoor-26120900.apk","sha256":"%s","releaseNotes":"Test"}' "$apk_sha" \
  > "$ALNOOR_HOME/app-release/latest.json"
chmod 644 "$ALNOOR_HOME"/app-release/*
code=$(api -o "$WORK/latest.json" -w '%{http_code}' https://localhost/api/app/latest)
[ "$code" = 200 ] || fail "update check returned $code"
grep -q "\"sha256\":\"$apk_sha\"" "$WORK/latest.json" || fail "update check does not describe the release: $(cat "$WORK/latest.json")"
code=$(api -o "$WORK/downloaded.apk" -w '%{http_code}' https://localhost/api/app/download)
[ "$code" = 200 ] || fail "download returned $code"
cmp "$WORK/fake.apk" "$WORK/downloaded.apk" || fail "downloaded file differs from the published one"
docker inspect alnoor-api-1 --format '{{range .Mounts}}{{.Destination}} rw={{.RW}}{{"\n"}}{{end}}' | grep -qx '/app-release rw=false' \
  || fail "the API can write to the published app folder"

step "Without a backup certificate, backups are off and nothing fails (owner decision 2026-11-30)"
mv "$ALNOOR_HOME/backup-cert.pem" "$WORK/cert-aside.pem"
logged bash "$ALNOOR_HOME/current/deploy/server/backup.sh" daily
grep -q "Backups are turned off" "$WORK/last-command.log" || fail "no 'backups off' message"
[ -z "$(ls -A "$ALNOOR_HOME/backups/daily")" ] || fail "a backup was written although backups are off"
mv "$WORK/cert-aside.pem" "$ALNOOR_HOME/backup-cert.pem"

step "Backup is encrypted, and restores with the private key"
logged bash "$ALNOOR_HOME/current/deploy/server/backup.sh" daily
backup="$(ls -1t "$ALNOOR_HOME"/backups/daily/*.dump.cms | head -1)"
grep -qa "CI Teacher" "$backup" && fail "backup is not encrypted"
openssl cms -decrypt -binary -inform DER -inkey "$WORK/backup-key.pem" -in "$backup" -out "$WORK/restore.dump"
cp "$WORK/restore.dump" "$WORK/keep.dump" # for the "replace" test below
bash "$ALNOOR_HOME/current/deploy/server/restore.sh" test "$WORK/restore.dump" | tee "$WORK/restore.out"
grep -Eq 'users +\| +1$' "$WORK/restore.out" || fail "restored database does not have the teacher"
[ ! -e "$WORK/restore.dump" ] || fail "decrypted copy was not deleted"
compose exec -T postgres psql -U alnoor -d postgres -tAc "select 1 from pg_database where datname = 'restore_test'" | grep -q 1 \
  && fail "temporary database left behind"

step "Second deploy ($TAG2): takes a pre-deploy backup and keeps the data"
release "$TAG2"
logged bash "$ALNOOR_HOME/releases/$TAG2/deploy/server/deploy.sh" "$TAG2"
[ "$(ls "$ALNOOR_HOME"/backups/predeploy/*.dump.cms | wc -l)" = 1 ] || fail "no pre-deploy backup"
[ "$(readlink "$ALNOOR_HOME/current")" = "$ALNOOR_HOME/releases/$TAG2" ] || fail "current link not switched"
code=$(api -o /dev/null -w '%{http_code}' -H 'Content-Type: application/json' \
  -d "{\"phoneNumber\":\"+919800000001\",\"password\":\"$PASSWORD\"}" https://localhost/api/auth/login)
[ "$code" = 200 ] || fail "login after second deploy returned $code"

step "Manual rollback to $TAG1"
logged bash "$ALNOOR_HOME/current/deploy/server/rollback.sh"
[ "$(cat "$ALNOOR_HOME/state/current-tag")" = "$TAG1" ] || fail "rollback did not switch the tag"
docker inspect alnoor-api-1 --format '{{.Config.Image}}' | grep -qx "alnoor-api:$TAG1" || fail "rollback image"

step "A broken release ($TAG_BAD) is rolled back automatically"
release "$TAG_BAD"
# Break it the way a bad release would fail: the API refuses to start (invalid signing key).
sed -i 's|Jwt__SigningKey: .*|Jwt__SigningKey: too-short|' "$ALNOOR_HOME/releases/$TAG_BAD/deploy/compose.yml"
if bash "$ALNOOR_HOME/releases/$TAG_BAD/deploy/server/deploy.sh" "$TAG_BAD"; then fail "broken deploy reported success"; fi
[ "$(cat "$ALNOOR_HOME/state/current-tag")" = "$TAG1" ] || fail "state changed by failed deploy"
docker inspect alnoor-api-1 --format '{{.Config.Image}}' | grep -qx "alnoor-api:$TAG1" || fail "not rolled back"
[ "$(api https://localhost/health)" = "Healthy" ] || fail "unhealthy after automatic rollback"

step "Disaster restore replaces the live database"
compose exec -T postgres psql -U alnoor -d alnoor -c "update \"Users\" set \"FullName\" = 'Changed after backup'"
logged bash "$ALNOOR_HOME/current/deploy/server/restore.sh" replace "$WORK/keep.dump"
name=$(compose exec -T postgres psql -U alnoor -d alnoor -tAc "select \"FullName\" from \"Users\" limit 1")
[ "$name" = "CI Teacher" ] || fail "live database not restored (name: $name)"
[ "$(api https://localhost/health)" = "Healthy" ] || fail "unhealthy after restore"

step "Home server mode (Tailscale Funnel): plain HTTP on 127.0.0.1:8080 only, real client address passed on"
sed -i '/^\(TLS_KIND\|SITE_ADDRESS\|TRUSTED_PROXIES\|HTTP_PUBLISH\|HTTPS_PUBLISH\)=/d' "$ALNOOR_HOME/.env"
cat >> "$ALNOOR_HOME/.env" <<EOF
TLS_KIND=tunnel
SITE_ADDRESS=http://
TRUSTED_PROXIES=172.30.0.1/32
HTTP_PUBLISH=127.0.0.1:8080
HTTPS_PUBLISH=127.0.0.1:8443
EOF
logged bash "$ALNOOR_HOME/current/deploy/server/deploy.sh" --restart
[ "$(curl -s -H 'Host: alnoor.test.ts.net' http://127.0.0.1:8080/health)" = "Healthy" ] || fail "health over the tunnel port"
docker port alnoor-caddy-1 | grep -v '127.0.0.1' && fail "Caddy is published on more than 127.0.0.1"
# As Tailscale does: the tunnel connects from this machine and sends the visitor's address in X-Forwarded-For.
curl -s -o /dev/null -H 'Host: alnoor.test.ts.net' -H 'X-Forwarded-For: 203.0.113.9' -H 'Content-Type: application/json' \
  -d '{"phoneNumber":"+919800000001","password":"wrong-password-456"}' http://127.0.0.1:8080/api/auth/login
ip=$(compose exec -T postgres psql -U alnoor -d alnoor -tAc "select \"IpAddress\" from \"AuditLogs\" order by \"CreatedAt\" desc limit 1")
[ "$ip" = "203.0.113.9" ] || fail "API saw client address '$ip' instead of the forwarded one"

step "Container hardening"
[ "$(docker inspect alnoor-api-1 --format '{{.Config.User}}')" != "" ] || fail "API runs as root"
[ "$(docker inspect alnoor-api-1 --format '{{.HostConfig.ReadonlyRootfs}}')" = true ] || fail "API filesystem is writable"

echo; echo "ALL DEPLOY TESTS PASSED"
