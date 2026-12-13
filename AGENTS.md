# Trade With Beast — Multi-Agent Engineering

This repository uses **file-backed coordination** between specialist Cursor subagents. The orchestrator is the only entry point you need for phased work.

## Quick start

In Cursor chat (project root: `Automation-Trading-Application`):

```
@orchestrator-agent Start the next eligible task from docs/agent-workflow/PROJECT-STATUS.md
```

Or slash-style (same body as agent prompt):

```
/orchestrator-agent
Continue the workflow: read TASK-REGISTER.json, pick the next eligible task, delegate to the correct specialist via subagent or Task, update shared state files.
```

**Status command (local):**

```powershell
.\scripts\agent-workflow-status.ps1
```

## Specialist agents (`.cursor/agents/`)

| Agent | Invoke | Role |
|-------|--------|------|
| Orchestrator | `@orchestrator-agent` | Coordinates lifecycle, updates `PROJECT-STATUS.md`, delegates work |
| Architecture | `@architecture-agent` | Plans, approves tasks, final sign-off authority |
| Implementation | `@implementation-agent` | Code changes only after architecture approval |
| Testing | `@testing-agent` | Independent tests, no production code fixes |
| Validation | `@validation-agent` | Acceptance criteria, PASS/FAIL/BLOCKED |

## Source of truth

- `docs/agent-workflow/TASK-REGISTER.json` — task state machine
- `docs/agent-workflow/PROJECT-STATUS.md` — dashboard
- `docs/agent-workflow/*/REPORTS/` — handoffs and evidence
- `docs/agent-workflow/APPROVALS/` — architecture decisions

See [docs/agent-workflow/README.md](docs/agent-workflow/README.md) for rules and limitations.

## Application architecture (unchanged)

Locked baseline: `docs/PHASE0-LOCKED-ARCHITECTURE-AND-IMPLEMENTATION.md`, Phase 1D.1 rollout, Stage 2 / Stage 3 gates.

Agents must not rewrite the approved market-data or trading execution architecture without architecture-agent approval.