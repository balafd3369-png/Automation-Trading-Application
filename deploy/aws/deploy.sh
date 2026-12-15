#!/usr/bin/env bash
# Build and (re)start the app from the deployment branch. Run on the server after setup-server.sh:
#   sudo bash /opt/tradewithbeast/deploy/aws/deploy.sh
# Re-run any time to ship a new version. Data in /var/lib/tradewithbeast is kept.
set -euo pipefail

DEPLOY_BRANCH="${TWB_DEPLOY_BRANCH:-feature/market-data-platform-aws}"
REPO_DIR="${TWB_REPO_DIR:-/opt/tradewithbeast}"
DATA_ROOT="/var/lib/tradewithbeast"
ENV_FILE="/etc/tradewithbeast/environment"
WEB_ROOT="/var/www/tradewithbeast"
IMAGE="tradewithbeast-api:latest"
CONTAINER="tradewithbeast-api"

if [[ $EUID -ne 0 ]]; then
  echo "Run with sudo." >&2
  exit 1
fi

if grep -q 'REPLACE_ME' "$ENV_FILE"; then
  echo "Fill in every REPLACE_ME in $ENV_FILE first:" >&2
  grep -n 'REPLACE_ME' "$ENV_FILE" | cut -d= -f1 >&2
  exit 1
fi

echo "==> Updating code to origin/$DEPLOY_BRANCH"
git -C "$REPO_DIR" fetch --quiet origin "$DEPLOY_BRANCH"
git -C "$REPO_DIR" reset --hard --quiet "origin/$DEPLOY_BRANCH"
echo "    $(git -C "$REPO_DIR" log -1 --format='%h %s')"

echo "==> Building backend image"
docker build -t "$IMAGE" "$REPO_DIR/backend"

echo "==> Building frontend"
docker run --rm -v "$REPO_DIR/frontend":/app -w /app node:22-bookworm \
  sh -c "npm ci --no-audit --no-fund --loglevel=error && npm run build"
mkdir -p "$WEB_ROOT"
rsync -a --delete "$REPO_DIR/frontend/dist/frontend/browser/" "$WEB_ROOT/"

echo "==> Restarting backend container"
docker stop -t 20 "$CONTAINER" >/dev/null 2>&1 || true
docker rm -f "$CONTAINER" >/dev/null 2>&1 || true

if [[ -f "$DATA_ROOT/trade.sqlite" ]]; then
  echo "==> Backing up database (keeps the last 10)"
  cp "$DATA_ROOT/trade.sqlite" "$DATA_ROOT/backups/trade-$(date +%Y%m%d-%H%M%S).sqlite"
  ls -1t "$DATA_ROOT"/backups/trade-*.sqlite 2>/dev/null | tail -n +11 | xargs -r rm -f
fi

docker run -d --name "$CONTAINER" --restart unless-stopped \
  --network host \
  --env-file "$ENV_FILE" \
  -v "$DATA_ROOT":"$DATA_ROOT" \
  -v "$DATA_ROOT/mstock-session":/root/.config/TradeWithBeast \
  "$IMAGE" >/dev/null

echo "==> Waiting for /api/health"
for _ in $(seq 1 45); do
  if curl -fsS -m 3 http://127.0.0.1:8080/api/health >/dev/null 2>&1; then
    systemctl reload nginx
    docker image prune -f >/dev/null
    echo "Backend is healthy. Site: $(grep '^Infrastructure__PublicApiBaseUrl=' "$ENV_FILE" | cut -d= -f2-)"
    exit 0
  fi
  sleep 2
done

echo "Backend did not become healthy in 90s. Last log lines:" >&2
docker logs --tail 60 "$CONTAINER" >&2
exit 1
