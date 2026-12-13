# Agent C — Phase 1C.1 Platform chart coverage

**Scope:** `docs/phases/PHASE-1C.1-PLATFORM-CHART-COVERAGE-AGENT-B-BRIEF.md`  
**Prerequisite:** Phase 1C PASS  
**Operational PASS (step-by-step):** `PHASE-1C.1-PASS-CHECKLIST.md` · **Resume / session:** `SESSION-RETRY-RULES.md`

---

## 1. Timescale

```powershell
docker exec automation-trading-application-timescaledb-1 psql -U platform -d charts -c `
  "SELECT COUNT(DISTINCT symbol) AS eq_with_5m FROM candles WHERE interval='5minute' AND symbol NOT IN ('NIFTY','BANKNIFTY','FINNIFTY','MIDCPNIFTY','SENSEX');"
```

- [ ] **≥ 60** distinct equity symbols with `5minute` rows (target **65**)

Spot-check (0 rows before backfill):

- [ ] `APOLLOHOSP`, `MARUTI`, `COALINDIA`, `EICHERMOT` each have `minute`, `5minute`, `15minute` counts **> 0**

---

## 2. Platform API (automated — all 65 equities)

**Do not** click through 70 symbols. Run Agent C after **1C.1 backfill** completes and backend is up (`start-app.ps1` → `Chart:DataPlane=Platform`).

```powershell
cd Automation-Trading-Application
.\scripts\verify-phase1c1-charts.ps1 -SqlCheck
```

Expect a summary like:

```text
Total equities: 65
OK           58
ERROR        7
Chart history present (API): 58
Missing chart history (API): 7
```

Or use the inline loop (add `Cache-Control: no-cache` — chart output cache is 40s and can serve stale 404s during backfill):

```powershell
$symbols = (Invoke-RestMethod "http://127.0.0.1:45211/api/board").symbols |
  Where-Object { $_.name -notin @('NIFTY','BANKNIFTY','FINNIFTY','MIDCPNIFTY','SENSEX') } |
  Select-Object -ExpandProperty name
$h = @{ 'Cache-Control' = 'no-cache'; 'Pragma' = 'no-cache' }
$result = foreach ($s in $symbols) {
  $enc = [uri]::EscapeDataString($s)
  try {
    $c = Invoke-RestMethod "http://127.0.0.1:45211/api/board/chart/${enc}?interval=5minute&depth=fast" -Headers $h
    [PSCustomObject]@{ Symbol = $s; Bars = $c.candles.Count; Status = if ($c.candles.Count -gt 0) { 'OK' } else { 'EMPTY' } }
  } catch {
    [PSCustomObject]@{ Symbol = $s; Bars = 0; Status = 'ERROR' }
  }
}
$result | Group-Object Status
$result | Where-Object Status -ne 'OK' | Select-Object -ExpandProperty Symbol
```

Gate:

- [ ] **≥ 60** equities `Status = OK`, `chartSource = Platform`, `bars > 0`
- [ ] Missing list matches only symbols not yet backfilled or true failures (investigate log)

Spot API (optional):

```powershell
foreach ($n in 'APOLLOHOSP','MARUTI','ULTRACEMCO','EICHERMOT') {
  $enc = [uri]::EscapeDataString($n)
  $c = Invoke-RestMethod "http://127.0.0.1:45211/api/board/chart/${enc}?interval=5minute&depth=full" -Headers @{ 'Cache-Control'='no-cache' }
  "$($n) source=$($c.chartSource) bars=$($c.candles.Count) b1=$($c.b1)"
}
```

- [ ] `b1` matches board when `zonesVerified` (on spot-check names only)

---

## 3. UI (manual — 9 symbols only)

| Rail | Symbols |
|------|---------|
| **BUYING** | MARUTI, APOLLOHOSP, AXISBANK |
| **SELLING** | COALINDIA, ITC, RELIANCE |
| **RANGE** | TCS, ICICIBANK, INFY |

- [ ] Each loads **5m / 15m**, no blank TradingView pane (hard refresh **Ctrl+F5**)
- [ ] Zone overlays visible when board `zonesVerified`

---

## Decision

**PASS** → log Phase 1C.1 in `PHASE-EXECUTION-LOG.md`  
**FAIL** → attach backfill log + SQL counts for missing symbols