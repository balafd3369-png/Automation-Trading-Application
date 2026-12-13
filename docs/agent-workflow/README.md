# Agent workflow — Trade With Beast

File-backed multi-agent engineering for Cursor. Specialists are **subagents** under `.cursor/agents/`; the **orchestrator** advances tasks via `TASK-REGISTER.json` and report folders.

## How to use (one entry point)

```text
@orchestrator-agent Start the next eligible task. Read PROJECT-STATUS.md and TASK-REGISTER.json.
```

Periodic check:

```powershell
.\scripts\agent-workflow-status.ps1
```

## What existed before (2026-12-01 assessment)

| Item | Status |
|------|--------|
| `.cursor/agents/` | **Missing** — created in this workflow setup |
| `AGENTS.md` | **Missing** — created |
| Slash prompts (`/architecture-agent`, etc.) | **Ad hoc** in chat only — now formalized as subagent files |
| `P0-SEC-002` handoff | `docs/phase1d.1/evidence/P0-SEC-002-TEST-HANDOFF.md` — migrated into register |
| Phase / architecture docs | `PHASE0-LOCKED-ARCHITECTURE-AND-IMPLEMENTATION.md`, phase1d.1 — **preserved** |
| CI workflow gates | Partial (`AppsettingsSecretsHygieneTests`) — extended by `validate-agent-workflow.ps1` |

## Cursor capabilities (this environment)

| Capability | Supported | Notes |
|------------|-----------|-------|
| Project subagents `.cursor/agents/*.md` | Yes | Invoke with `@name` in Cursor chat |
| Task tool (`explore`, `generalPurpose`, …) | Yes | Orchestrator uses for parallel **read-only** work |
| Custom Task types per agent | **No** | Inject agent body from `.md` in Task prompt |
| Unattended agent-to-agent without parent | **No** | User or orchestrator turn required between hops |
| Cursor Automations (scheduled handoff) | Optional | Not configured; see `~/.cursor/skills-cursor/automate` |
| Hooks `.cursor/hooks.json` | Yes | Optional; not required for MVP |
| Shared git files as message bus | Yes | **Primary mechanism** |

## Documentation map

| File | Purpose |
|------|---------|
| [WORKFLOW-RULES.md](WORKFLOW-RULES.md) | Lifecycle, forbidden transitions, security |
| [AGENT-COMMUNICATION.md](AGENT-COMMUNICATION.md) | Handoff templates, locks |
| [DEPENDENCY-MAP.md](DEPENDENCY-MAP.md) | P0–P5 and Stage 2/3 gates |
| [PROJECT-STATUS.md](PROJECT-STATUS.md) | Dashboard |
| [TASK-REGISTER.json](TASK-REGISTER.json) | Machine-readable tasks |
| [task-schema.json](task-schema.json) | JSON schema |

## Report folders

- `IMPLEMENTATION-REPORTS/` — post-implementation
- `TEST-REPORTS/` — post-testing
- `VALIDATION-REPORTS/` — post-validation
- `APPROVALS/` — architecture decisions
- `BLOCKERS/` — active blockers
- `HISTORY/` — assessments and demo traces