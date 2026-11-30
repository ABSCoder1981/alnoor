# ALNoor production deployment (Phase 7)

How the pilot is hosted, set up, updated, backed up and restored. Design: PRD section 22. Everything here stays on
free plans: Oracle Cloud Always Free, LiveKit Cloud Build, Cloudflare Pages Free.

## 1. What runs where

| Part | Where | Notes |
|---|---|---|
| API + PostgreSQL + Caddy (HTTPS) | Oracle Cloud Always Free server `alnoor-server` (Hyderabad, arm64, 1 OCPU / 6 GB, Ubuntu 24.04) | Docker Compose, [deploy/compose.yml](../deploy/compose.yml). Only ports 22, 80, 443 open. The database has no port and no internet access. |
| Video/audio | LiveKit Cloud project `wss://aln-u8u6x2ms.livekit.cloud` (Build plan, hard cap, no charges) | The API creates rooms; LiveKit sends webhooks to the API. |
| Teacher web app | Cloudflare Pages (static files from `web/dist`) | Security headers from `dist/_headers`. |
| Student app | Signed APK, shared by private link | Talks only to the HTTPS API. |
| Backups | **Off** (owner decision 2026-11-30) | Can be turned on later without code changes (section 8). |

**API address without a domain:** the server's public IP address, with a free Let's Encrypt certificate for that
IP (short-lived, renewed automatically by Caddy). Free `*.sslip.io` style names were rejected: sslip.io is not on
the Public Suffix List, so all of its users share one Let's Encrypt limit and certificates can fail. A domain can
be added later (section 9) without changing anything else.

## 2. App signing key (automatic)

Android installs only signed apps. The first `scripts\build-release-apk.ps1` run creates the key in
`%USERPROFILE%\ALNoor-release-key\` with a random password stored next to it, encrypted with Windows DPAPI (only
this Windows user on this PC can read it). Nothing has to be typed or remembered. Never put the folder in Git,
chat or email.

Owner decision (2026-11-30): no USB copy. If the PC or the folder is lost, a new key is made and every student
uninstalls the old app once, installs the new APK and logs in again. Students never deal with keys.

## 3. Accounts (owner creates them; all free)

1. **Cloudflare** (Pages): ✅ done 2026-11-30. Project `alnoor`, address **`https://alnoor-ajq.pages.dev`** (this is
   the `WEB_ORIGIN`). It was created Git-connected; automatic production deployments are turned **off**, so only
   builds deployed by the command in section 7 go live.
2. **Uptime monitor** (e.g. UptimeRobot free): HTTP(S) monitor on `https://<API_HOST>/health` every 5 minutes, alert
   by email. This is also the "monitor application health after deployment" check.
3. Only if backups are turned on (section 8): a **backup heartbeat** (e.g. healthchecks.io free) whose ping URL goes
   in `/opt/alnoor/backup-ping-url` on the server.

## 4. LiveKit Cloud settings

In the LiveKit Cloud dashboard, project `aln`:

1. **Settings > API keys**: create a key for production. Keep the window open for step 5.4; do not paste it anywhere else.
2. **Settings > Webhooks**: add `https://<API_HOST>/api/webhooks/livekit`, signed with that API key.
3. **Room auto-create must be off** (PRD 14.2): rooms are created only by the API. Verify in the project settings;
   if the dashboard has no switch, it is set through the LiveKit CLI/API during go-live.
4. Delete the unused AI agent in the project, if it is still there.

## 5. First setup of the server

Needs: the server's public IP (written to `%USERPROFILE%\.oci\alnoor-ids.env` when it was created), the SSH key
`%USERPROFILE%\.ssh\alnoor_oracle`, and sections 3–4 done. All code must be committed, pushed, and green in CI.

```powershell
powershell -ExecutionPolicy Bypass -File scripts\deploy.ps1 -Setup -WebOrigin https://<project>.pages.dev
```

This:
1. uploads the current commit;
2. runs [deploy/server/setup.sh](../deploy/server/setup.sh) with sudo: updates, Docker, firewall (80/443), SSH
   keys-only, 2 GB swap, automatic security updates, nightly backup job (does nothing while backups are off);
3. copies the public backup certificate to the server, only if one exists (backups are off by default);
4. runs [deploy/server/configure.sh](../deploy/server/configure.sh), which asks for the LiveKit API key and
   **secret (hidden prompt)** and generates the database password and token signing key into `/opt/alnoor/.env`
   (chmod 600). Nobody sees these values;
5. deploys (section 6).

Then create the teacher account on the server (password typed at a hidden prompt):

```bash
ssh -i ~/.ssh/alnoor_oracle ubuntu@<server-ip>
source /opt/alnoor/current/deploy/server/common.sh
compose run --rm --no-deps -it api seed-teacher --name "Teacher Name" --phone +91XXXXXXXXXX
```

Students are added again by the teacher in the web app (development data is not copied to production).

## 6. Deploying an update

```powershell
powershell -ExecutionPolicy Bypass -File scripts\deploy.ps1
```

Refuses to deploy uncommitted code, code not on `origin/main`, or a commit whose CI is not green. On the server,
[deploy.sh](../deploy/server/deploy.sh) then: builds the image (tagged with the commit), backs up the database,
applies migrations (EF Core bundle), starts the new API, checks `/health`, and **starts the previous version again
automatically** if the new one is not healthy. The last 3 versions are kept.

Manual rollback (the database is not rolled back; migrations stay compatible with the previous version):

```bash
bash /opt/alnoor/current/deploy/server/rollback.sh            # previous version
bash /opt/alnoor/current/deploy/server/rollback.sh <commit>   # one of the last 3
```

After changing `/opt/alnoor/.env` (e.g. `configure.sh --change-livekit`): `bash /opt/alnoor/current/deploy/server/deploy.sh --restart`.

## 7. Web app and Android app

**Web** (after the API is up):

```powershell
cd web
$env:VITE_API_BASE_URL = 'https://<API_HOST>'; npm run build:release; Remove-Item Env:VITE_API_BASE_URL
```

Then upload it with Cloudflare's `wrangler` tool (pinned 4.169.1, installed in `.tools/wrangler`, not in Git;
logged in once with only the Pages permission):

```powershell
.tools\wrangler\node_modules\.bin\wrangler pages deploy web\dist --project-name alnoor --branch main
```

`dist/_headers` sets the security policy: the page may only talk to the API and `*.livekit.cloud`. Try it locally
first with `npm run preview`. To reinstall the tool: `npm install --prefix .tools\wrangler --save-exact wrangler@4.169.1`,
then `wrangler login --scopes account:read user:read pages:write`.

**Android**:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-release-apk.ps1 -ApiBaseUrl https://<API_HOST> -VersionName 1.0.0
```

The signed APK is copied to the Desktop. Share it by private link. Each build gets a higher version code (date and
hour), so it installs over the previous one.

## 8. Backups and restore (PRD 22.3, AC-11)

**Status: OFF.** Owner decision 2026-11-30: no backups for the pilot, to keep it simple. Accepted risk: if the server
is lost (hardware fault, or Oracle reclaims an idle Always Free server), all data is lost — teacher and student
accounts, classes and attendance — and the teacher adds the students again on a new server. The scripts stay in
place and are tested in CI, so backups can be turned on at any time:

1. `powershell -ExecutionPolicy Bypass -File scripts\new-backup-key.ps1` (asks for a passphrase; keep the folder and
   passphrase safe — without them backups cannot be restored).
2. Copy `%USERPROFILE%\ALNoor-backup-key\backup-cert.pem` to the server as `/opt/alnoor/backup-cert.pem`.

From then on, everything below applies.

- **Nightly** at 03:00 India time: `pg_dump`, encrypted to your public certificate, 7 daily + 4 weekly kept in
  `/opt/alnoor/backups`. Plus one before every deploy (last 3 kept). Log: `/opt/alnoor/logs/backup.log`.
- **Off-site copy** (recommended): create an Oracle Object Storage bucket (Always Free: 20 GB) with a lifecycle rule
  "delete after 35 days", and a *pre-authenticated request* that only allows writing objects. Put its URL in
  `/opt/alnoor/backup-upload-url` (chmod 600). The server can then add backups but not read or delete them.
- **Restore test — monthly**: `powershell -ExecutionPolicy Bypass -File scripts\restore-backup.ps1 -Mode Test`.
  It downloads the newest backup, decrypts it on your PC (asks for the backup key passphrase), loads it into a
  temporary database on the server, prints row counts and removes it. The live data is not touched.
- **Disaster restore** (replaces the live database; everything after the backup is lost; a safety backup is taken
  first): `scripts\restore-backup.ps1 -Mode Replace -Backup daily/<file> -Confirm REPLACE`.
- **Server lost**: create a new Always Free server, then sections 5 and 8 (disaster restore). Target: 1 hour.

## 9. Later: own domain

Buy a domain, point `api.<domain>` (A record) to the server IP, then on the server
`bash /opt/alnoor/current/deploy/server/configure.sh --api-host api.<domain> --web-origin https://<web address>`
and `deploy.sh --restart`. Then update the LiveKit webhook URL and rebuild the web app and APK with the new address.

## 10. Free-tier limits and risks

| Risk | What to do |
|---|---|
| **Oracle reclaims idle Always Free servers** (CPU, network and memory all under 20% for 7 days). Light use by one class may look idle. | Watch for Oracle's warning email; the uptime monitor shows when the server is gone. With backups off, data is lost: create a new server (section 5) and the teacher adds the students again. Upgrading the account to Pay As You Go removes this rule but needs the owner's decision (it is not done). |
| LiveKit Build plan: 5,000 participant-minutes / month, hard cap | The app warns at 60/80/95% (dashboard card + audit log). At 80% the owner decides (PRD Q3). |
| Let's Encrypt IP certificates last about 6 days | Caddy renews them automatically; the uptime monitor alerts if HTTPS fails. |
| One server, no standby, **no backups** (owner decision 2026-11-30) | Documented rebuild (section 5); data is not recoverable. Backups can be turned on any time (section 8). |
| No separate testing environment yet (PRD 22.1) | CI runs the whole production stack on every push (deploy, backup, restore, rollback). A `test-api` stack on the same server can be added if needed. |

## 11. Secrets checklist

- `/opt/alnoor/.env` on the server only (chmod 600). Never copied off the server, never in Git.
- LiveKit secret: typed at the hidden prompt of `configure.sh`. If it leaks: create a new key in LiveKit, run
  `configure.sh --change-livekit` and `deploy.sh --restart`, then delete the old key.
- App signing key (and the backup key, if backups are turned on): only on the owner's PC; no USB copy (owner decision).
- The OCI API key on the PC (`%USERPROFILE%\.oci`) is only needed to manage the server; it can be deleted in the
  Oracle console when setup is finished.
