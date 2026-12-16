#!/usr/bin/env bash
# Run once on a fresh Ubuntu 24.04 droplet as root (after SSH works).
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

export DEBIAN_FRONTEND=noninteractive
apt-get update
apt-get install -y nginx ufw sqlite3 rsync curl wget jq

if ! dotnet --list-runtimes 2>/dev/null | grep -q 'Microsoft.AspNetCore.App 10.'; then
  wget -q https://packages.microsoft.com/config/ubuntu/24.04/packages-microsoft-prod.deb -O /tmp/packages-microsoft-prod.deb
  dpkg -i /tmp/packages-microsoft-prod.deb
  apt-get update
  apt-get install -y aspnetcore-runtime-10.0
fi

if ! id twb &>/dev/null; then
  adduser --system --group twb
fi

mkdir -p /etc/tradewithbeast /opt/tradewithbeast/api /var/www/tradewithbeast

if ! mountpoint -q /var/lib/tradewithbeast 2>/dev/null; then
  if [[ -n "${TWB_VOLUME_DEVICE:-}" ]]; then
    bash "${SCRIPT_DIR}/provision-persistent-volume.sh" --mount-only
  else
    echo "No TWB_VOLUME_DEVICE — using loop file for /var/lib/tradewithbeast (see provision-loop-data-volume.sh)"
    bash "${SCRIPT_DIR}/provision-loop-data-volume.sh"
  fi
fi

chown -R twb:twb /var/lib/tradewithbeast

if [[ ! -f /etc/tradewithbeast/environment ]]; then
  cp "${SCRIPT_DIR}/env.template" /etc/tradewithbeast/environment
  chmod 600 /etc/tradewithbeast/environment
  echo "EDIT REQUIRED: /etc/tradewithbeast/environment (admin password, JWT keys, PublicApiBaseUrl, CORS)"
fi

cp "${SCRIPT_DIR}/tradewithbeast-api.service" /etc/systemd/system/
systemctl daemon-reload
systemctl enable tradewithbeast-api.service

if [[ "${TWB_HTTP_IP_ONLY:-}" == "1" ]]; then
  cp "${SCRIPT_DIR}/nginx-tradewithbeast-http-ip.conf" /etc/nginx/sites-available/tradewithbeast
else
  cp "${SCRIPT_DIR}/nginx-tradewithbeast.conf" /etc/nginx/sites-available/tradewithbeast
  echo "Edit server_name + SSL paths in /etc/nginx/sites-available/tradewithbeast before certbot"
fi
rm -f /etc/nginx/sites-enabled/default
ln -sf /etc/nginx/sites-available/tradewithbeast /etc/nginx/sites-enabled/
nginx -t
systemctl reload nginx

ufw default deny incoming
ufw default allow outgoing
ufw allow OpenSSH
ufw allow 'Nginx Full'
ufw --force enable

echo "First-time setup done. Configure /etc/tradewithbeast/environment then run deploy-on-droplet.sh"