# ALNoor production deployment (Phase 7)

How the pilot is hosted, set up, updated, backed up and restored. Design: PRD section 22. Everything here stays on
free plans: Oracle Cloud Always Free, LiveKit Cloud Build, Cloudflare Pages Free.

## 1. What runs where

| Part | Where | Notes |
|---|---|---|
| API + PostgreSQL + Caddy (HTTPS) | Oracle Cloud Always Free server `alnoor-server` (Hyderabad, VM.Standard.E2.1.Micro: x86_64, 1 GB RAM + 2 GB swap, Ubuntu 24.04; created 2026-12-05 because the planned arm64 A1 server never had capacity) | Docker Compose, [deploy/compose.yml](../deploy/compose.yml). Only ports 22, 80, 443 open. The database has no port and no internet access. 1 GB is enough for one class; building an update on the server is slow (swap). |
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

The signed APK is copied to the Desktop. Each build gets a higher version code (date and hour), so it installs over
the previous one.

**Giving everyone the new Android version ("Please update", PRD FR-APP-01).** After building, publish the APK to the
server:

```powershell
powershell -ExecutionPolicy Bypass -File scriptspublish-apk.ps1 -Notes "What changed, in a few plain words."
```

It checks the APK (signed, the ALNoor app, a release build, newer than the published one), uploads it with a small
`latest.json` into `/opt/alnoor/app-release/`, downloads it back over HTTPS and compares it byte for byte. Installed
apps (from the version that has this feature on) ask on start and when opened again: "New version available", with
**Update now** and **Later**, then download, check and Android's own "Update this app?" screen. Add `-Required` for a
change old apps cannot work with: the pop-up then has no Later button. A class in progress is never interrupted; the
pop-up waits until it ends.

- The server shows the update at `GET /api/app/latest` and `GET /api/app/download` (anonymous, rate limited). Only the 2
  newest APKs are kept. The folder is mounted read-only into the API container.
- **First time on each phone:** apps older than the version with this feature cannot update themselves. Install it once by
  hand (the Desktop APK, or open `https://<API_HOST>/api/app/download` on the phone). Afterwards updates arrive by
  themselves.
- **Allow once per phone:** Android asks the user to switch on "Allow from this source" for ALNoor (the app opens that
  screen and explains it). Google Play Protect may add its own warning for apps that are not from the Play Store.
- Android installs an update only if it is signed with the **same key** as the installed app (`~/ALNoor-release-key`), so
  keep that key safe. Without it nobody can update the app, only reinstall it.
- Debug builds never ask (they use another key).
- **Take back a bad release:** publish the previous APK again with a higher version code (rebuild it; version codes
  only go up), or delete `/opt/alnoor/app-release/latest.json` on the server to stop offering anything.

### Class calls: Firebase (optional, free; PRD FR-NTF-02)

Starting a class makes the students' phones ring. This needs a Firebase project (free Spark plan, no card). Until both
files below are in place the feature is simply off.

1. <https://console.firebase.google.com> > **Create a project**, e.g. "ALNoor" (Google Analytics: off).
2. **Add app > Android**, package name `com.alnoor.app`. Download `google-services.json` to `android/app/` and commit it:
   it holds public identifiers that are inside every APK anyway, not secrets.
3. **Project settings > Service accounts > Generate new private key.** This file **is a secret**: never commit or send it.
4. Deploy the server first (section 6), then give it the key and delete the copies:

```powershell
scp -i $HOME\.ssh\alnoor_oracle <key file>.json ubuntu@<server>:push-key.json
ssh -i $HOME\.ssh\alnoor_oracle ubuntu@<server> "bash /opt/alnoor/current/deploy/server/configure.sh --push-key ~/push-key.json; shred -u ~/push-key.json; bash /opt/alnoor/current/deploy/server/deploy.sh --restart"
```

5. Build and publish a new Android version (above). Phones ring only after installing it and opening it once.

To turn calls off: empty `FCM_SERVICE_ACCOUNT_B64` in `/opt/alnoor/.env` and run `deploy.sh --restart`. If the key leaks:
delete it in Google Cloud > IAM > Service accounts > Keys, then repeat steps 3 and 4.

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

## 12. Home server: Ubuntu in VirtualBox + Tailscale Funnel (no Oracle, no domain)

**Fallback only.** Prepared 2026-12-04 while Oracle had no free capacity; on 2026-12-05 a free Oracle server was
created after all (section 1), so this is not in use. Keep it for when the Oracle server is lost. The API and
database would run in an Ubuntu virtual machine on the owner's spare desktop (Intel Pentium G3220, 8 GB, Windows 10, VirtualBox). **Tailscale Funnel**
gives it a free public HTTPS address such as `https://alnoor.tail1234.ts.net`: the VM connects *out* to Tailscale,
so no router ports are opened and the home network stays closed. Audio/video still go through LiveKit Cloud and
the web app stays on Cloudflare Pages; only the API moves.

```
Phones / browser --HTTPS--> Tailscale Funnel --> (VM) 127.0.0.1:8080 Caddy --> API --> PostgreSQL
```

Everything below is typed on the desktop. "Windows" = the desktop itself, "Ubuntu" = the Terminal inside the VM
(open it with **Ctrl+Alt+T**). Commands are copied exactly; `<...>` is replaced with your own value.

### A. Windows: keep the PC and the VM running

1. **Settings > System > Power & sleep**: Sleep = **Never** (screen off is fine).
2. **Windows Update > Advanced options**: set active hours to cover class times, so it never restarts during a class.
3. VirtualBox, VM `linux` turned **off** > **Settings**: System > Memory **4096 MB**, Processors **2** (already so).
   Network: **NAT** is correct (the VM only connects out). Disk: 25 GB is enough.
4. Start the VM automatically when you sign in to Windows. Open **PowerShell** (normal, not admin) and run:

   ```powershell
   $vbox = "C:\Program Files\Oracle\VirtualBox\VBoxManage.exe"
   $action = New-ScheduledTaskAction -Execute $vbox -Argument 'startvm "linux" --type headless'
   $trigger = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
   Register-ScheduledTask -TaskName "ALNoor VM autostart" -Action $action -Trigger $trigger
   ```

   "headless" runs the VM without a window. To see its screen, open VirtualBox and click **Show**.
   For the VM to start after a power cut without anyone signing in, turn on automatic sign-in for this Windows
   account (`netplwiz`) and set the BIOS to **Restore on AC power loss: Power On**. A small UPS is recommended.
5. Tailscale on **Windows** is not needed for ALNoor (the VM has its own). It can stay installed.

### B. Ubuntu: stop the VM from sleeping

**Settings > Power**: Power Mode **Balanced**, **Automatic Suspend: Off**, Screen Blank: any.

### C. Ubuntu: Tailscale and the public address

```bash
sudo apt update && sudo apt install -y curl git
curl -fsSL https://tailscale.com/install.sh | sh
sudo tailscale up --hostname=alnoor
```

The last command prints a link: open it, sign in with the **same account** as on Windows, and approve the device.
Then:

```bash
sudo tailscale funnel --bg 8080
tailscale funnel status
```

If it prints a link to enable HTTPS or Funnel, open it, click **Enable**, and run the first command again.
`tailscale funnel status` shows the public address, e.g. `https://alnoor.tail1234.ts.net` — write it down; it is
`<API_HOST>` below (without `https://`). In the Tailscale admin console (login.tailscale.com > Machines > alnoor),
choose **Disable key expiry**, otherwise the server drops off after 180 days.

### D. Ubuntu: install ALNoor

```bash
git clone https://github.com/ABSCoder1981/alnoor.git ~/alnoor-src
sudo bash ~/alnoor-src/deploy/server/setup.sh --home
```

This installs Docker, switches on the firewall (nothing comes in from the network), automatic security updates and
swap. Then **log out of Ubuntu and back in** (top-right menu > Power Off/Log Out > Log Out), open the Terminal again:

```bash
bash ~/alnoor-src/deploy/server/configure.sh --api-host <API_HOST> --web-origin https://alnoor-ajq.pages.dev
```

It asks for the **LiveKit API key and secret** (section 4, step 1; the secret is typed at a hidden prompt — use
right-click > Paste in the Terminal; nothing appears, that is normal). Then deploy:

```bash
bash ~/alnoor-src/deploy/server/update.sh
```

The first build takes 10–20 minutes on this PC. It ends with `Deployed <version>`. Check from any phone on mobile
data (not home Wi-Fi): `https://<API_HOST>/health` shows **Healthy**.

### E. Finish

1. **Teacher account** (Ubuntu; the password is typed at a hidden prompt):

   ```bash
   source /opt/alnoor/current/deploy/server/common.sh
   compose run --rm --no-deps -it api seed-teacher --name "Teacher Name" --phone +91XXXXXXXXXX
   ```

2. **LiveKit webhook** (section 4, step 2): `https://<API_HOST>/api/webhooks/livekit`.
3. **Web app and Android app** (section 7, on the development PC) with `https://<API_HOST>`.
4. **Uptime monitor** (section 3, step 2) on `https://<API_HOST>/health`.

### F. Updating later

On Ubuntu: `bash /opt/alnoor/current/deploy/server/update.sh` — it only deploys code whose CI passed, takes a
backup first if backups are on, and rolls back by itself if the new version is unhealthy.

### G. Home-server risks

| Risk | What to do |
|---|---|
| Power cut, internet outage, Windows restart | Classes cannot start until it is back. UPS; BIOS power-on; auto sign-in; Windows active hours. The VM and ALNoor start by themselves. |
| Disk failure | With backups off, all data is lost. Backups (section 8) can go to the Cloudflare R2 bucket the owner created. |
| Windows 10 no longer gets security updates | Nothing on Windows is reachable from the internet (Funnel ends inside the VM, which gets Ubuntu updates). Do not browse or install software on this PC. |
| Tailscale Funnel limits or outage | Free plan, best effort. The API traffic is small (audio/video go to LiveKit). |
