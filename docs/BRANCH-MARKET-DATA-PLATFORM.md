# Branch: `feature/market-data-platform`

**Purpose:** Implement Phase 0.5 → Day 4 **without disturbing** the stable v2 line on the remote.

---

## Layout

| Branch | Role |
|--------|------|
| `origin/dev/v2-multi-broker` | **Unchanged on GitHub** until you merge — day-to-day v2 / Dhan trading |
| `feature/market-data-platform` | **All market-data platform work** — Redis, worker, provider refactor, docs, k6, golden tests |
| `release/mstock-production` | v1 production — hotfixes only; no platform merge until SLO sign-off |

**Git root:** `Automation-Trading-Application` (not parent `trade with beast` folder).

---

## Workflow

1. **Work only** on `feature/market-data-platform` (you are here after branch create).
2. Commit in small chunks (Phase 0.5 baseline, Day 1, Day 2, …).
3. Push when ready:
   ```powershell
   git push -u origin feature/market-data-platform
   ```
4. When **Phase 0.6 + SLO** pass → open PR: `feature/market-data-platform` → `dev/v2-multi-broker`.
5. After review → merge; deploy from `dev/v2-multi-broker` or cut `release/v2-market-data` later.

---

## Rollback / safety

- **`Chart:DataPlane=Legacy`** — production can stay on old chart path until Platform is proven.
- Old branch tip stays at last push until merge; no force-push to `dev/v2-multi-broker`.

---

## Not a separate GitHub repo

Same repo, **isolated branch** = faster than a second project. Optional: extract `MarketDataWorker` to its own repo **after** Day 4.

---

## తెలుగు

- **`dev/v2-multi-broker`** — పాత లైన్, remote మారదు.
- **`feature/market-data-platform`** — కొత్త market-data platform మొత్తం ఇక్కడే.
- పూర్తయిన తర్వాత PR తో merge చేస్తారు — వేరు repo అవసరం లేదు.