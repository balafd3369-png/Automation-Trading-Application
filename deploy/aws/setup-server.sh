#!/usr/bin/env bash
# One-time setup for a fresh Ubuntu 24.04 EC2 instance.
#
#   curl -fsSL https://raw.githubusercontent.com/balafd3369-png/Automation-Trading-Application/main/deploy/aws/setup-server.sh -o setup-server.sh
#   sudo bash setup-server.sh /dev/nvme1n1      # pass the extra EBS data volume (see `lsblk`), or omit to use the root disk
#
# Safe to re-run: never reformats a volume that already has a filesystem and never overwrites the environment file.
set -euo pipefail

REPO_URL="${TWB_REPO_URL:-https://github.com/balafd3369-png/Automation-Trading-Application.git}"
DEPLOY_BRANCH="${TWB_DEPLOY_BRANCH:-feature/market-data-platform-aws}"
REPO_DIR="${TWB_REPO_DIR:-/opt/tradewithbeast}"
DATA_ROOT="/var/lib/tradewithbeast"
ENV_DIR="/etc/tradewithbeast"
ENV_FILE="$ENV_DIR/environment"
DATA_DEVICE="${1:-}"

if [[ $EUID -ne 0 ]]; then
  echo "Run with sudo." >&2
  exit 1
fi

echo "==> Installing packages (docker, nginx, certbot, git)"
export DEBIAN_FRONTEND=noninteractive
apt-get update -y
apt-get install -y docker.io nginx certbot python3-certbot-nginx git curl rsync openssl
systemctl enable --now docker nginx

if ! swapon --show | grep -q .; then
  echo "==> Adding 2G swap (keeps .NET + Angular builds from running out of memory)"
  fallocate -l 2G /swapfile
  chmod 600 /swapfile
  mkswap /swapfile
  swapon /swapfile
  echo '/swapfile none swap sw 0 0' >> /etc/fstab
fi

mkdir -p "$DATA_ROOT"
if [[ -n "$DATA_DEVICE" ]]; then
  if [[ ! -b "$DATA_DEVICE" ]]; then
    echo "Data device $DATA_DEVICE not found. Check with: lsblk" >&2
    exit 1
  fi
  if ! blkid "$DATA_DEVICE" >/dev/null 2>&1; then
    echo "==> Formatting empty data volume $DATA_DEVICE (ext4)"
    mkfs.ext4 -L twb-data "$DATA_DEVICE"
  fi
  UUID="$(blkid -s UUID -o value "$DATA_DEVICE")"
  if ! grep -q "$UUID" /etc/fstab; then
    echo "UUID=$UUID $DATA_ROOT ext4 defaults,nofail 0 2" >> /etc/fstab
  fi
  mountpoint -q "$DATA_ROOT" || mount "$DATA_ROOT"
  echo "==> Data volume mounted at $DATA_ROOT"
else
  echo "==> No data volume given; using the root disk for $DATA_ROOT"
fi
mkdir -p "$DATA_ROOT/backups" "$DATA_ROOT/mstock-session"

echo "==> Fetching code into $REPO_DIR"
if [[ -d "$REPO_DIR/.git" ]]; then
  git -C "$REPO_DIR" fetch --quiet origin "$DEPLOY_BRANCH"
  git -C "$REPO_DIR" reset --hard --quiet "origin/$DEPLOY_BRANCH"
else
  git clone --quiet --branch "$DEPLOY_BRANCH" "$REPO_URL" "$REPO_DIR"
fi

mkdir -p "$ENV_DIR"
if [[ ! -f "$ENV_FILE" ]]; then
  echo "==> Creating $ENV_FILE with generated secrets"
  TOKEN="$(curl -fsS -m 3 -X PUT http://169.254.169.254/latest/api/token -H 'X-aws-ec2-metadata-token-ttl-seconds: 60' || true)"
  PUBLIC_IP="$(curl -fsS -m 3 -H "X-aws-ec2-metadata-token: $TOKEN" http://169.254.169.254/latest/meta-data/public-ipv4 || true)"
  PUBLIC_URL="http://${PUBLIC_IP:-REPLACE_ME}"
  ADMIN_PASSWORD="Twb-$(openssl rand -base64 18 | tr -d '/+=')!"
  sed \
    -e "s|^SystemIdentity__AdminPassword=.*|SystemIdentity__AdminPassword=$ADMIN_PASSWORD|" \
    -e "s|^Security__JwtSigningKey=.*|Security__JwtSigningKey=$(openssl rand -base64 48 | tr -d '\n')|" \
    -e "s|^Security__DataEncryptionKey=.*|Security__DataEncryptionKey=$(openssl rand -base64 48 | tr -d '\n')|" \
    -e "s|^Infrastructure__PublicApiBaseUrl=.*|Infrastructure__PublicApiBaseUrl=$PUBLIC_URL|" \
    -e "s|^Cors__AllowedOrigins__0=.*|Cors__AllowedOrigins__0=$PUBLIC_URL|" \
    "$REPO_DIR/deploy/aws/env.template" > "$ENV_FILE"
  chmod 600 "$ENV_FILE"
  echo
  echo "    Generated admin password (save it now, it is only stored in $ENV_FILE):"
  echo "    $ADMIN_PASSWORD"
  echo
else
  echo "==> $ENV_FILE already exists; leaving it unchanged"
fi

echo "==> Installing nginx site"
cp "$REPO_DIR/deploy/aws/nginx-tradewithbeast.conf" /etc/nginx/sites-available/tradewithbeast
ln -sf /etc/nginx/sites-available/tradewithbeast /etc/nginx/sites-enabled/tradewithbeast
rm -f /etc/nginx/sites-enabled/default
mkdir -p /var/www/tradewithbeast
nginx -t
systemctl reload nginx

echo
echo "Setup done. Next:"
echo "  1. sudo nano $ENV_FILE      # set SystemIdentity__AdminEmail and any broker keys; remove every REPLACE_ME"
echo "  2. sudo bash $REPO_DIR/deploy/aws/deploy.sh"
