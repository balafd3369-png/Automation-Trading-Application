# Phase 9C — deploy now (operator checklist)

**Constraints:** `LiveTrading__Enabled=false`; upload only after **G3 PASS**.

---

## A. Workstation (you or agent)

```powershell
cd Automation-Trading-Application
git pull   # after commit pushed
.\deploy\digitalocean\deploy-release.ps1
.\deploy\digitalocean\preflight.ps1
.\deploy\digitalocean\verify-ssh.ps1 -Server <DROPLET_IP> -IdentityFile <KEY_PATH>
```

---

## B. Server first-time (SSH as root)

| # | Command / action |
|---|------------------|
| 1 | Mount volume: `provision-persistent-volume.sh` (see Phase 9A guide) |
| 2 | `adduser --system --group twb` |
| 3 | `apt install` nginx, `aspnetcore-runtime-10.0`, certbot, ufw, rsync, sqlite3 |
| 4 | Copy `env.template` → `/etc/tradewithbeast/environment`, **chmod 600**, fill secrets, `LiveTrading__Enabled=false` |
| 5 | Install `tradewithbeast-api.service`, nginx site (edit `yourdomain.com`) |
| 6 | `certbot --nginx -d <hostname>` after DNS A record points to droplet |
| 7 | `bash verify-infrastructure.sh` then `TWB_DOMAIN=... TWB_CHECK_TLS=1 TWB_ENV_FILE=/etc/tradewithbeast/environment bash verify-infrastructure.sh` → **0 mandatory FAIL** |

---

## C. Upload + activate

```powershell
.\deploy\digitalocean\upload-release.ps1 -Server <IP> -IdentityFile <KEY> -IUnderstandG3Required
```

```bash
ssh root@<IP>
cd /tmp/twb-release
bash deploy-on-droplet.sh ./artifacts/api ./artifacts/web
curl -fsS https://<hostname>/api/health
```

---

## D. Post-deploy

- Log in as admin (password from env file)
- Admin → deployment readiness / system health
- Confirm SQLite under `/var/lib/tradewithbeast/trade.sqlite`
- Schedule `backup-sqlite.sh` (cron)

---

## If something fails

| Symptom | Check |
|---------|--------|
| API won’t start | `journalctl -u tradewithbeast-api -n 80` — missing JWT/admin password |
| 502 from nginx | `curl http://127.0.0.1:8080/api/health` on server |
| CORS / login from browser | `Cors__AllowedOrigins__0` and `Infrastructure__PublicApiBaseUrl` match HTTPS URL |
| Volume | `mountpoint /var/lib/tradewithbeast` |