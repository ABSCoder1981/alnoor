#!/usr/bin/env bash
# One-time server preparation. Safe to run again.
#   sudo bash setup.sh           Ubuntu 24.04 on Oracle Cloud: opens ports 80/443 in the server firewall
#   sudo bash setup.sh --home    Home server behind Tailscale Funnel (docs/deployment.md section 12): opens no ports
# Installs Docker, hardens SSH (if installed), adds swap, log rotation, automatic security updates and the nightly
# backup job. It does not touch the database or any secrets.
set -euo pipefail
[ "$(id -u)" = "0" ] || { echo "Run with sudo."; exit 1; }
DEPLOY_USER="${SUDO_USER:-ubuntu}"
HOME_SERVER=0
[ "${1:-}" = "--home" ] && HOME_SERVER=1
export DEBIAN_FRONTEND=noninteractive

echo "== Packages"
apt-get update -q
apt-get upgrade -y -q
apt-get install -y -q ca-certificates curl openssl unattended-upgrades

if [ "$HOME_SERVER" = 1 ]; then
  echo "== Firewall: nothing comes in from the network (Tailscale Funnel reaches the API from inside this PC)"
  apt-get install -y -q ufw
  ufw default deny incoming
  ufw default allow outgoing
  # SSH only through Tailscale (the tailnet), never from the home network or the internet.
  ufw allow in on tailscale0 to any port 22 proto tcp
  ufw --force enable
else
apt-get install -y -q iptables-persistent
echo "== Firewall: allow HTTP and HTTPS"
# Oracle's Ubuntu image rejects everything except SSH in iptables, in addition to the cloud security list.
# The rules are added to the saved file (not saved from the live tables, which would also capture Docker's rules).
RULES=/etc/iptables/rules.v4
for port in 80 443; do
  rule="-A INPUT -p tcp -m state --state NEW -m tcp --dport $port -j ACCEPT"
  if ! grep -qF -- "$rule" "$RULES"; then
    # Insert just after the existing SSH rule, so it comes before the final REJECT.
    sed -i "/--dport 22 -j ACCEPT/a $rule" "$RULES"
  fi
  if ! iptables -C INPUT -p tcp -m state --state NEW -m tcp --dport "$port" -j ACCEPT 2>/dev/null; then
    # Live rules: put it before the first REJECT (or at the end if there is none).
    reject=$(iptables -L INPUT --line-numbers -n | awk '$2 == "REJECT" { print $1; exit }')
    iptables -I INPUT "${reject:-$(( $(iptables -L INPUT -n | tail -n +3 | wc -l) + 1 ))}" \
      -p tcp -m state --state NEW -m tcp --dport "$port" -j ACCEPT
  fi
done
fi

echo "== Docker"
apt-get install -y -q docker.io docker-compose-v2
mkdir -p /etc/docker
cat > /etc/docker/daemon.json <<'JSON'
{
  "log-driver": "json-file",
  "log-opts": { "max-size": "10m", "max-file": "3" },
  "live-restore": true
}
JSON
systemctl enable docker
systemctl restart docker
usermod -aG docker "$DEPLOY_USER"

if [ -d /etc/ssh/sshd_config.d ] && command -v sshd > /dev/null; then
  echo "== SSH: keys only, no root login"
  cat > /etc/ssh/sshd_config.d/60-alnoor.conf <<'CONF'
PasswordAuthentication no
KbdInteractiveAuthentication no
PermitRootLogin no
CONF
  sshd -t && systemctl reload ssh
else
  echo "== SSH server not installed: nothing to harden"
fi

echo "== Swap (2 GB): building the API image needs more memory than running it"
if ! swapon --show | grep -q /swapfile; then
  fallocate -l 2G /swapfile
  chmod 600 /swapfile
  mkswap /swapfile
  swapon /swapfile
  grep -q '^/swapfile' /etc/fstab || echo '/swapfile none swap sw 0 0' >> /etc/fstab
fi

echo "== Automatic security updates"
systemctl enable --now unattended-upgrades

echo "== Folders"
install -d -o "$DEPLOY_USER" -g "$DEPLOY_USER" -m 755 /opt/alnoor /opt/alnoor/releases /opt/alnoor/logs
install -d -o "$DEPLOY_USER" -g "$DEPLOY_USER" -m 700 /opt/alnoor/state /opt/alnoor/backups \
  /opt/alnoor/backups/daily /opt/alnoor/backups/weekly /opt/alnoor/backups/predeploy

echo "== Nightly backup at 03:00 India time (21:30 UTC)"
cat > /etc/cron.d/alnoor-backup <<CRON
30 21 * * * $DEPLOY_USER /opt/alnoor/current/deploy/server/backup.sh daily >> /opt/alnoor/logs/backup.log 2>&1
CRON
chmod 644 /etc/cron.d/alnoor-backup
cat > /etc/logrotate.d/alnoor <<'ROT'
/opt/alnoor/logs/*.log {
  monthly
  rotate 6
  compress
  missingok
  notifempty
}
ROT

echo "Done. Log out and back in once so '$DEPLOY_USER' can use Docker, then run configure.sh."
