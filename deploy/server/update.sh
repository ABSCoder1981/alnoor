#!/usr/bin/env bash
# Deploys the latest tested code straight from GitHub. Used on the home server (docs/deployment.md section 12),
# where nobody uploads releases from the PC with scripts/deploy.ps1. Run it on the server as the normal user:
#   bash update.sh              newest commit on main, only if CI passed for it ("never deploy untested code")
#   bash update.sh <commit>     a specific commit (also must have passed CI)
# The first time, run it from the downloaded source (see section 12); afterwards:
#   bash /opt/alnoor/current/deploy/server/update.sh
set -euo pipefail
# shellcheck source=common.sh
source "$(dirname "$0")/common.sh"
require_env_file

REPO="ABSCoder1981/alnoor"
API="https://api.github.com/repos/$REPO"
json() { python3 -c "import json,sys; d=json.load(sys.stdin); print($1)"; }

commit="${1:-$(curl -fsS "$API/commits/main" | json 'd["sha"]')}"
[[ "$commit" =~ ^[0-9a-f]{7,40}$ ]] || die "Not a commit id: $commit"
commit="$(curl -fsS "$API/commits/$commit" | json 'd["sha"]')"
tag="${commit:0:12}"

ci="$(curl -fsS "$API/actions/runs?head_sha=$commit&event=push" \
  | json '"/".join(next(([r["status"], str(r["conclusion"])] for r in d["workflow_runs"] if r["name"] == "CI"), ["none", "none"]))')"
case "$ci" in
  completed/success) log "CI passed for $tag." ;;
  none/none) die "No CI run for $tag yet. Wait for it on GitHub (Actions tab), then run this again." ;;
  completed/*) die "CI for $tag did not pass (${ci#*/}). Not deploying untested code." ;;
  *) die "CI for $tag is still running. Try again when it has finished." ;;
esac

dir="$ALNOOR_HOME/releases/$tag"
log "Downloading $tag from GitHub ..."
rm -rf "$dir"
mkdir -p "$dir"
curl -fsSL "https://codeload.github.com/$REPO/tar.gz/$commit" | tar -xz -C "$dir" --strip-components=1
bash "$dir/deploy/server/deploy.sh" "$tag"
