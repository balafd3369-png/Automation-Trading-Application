# DigitalOcean production readiness audit — Phase 9B + G3

| Field | Value |
|-------|--------|
| Date | 2026-11-16 |
| Release tag | `v1.0.0-restricted-prod-2026.11.16` |
| Droplet provisioned | **No** |
| Upload / deploy executed | **No** |
| Audit scope | Full repository (read-only); no production data touched |

---

## SECTION A — Repository architecture summary

| Layer | Technology | Location |
|-------|------------|----------|
| Backend API | ASP.NET Core **net10.0**, `TradeWithBeast.csproj` | `backend/` |
| Frontend | Angular 19 production SPA | `frontend/` |
| Database | **SQLite** (`Microsoft.Data.Sqlite`), schema migrations in code | `backend/Services/TradeHistoryStore.cs` (`ApplySchemaMigration`) — **no Entity Framework** |
| PostgreSQL | Reserved in `DatabaseOptions`; not implemented | `backend/Configuration/DatabaseOptions.cs` |
| Redis | **Not used** in application code (roadmap/docs only) | `docs/SCALABILITY-ROADMAP.md` |
| Real-time | **SignalR** `MarketChartHub` at `/hubs/market-chart` | `backend/Hubs/MarketChartHub.cs`, `Program.cs` |
| Broker WebSocket | mStock market data WS (optional) | `backend/Services/MStockMarketDataWebSocketService.cs` |
| Background work | Multiple `IHostedService` (health, incidents, production safety, order polling, chart live, coordination) | `backend/Services/*HostedService.cs`, `Program.cs` |
| Auth | Session middleware + `RequireAuthenticationMiddleware`; JWT/signing via config | `backend/Middleware/` |
| Deploy (DO) | Scripts, nginx, systemd, no in-repo CI | `deploy/digitalocean/` |
| Container | Optional Docker image (net10) | `backend/Dockerfile` |

**Topology (intended):** Single Ubuntu 24.04 droplet, block volume at `/var/lib/tradewithbeast`, API on loopback `:8080`, nginx TLS termination, **single SQLite instance** (no horizontal scale).

---

## SECTION B — Production readiness score: **82 / 100**

Restricted production (paper / monitoring / admin, **live money off**) is well supported. Full production SRE maturity (rate limits, structured logging, multi-instance, automated CI) is not complete.

| Credit | Debit |
|--------|-------|
| 276 backend + 93 frontend tests (dev branch; +1 rate-limit test) | No GitHub Actions / CI pipeline in repo |
| Per-IP ASP.NET rate limiting (auth, API, SignalR) | No Serilog / centralized log schema |
| Phase 7–8 safety + monitoring surfaces | Documented **manual live-risk** gaps (`docs/MANUAL-LIVE-RISK-REMEDIATION.md`) |
| Deployment startup validator + emergency gate stack | Single-host SQLite limits recovery RTO under load |
| SQLite backup service + scripts | Backup cadence not automated in-repo |
| SQLite CVE remediated (3.50.3) | npm audit advisories in dev toolchain (not bundled in prod API) |

---

## SECTION C — DigitalOcean readiness score: **72 / 100**

Repository **deployment assets** are strong; **live infrastructure** score is zero until a droplet exists.

| Asset readiness | Infra readiness |
|-----------------|-----------------|
| Scripts, runbooks, preflight, upload path — **complete** | Droplet, volume, DNS, TLS, env file — **not present** |
| net10.0 + nginx/systemd templates — **complete** | `verify-infrastructure.sh` on server — **never run** |

---

## SECTION D — Critical blockers

| ID | Severity | Issue | Evidence |
|----|----------|-------|----------|
| B-1 | **CRITICAL** | **No production host** — Phase 9B steps 1–8 not completed | No droplet IP, no server-side `verify-infrastructure.sh` output |
| B-2 | **CRITICAL** | **G3 gate cannot pass** until mandatory infra checks succeed on Linux | `deploy/digitalocean/verify-infrastructure.sh` (mount, .NET 10, `twb`, env) |
| B-3 | **HIGH** | **Production secrets not on server** — API will not start in Production without strong `SystemIdentity__AdminPassword` + JWT/encryption keys | `DeploymentStartupValidator.cs`, `deploy/digitalocean/env.template` |
| B-4 | **HIGH** | **`Cors:AllowedOrigins` empty** in shipped `appsettings.Production.json` — startup warns; browser sessions need env overrides | `backend/appsettings.Production.json` |
| B-5 | **LOW** | **Local untracked dev files** may remain on workstation; release tree should exclude WIP via `Compile Remove` in csproj | `TradeWithBeast.csproj`, `TradeWithBeast.Tests.csproj` |

**Live trading:** **Not a critical failure** — `LiveTrading.Enabled` is **false** in `appsettings.Production.json`, `env.template`, preflight, and `verify-infrastructure.sh` (when env exists).

---

## SECTION E — Security findings

| ID | Severity | Finding | Path / note |
|----|----------|---------|-------------|
| S-1 | **PASS** | Per-IP **fixed-window rate limiting** — `login`/`register` (auth policy), other controllers (API policy), `/hubs/*` (SignalR); `/api/health` exempt | `backend/RateLimiting/*`, `Program.cs`, `RateLimitingAuthApiTests` |
| S-2 | **MEDIUM** | **Public** `/api/health` and `/api/platform/features` without auth (by design) | `RequireAuthenticationMiddleware.cs` |
| S-3 | **MEDIUM** | Production requires secrets via env — **none in git** (good); placeholders only in template | `deploy/digitalocean/env.template` |
| S-4 | **LOW** | `AllowedHosts: *` in Production JSON — rely on nginx + firewall | `appsettings.Production.json` |
| S-5 | **LOW** | No HSTS header in nginx template (certbot may add) | `nginx-tradewithbeast.conf` |
| S-6 | **PASS** | No committed API keys; JWT/encryption keys empty in repo configs | `appsettings*.json` |
| S-7 | **PASS** | SQL via parameterized ADO/Sqlite — no raw string SQL injection in typical stores | `TradeHistoryStore.cs` pattern |
| S-8 | **PASS** | Production blocks default admin password | `DeploymentStartupValidator.cs`, `AdminPasswordValidator` |

---

## SECTION F — Performance findings

| ID | Severity | Finding |
|----|----------|---------|
| P-1 | **MEDIUM** | SQLite + single writer — suitable for **one** API instance only (`docs/ARCHITECTURE-PERFORMANCE-AUDIT.md`) |
| P-2 | **MEDIUM** | Large frontend bundle / SCSS budget warning at prod build (non-blocking) |
| P-3 | **LOW** | Static `ConcurrentDictionary` watch ref-counts in `ChartLiveStreamService` — bounded keys per connection disconnect cleanup |
| P-4 | **LOW** | `UseOutputCache` on API — review cache headers for authenticated routes |

---

## SECTION G — WebSocket / SignalR findings

| ID | Severity | Finding | Detail |
|----|----------|---------|--------|
| W-1 | **LOW** | Hub path | `/hubs/market-chart` (nginx proxies `/hubs/`) |
| W-2 | **PASS** | Disconnect cleanup | `MarketChartHub.OnDisconnectedAsync` → `ChartLiveStreamService.ClearConnection` |
| W-3 | **PASS** | Nginx WebSocket headers | `Upgrade`, `Connection`, long `proxy_read_timeout` in `nginx-tradewithbeast.conf` |
| W-4 | **MEDIUM** | **No SignalR Redis backplane** — single instance only | Expected for Phase 9B single host |
| W-5 | **MEDIUM** | Reconnect is **client responsibility** (Angular `chart-stream.service.ts`) — server tracks connections via SignalR |
| W-6 | **LOW** | `SignalRServerHealthTracker` records connect/disconnect for monitoring |

---

## SECTION H — Database findings

| ID | Severity | Finding |
|----|----------|---------|
| D-1 | **PASS** | Production paths on volume: `/var/lib/tradewithbeast/trade.sqlite`, backups under `backups/` |
| D-2 | **PASS** | `PersistentStorageValidator` + systemd `RequiresMountsFor` (app refuses/won't start if unmounted on Linux) |
| D-3 | **PASS** | `SqliteDatabaseBackupService`, `backup-sqlite.sh`, Phase 7 tests |
| D-4 | **MEDIUM** | Schema migrations are **inline** in `TradeHistoryStore` — no EF migration history table; backup before upgrade mandatory |
| D-5 | **MEDIUM** | Index coverage not exhaustively audited here — operational monitoring via admin health APIs |

---

## SECTION I — Infrastructure findings (Phase 9B checklist)

| # | Requirement | Repo / docs | Live server |
|---|-------------|-------------|-------------|
| 1 | DO deployment artifacts | **PASS** — `deploy/digitalocean/artifacts` via `deploy-release.ps1` (gitignored) | N/A |
| 2 | Nginx production config | **PASS** — `deploy/digitalocean/nginx-tradewithbeast.conf` | Not installed |
| 3 | Systemd unit | **PASS** — `deploy/digitalocean/tradewithbeast-api.service` | Not installed |
| 4 | .NET 10 runtime instructions | **PASS** — `docs/PHASE9A-DIGITALOCEAN-INFRASTRUCTURE-GUIDE.md` §6 | Not installed |
| 5 | Persistent volume paths | **PASS** — configurable `TWB_DATA_ROOT`, `provision-persistent-volume.sh` | Not mounted |
| 6 | TLS supported | **PASS** — nginx + certbot docs | Not configured |
| 7 | Reverse proxy headers | **PASS** — `X-Forwarded-*` in nginx | N/A |
| 8 | WebSocket proxy | **PASS** — `/hubs/` block | N/A |
| 9 | Production env file | **PASS** — `env.template` → `/etc/tradewithbeast/environment` | **Missing** |
| 10 | Health endpoints | **PASS** — `GET /api/health` in `Program.cs` | N/A |

**Required deployment files (existence):**

| File | Status |
|------|--------|
| `deploy/digitalocean/verify-infrastructure.sh` | Present |
| `deploy/digitalocean/upload-release.ps1` | Present |
| `deploy/digitalocean/deploy-on-droplet.sh` | Present |
| `deploy/digitalocean/deploy-release.ps1` | Present |
| `deploy/digitalocean/PRODUCTION-RUNBOOK.md` | Present |
| `docs/PHASE9A-DIGITALOCEAN-INFRASTRUCTURE-GUIDE.md` | Present |
| `docs/PHASE9B-DIGITALOCEAN-PROVISIONING.md` | Present |

---

## SECTION J — Required code changes (before live-money or scale-out)

| Priority | Item | Action |
|----------|------|--------|
| **None for 9B restricted deploy** | — | Rebuild/tag after merging rate-limit commit, or cherry-pick to release branch |
| HIGH (post-9C, pre-live) | Manual live-risk remediation | Complete `docs/MANUAL-LIVE-RISK-REMEDIATION.md` items |
| LOW | Local WIP files | Keep untracked or move off `backend/`; csproj `Compile Remove` guards default builds |

### Section J — Files changed (autonomous hardening pass, 2026-11-16)

| File | Change |
|------|--------|
| `backend/Configuration/RateLimitOptions.cs` | New — tunable limits |
| `backend/RateLimiting/RateLimitingServiceExtensions.cs` | `AddRateLimiter` + policies |
| `backend/RateLimiting/RateLimitPolicyNames.cs` | Policy constants |
| `backend/RateLimiting/DefaultApiRateLimitConvention.cs` | API policy on controllers (except Auth) |
| `backend/Program.cs` | `UseRouting` / `UseRateLimiter`, SignalR policy |
| `backend/Controllers/AuthController.cs` | Auth policy on login/register |
| `backend/appsettings*.json` | `RateLimiting` section |
| `backend/TradeWithBeast.csproj` | Exclude WIP `LiveExecutionRiskValidator.cs` |
| `backend/tests/.../RateLimitingAuthApiTests.cs` | Integration test |
| `backend/tests/TradeWithBeast.Tests.csproj` | Exclude local WIP tests |

**Do not merge untracked local files into release tag.**

---

## SECTION K — Required config changes (on server, Phase 9B)

1. Create `/etc/tradewithbeast/environment` from `deploy/digitalocean/env.template` (mode **600**).
2. Set `LiveTrading__Enabled=false` (mandatory).
3. Set `SystemIdentity__AdminPassword`, `Security__JwtSigningKey`, `Security__DataEncryptionKey`.
4. Set `Cors__AllowedOrigins__0` and `Infrastructure__PublicApiBaseUrl` to real HTTPS origin.
5. Replace `yourdomain.com` in nginx config; run certbot.
6. Ensure `ASPNETCORE_URLS=http://127.0.0.1:8080`.

---

## SECTION L — Required deployment changes

| Step | Owner | Status |
|------|-------|--------|
| Complete Phase 9B operator sequence | Human + DO dashboard | **Pending** |
| Run `verify-infrastructure.sh` until 0 mandatory FAIL | On droplet | **Pending** |
| Only then `preflight.sh` + `upload-release.ps1` | Workstation | **Blocked by G3** |
| `deploy-on-droplet.sh` on server | **After 9C gate** | Not run |

---

## SECTION M — G3 gate result: **FAIL**

**Rationale (evidence-based):**

- G3 is defined as **`verify-infrastructure.sh` passes all mandatory checks on the production host**.
- No droplet, no mounted volume, no `.NET 10` runtime on target, no production env file, no TLS — therefore **mandatory checks would fail** on every run today.
- Repository preflight and release tag do **not** substitute for G3.

**G3 PASS criteria (reference):** `deploy/digitalocean/verify-infrastructure.sh` exits 0 with `MANDATORY_FAILED=0` (mount at `/var/lib/tradewithbeast`, user `twb`, ASP.NET Core 10, backup dir, env `LiveTrading__Enabled=false`, no `REPLACE_WITH` when env checked).

---

## SECTION N — GO / NO-GO

| Decision | Scope | Verdict |
|----------|-------|---------|
| **Repository ready for restricted Phase 9C upload?** | After G3 PASS | **CONDITIONAL GO** — artifacts and scripts at tag `v1.0.0-restricted-prod-2026.11.16` |
| **Phase 9B infrastructure complete?** | DO host | **NO-GO** — provision droplet first |
| **Upload release now?** | `upload-release.ps1` | **NO-GO** — G3 **FAIL** |
| **Enable live trading?** | Production | **NO-GO** — remains `false` |
| **Overall restricted production launch** | End-to-end | **NO-GO** until 9B complete + G3 PASS + 9C deploy + post-deploy verification |

### Final recommendation

1. Execute **`docs/PHASE9B-DIGITALOCEAN-PROVISIONING.md`** steps 1–8 on a **new** droplet.
2. On workstation: `git checkout v1.0.0-restricted-prod-2026.11.16` (clean tree — no untracked dev files).
3. When `verify-infrastructure.sh` is green → **Phase 9C** deploy only (still `LiveTrading__Enabled=false`).
4. Do **not** start another development phase until restricted production is running and monitored.

---

## Live trading safety verification

| Source | `LiveTrading` / `LiveTrading__Enabled` |
|--------|----------------------------------------|
| `backend/appsettings.Production.json` | `"Enabled": false` |
| `deploy/digitalocean/env.template` | `LiveTrading__Enabled=false` |
| `deploy/digitalocean/preflight.sh` | Fails if manifest/config enable live |
| `deploy/digitalocean/deploy-release.ps1` | `liveTradingEnabled: false` in manifest |
| `docs/RELEASE-CHECKSUMS.json` | `liveTradingEnabled: false` |

**Result:** Shipped configuration **guarantees live trading off** unless operator overrides env on server (infra script fails if not `false`).

---

## Evidence commands (reproducible)

```powershell
# At release tag, clean tree
git checkout v1.0.0-restricted-prod-2026.11.16
dotnet list package --vulnerable --include-transitive  # expect no SQLite GHSA
bash deploy/digitalocean/preflight.sh
```

```bash
# On droplet (after 9B provisioning)
bash verify-infrastructure.sh
TWB_DOMAIN=<host> TWB_CHECK_TLS=1 TWB_ENV_FILE=/etc/tradewithbeast/environment bash verify-infrastructure.sh
```