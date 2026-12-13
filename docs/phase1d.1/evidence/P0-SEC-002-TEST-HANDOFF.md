# P0-SEC-002 — Implementation complete (testing-agent handoff)

**Task:** Remove committed Dhan credentials; local user-secrets workflow  
**Date:** 2026-12-01  
**Scope:** Config + docs + hygiene tests only. No deploy, no live trading, no broker logic changes.

## Changed files

| File | Change |
|------|--------|
| `backend/appsettings.Development.json` | `Dhan.ClientId` / `Dhan.AccessToken` cleared |
| `backend/appsettings.Development.example.json` | **Added** — safe template |
| `backend/tests/.../AppsettingsSecretsHygieneTests.cs` | **Added** — 5 theory cases |
| `docs/CONFIGURATION.md` | Dhan user-secrets + table row |
| `HOW-TO-RUN.md` | Dhan user-secrets section |

## Build / test

```text
dotnet build backend/TradeWithBeast.csproj — SUCCESS (0 warnings)
dotnet test --filter FullyQualifiedName~AppsettingsSecretsHygieneTests — 5/5 PASS
```

## Acceptance criteria (testing-agent)

| # | Criterion | How to verify |
|---|-----------|----------------|
| AC1 | No JWT in tracked appsettings | `rg eyJ backend/appsettings*.json` → no matches |
| AC2 | Hygiene tests pass | Filter above |
| AC3 | App loads Dhan from user-secrets | Set secrets, restart API, confirm Dhan feed not 401 (manual) |
| AC4 | `LiveTrading.Enabled` unchanged | `appsettings.Development.json` still `false` |
| AC5 | Chart/Platform env unchanged | `Chart.DataPlane=Platform` retained in Development |

## Manual test script (operator)

```powershell
cd backend
dotnet user-secrets set "Dhan:ClientId" "<client-id>"
dotnet user-secrets set "Dhan:AccessToken" "<token-from-dhan-portal>"
dotnet run --no-launch-profile --urls http://127.0.0.1:45211
# Optional: Invoke-RestMethod http://127.0.0.1:45211/api/board — board loads
```

After this commit, **local dev requires user-secrets** for Dhan until env vars are set.

## Out of scope (follow-ups)

- **P0-SEC-001** — Rotate JWT at Dhan portal (exposed token may exist in git history)
- **P0-SEC-003** — `.gitignore` for `appsettings.Development.json` (optional)
- No git history rewrite

## Rollback

Revert this commit; restore token only via user-secrets, not json.