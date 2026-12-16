#!/usr/bin/env bash
# DigitalOcean Droplet → Access → Launch Droplet Console → log in as root → paste ALL of this script → Enter
# Target: Ubuntu 24.04, public IP deploy (HTTP), paper-only (LiveTrading off)
set -euo pipefail

export DEBIAN_FRONTEND=noninteractive
IP="$(curl -fsS -4 ifconfig.me || hostname -I | awk '{print $1}')"
REPO="${TWB_REPO_URL:-https://github.com/balafd3369-png/Automation-Trading-Application.git}"
BRANCH="${TWB_REPO_BRANCH:-feature/market-data-platform-aws}"
WORKDIR="/tmp/twb-build-$$"

echo "=== 1) SSH keys for your PC (so you can ssh from Windows after this) ==="
mkdir -p /root/.ssh && chmod 700 /root/.ssh
for PUB in \
  'ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAICr9Ua2vhk0UPCt9t1bvKEpOwgGTW58pZcxojZZbkzOs tradewithbeast@production' \
  'ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIFpqMxpj7i2RIiwXl5ud6R+CzJqnpFYPZWUa0m+LYZx5 twb-prod-deploy' \
  'ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIBdQIlu3NKXJws6wjHQGpKsgQAAeTrIJltv14I7Ajdw+ twb-prod-deploy-nopass'
do
  grep -qF "$PUB" /root/.ssh/authorized_keys 2>/dev/null || echo "$PUB" >> /root/.ssh/authorized_keys
done
chmod 600 /root/.ssh/authorized_keys
echo "SSH keys installed."

echo "=== 2) Swap (1GB droplets need this for npm/dotnet build) ==="
if ! swapon --show | grep -q '/swapfile'; then
  fallocate -l 2G /swapfile || dd if=/dev/zero of=/swapfile bs=1M count=2048
  chmod 600 /swapfile && mkswap /swapfile && swapon /swapfile
  grep -q '/swapfile' /etc/fstab || echo '/swapfile none swap sw 0 0' >> /etc/fstab
fi

echo "=== 3) Packages + .NET 10 ==="
apt-get update
apt-get install -y git nginx ufw sqlite3 rsync curl wget jq
if ! dotnet --list-runtimes 2>/dev/null | grep -q 'Microsoft.AspNetCore.App 10.'; then
  wget -q https://packages.microsoft.com/config/ubuntu/24.04/packages-microsoft-prod.deb -O /tmp/packages-microsoft-prod.deb
  dpkg -i /tmp/packages-microsoft-prod.deb
  apt-get update
  apt-get install -y aspnetcore-runtime-10.0 dotnet-sdk-10.0
fi
if ! command -v node >/dev/null; then
  curl -fsSL https://deb.nodesource.com/setup_20.x | bash -
  apt-get install -y nodejs
fi

id twb &>/dev/null || adduser --system --group twb
mkdir -p /etc/tradewithbeast /opt/tradewithbeast/api /var/www/tradewithbeast

echo "=== 4) Data mount ==="
if ! mountpoint -q /var/lib/tradewithbeast; then
  DATA_IMG=/var/lib/twb-data.img
  if [[ ! -f "$DATA_IMG" ]]; then
    fallocate -l 8G "$DATA_IMG" || dd if=/dev/zero of="$DATA_IMG" bs=1M count=8192
    mkfs.ext4 -F -L twb-data "$DATA_IMG"
  fi
  mkdir -p /var/lib/tradewithbeast
  grep -q twb-data.img /etc/fstab 2>/dev/null || echo "$DATA_IMG /var/lib/tradewithbeast ext4 loop,defaults 0 2" >> /etc/fstab
  mount /var/lib/tradewithbeast
  mkdir -p /var/lib/tradewithbeast/backups
fi
chown -R twb:twb /var/lib/tradewithbeast

echo "=== 5) Secrets ==="
ADMIN_PW="$(openssl rand -base64 18)"
JWT="$(openssl rand -hex 32)"
ENC="$(openssl rand -hex 32)"
cat > /etc/tradewithbeast/environment <<EOF
ASPNETCORE_ENVIRONMENT=Production
PORT=8080
ASPNETCORE_URLS=http://127.0.0.1:8080
SystemIdentity__AdminPassword=${ADMIN_PW}
SystemIdentity__RequireAuthentication=true
SystemIdentity__AllowAnonymousLocalUser=false
SystemIdentity__RegistrationMode=Open
SystemIdentity__AdminEmail=admin@local
LiveTrading__Enabled=false
Security__JwtSigningKey=${JWT}
Security__DataEncryptionKey=${ENC}
Security__SessionLifetimeHours=6
Security__CookieSecure=false
Database__SqlitePath=/var/lib/tradewithbeast/trade.sqlite
TradeHistory__DatabasePath=/var/lib/tradewithbeast/trade.sqlite
ProductionSafety__DatabaseBackupDirectory=/var/lib/tradewithbeast/backups
Infrastructure__PublicApiBaseUrl=http://${IP}
Cors__AllowedOrigins__0=http://${IP}
Chart__PlatformWorkerEnabled=false
Dhan__Enabled=false
EOF
chmod 600 /etc/tradewithbeast/environment
echo "SAVE THESE CREDENTIALS:"
echo "  URL:      http://${IP}"
echo "  Admin PW: ${ADMIN_PW}"

echo "=== 6) Clone + build ==="
rm -rf "$WORKDIR"
git clone --depth 1 --branch "$BRANCH" "$REPO" "$WORKDIR"
cd "$WORKDIR/backend"
dotnet publish TradeWithBeast.csproj -c Release -o /tmp/twb-api
cd "$WORKDIR/frontend"
npm ci --no-audit --no-fund 2>/dev/null || npm install --no-audit --no-fund
npm run build -- --configuration=production
WEB=/tmp/twb-web
rm -rf "$WEB" && mkdir -p "$WEB"
if [[ -d dist/frontend/browser ]]; then cp -a dist/frontend/browser/. "$WEB/"
else cp -a dist/frontend/. "$WEB/"; fi

echo "=== 7) systemd + nginx ==="
cp "$WORKDIR/deploy/digitalocean/tradewithbeast-api.service" /etc/systemd/system/
if [[ -f "$WORKDIR/deploy/digitalocean/nginx-tradewithbeast-http-ip.conf" ]]; then
  cp "$WORKDIR/deploy/digitalocean/nginx-tradewithbeast-http-ip.conf" /etc/nginx/sites-available/tradewithbeast
else
  cat > /etc/nginx/sites-available/tradewithbeast <<'NGINX'
upstream twb_api { server 127.0.0.1:8080; keepalive 32; }
server {
  listen 80 default_server;
  listen [::]:80 default_server;
  server_name _;
  root /var/www/tradewithbeast;
  index index.html;
  location /api/ { proxy_pass http://twb_api; proxy_http_version 1.1; proxy_set_header Host $host; proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for; proxy_set_header X-Forwarded-Proto $scheme; }
  location /hubs/ { proxy_pass http://twb_api; proxy_http_version 1.1; proxy_set_header Upgrade $http_upgrade; proxy_set_header Connection "upgrade"; proxy_set_header Host $host; proxy_read_timeout 3600s; }
  location / { try_files $uri $uri/ /index.html; }
}
NGINX
fi
rm -f /etc/nginx/sites-enabled/default
ln -sf /etc/nginx/sites-available/tradewithbeast /etc/nginx/sites-enabled/
systemctl daemon-reload
systemctl enable tradewithbeast-api.service
nginx -t

echo "=== 8) Deploy binaries ==="
bash "$WORKDIR/deploy/digitalocean/deploy-on-droplet.sh" /tmp/twb-api /tmp/twb-web

ufw default deny incoming
ufw default allow outgoing
ufw allow OpenSSH
ufw allow 'Nginx Full'
ufw --force enable || true

echo "=== DONE ==="
echo "Open: http://${IP}"
echo "Admin password printed above — copy it now."
curl -fsS "http://127.0.0.1:8080/api/health" && echo