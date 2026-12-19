#!/usr/bin/env bash
# Creates or updates /opt/alnoor/.env (the production secrets). Run on the server, in an interactive SSH session:
#   bash configure.sh --api-host 203.0.113.10 --web-origin https://alnoor.pages.dev     # no domain: the IP address
#   bash configure.sh --api-host api.example.com --web-origin https://app.example.com
#   bash configure.sh --api-host alnoor.tail1234.ts.net --web-origin https://alnoor.pages.dev   # home, Tailscale Funnel
#   bash configure.sh --change-livekit          # new LiveKit key/secret (e.g. after rotating them)
#   bash configure.sh --push-key /tmp/key.json  # Firebase service account key, so a class start calls the students
# The database password and token signing key are generated here and never shown. The LiveKit secret is typed
# at a hidden prompt. Existing values are kept: the database password in particular must never change after
# the database was created with it.
set -euo pipefail
# shellcheck source=common.sh
source "$(dirname "$0")/common.sh"

api_host="" web_origin="" change_livekit=0 push_key=""
while [ $# -gt 0 ]; do
  case "$1" in
    --api-host) api_host="$2"; shift 2 ;;
    --web-origin) web_origin="$2"; shift 2 ;;
    --change-livekit) change_livekit=1; shift ;;
    --push-key) push_key="$2"; shift 2 ;;
    *) die "Unknown option $1" ;;
  esac
done

# Current values (if any). Values are plain KEY=value lines written by this script; never 'source' the file.
get() { [ -f "$ENV_FILE" ] && sed -n "s/^$1=//p" "$ENV_FILE" | head -1 || true; }
API_HOST="${api_host:-$(get API_HOST)}"
WEB_ORIGIN="${web_origin:-$(get WEB_ORIGIN)}"
LIVEKIT_URL="$(get LIVEKIT_URL)"; LIVEKIT_URL="${LIVEKIT_URL:-wss://aln-u8u6x2ms.livekit.cloud}"
LIVEKIT_API_KEY="$(get LIVEKIT_API_KEY)"
LIVEKIT_API_SECRET="$(get LIVEKIT_API_SECRET)"
POSTGRES_PASSWORD="$(get POSTGRES_PASSWORD)"
JWT_SIGNING_KEY="$(get JWT_SIGNING_KEY)"
FCM_SERVICE_ACCOUNT_B64="$(get FCM_SERVICE_ACCOUNT_B64)"
if [ -n "$push_key" ]; then
  # Checked here, because the API refuses to start with a broken key.
  grep -q '"type": *"service_account"' "$push_key" && grep -q 'BEGIN PRIVATE KEY' "$push_key" \
    || die "$push_key is not a Firebase service account key file; nothing was changed."
  FCM_SERVICE_ACCOUNT_B64="$(base64 -w0 "$push_key")"
fi

[ -n "$API_HOST" ] || read -r -p "API host (a domain, the server IP address, or the home server's *.ts.net name): " API_HOST
[ -n "$WEB_ORIGIN" ] || read -r -p "Web app address (e.g. https://alnoor.pages.dev): " WEB_ORIGIN
# An IP address gets a short-lived Let's Encrypt certificate (see deploy/Caddyfile). A *.ts.net name is a home
# server behind Tailscale Funnel: Tailscale provides HTTPS, and Caddy is published on 127.0.0.1:8080 only.
SITE_ADDRESS="$API_HOST" TRUSTED_PROXIES=127.0.0.1/32 HTTP_PUBLISH=80 HTTPS_PUBLISH=443
if [[ "$API_HOST" =~ ^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  TLS_KIND=ip
elif [[ "$API_HOST" == *.ts.net ]]; then
  TLS_KIND=tunnel SITE_ADDRESS="http://" HTTP_PUBLISH=127.0.0.1:8080 HTTPS_PUBLISH=127.0.0.1:8443
  # Docker's published port reaches Caddy from the gateway of the "web" network (172.30.0.0/24 in compose.yml).
  TRUSTED_PROXIES=172.30.0.1/32
else
  TLS_KIND=domain
fi
case "$WEB_ORIGIN" in https://*) ;; *) die "The web app address must start with https://" ;; esac
case "$LIVEKIT_URL" in wss://*) ;; *) die "LIVEKIT_URL must start with wss://" ;; esac

if [ -z "$LIVEKIT_API_KEY" ] || [ -z "$LIVEKIT_API_SECRET" ] || [ "$change_livekit" = 1 ]; then
  echo "LiveKit Cloud > your project > Settings > API keys."
  read -r -p "LiveKit API key: " LIVEKIT_API_KEY
  read -r -s -p "LiveKit API secret (hidden): " LIVEKIT_API_SECRET; echo
  [ ${#LIVEKIT_API_SECRET} -ge 32 ] || die "That secret looks too short; nothing was changed."
fi

# Hex / base64 only, so the values are safe inside the connection string and the .env file.
[ -n "$POSTGRES_PASSWORD" ] || POSTGRES_PASSWORD="$(openssl rand -hex 24)"
[ -n "$JWT_SIGNING_KEY" ] || JWT_SIGNING_KEY="$(openssl rand -base64 48 | tr -d '\n')"

umask 077
tmp="$(mktemp "$ALNOOR_HOME/.env.XXXXXX")"
cat > "$tmp" <<EOF
# ALNoor production settings. Written by configure.sh on $(date -u +%F). Keep private: chmod 600.
API_HOST=$API_HOST
TLS_KIND=$TLS_KIND
SITE_ADDRESS=$SITE_ADDRESS
TRUSTED_PROXIES=$TRUSTED_PROXIES
HTTP_PUBLISH=$HTTP_PUBLISH
HTTPS_PUBLISH=$HTTPS_PUBLISH
WEB_ORIGIN=$WEB_ORIGIN
LIVEKIT_URL=$LIVEKIT_URL
LIVEKIT_API_KEY=$LIVEKIT_API_KEY
LIVEKIT_API_SECRET=$LIVEKIT_API_SECRET
FCM_SERVICE_ACCOUNT_B64=$FCM_SERVICE_ACCOUNT_B64
POSTGRES_PASSWORD=$POSTGRES_PASSWORD
JWT_SIGNING_KEY=$JWT_SIGNING_KEY
EOF
chmod 600 "$tmp"
mv "$tmp" "$ENV_FILE"
log "Saved $ENV_FILE (API_HOST=$API_HOST, WEB_ORIGIN=$WEB_ORIGIN). Secrets are not shown."
[ -z "$(current_tag)" ] || log "Run 'bash $ALNOOR_HOME/current/deploy/server/deploy.sh --restart' to apply the change."
