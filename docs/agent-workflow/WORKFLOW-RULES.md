# Workflow rules

## State machine

Allowed forward transitions (enforced by `validate-agent-workflow.ps1`):

| From | To | Required evidence |
|------|-----|-------------------|
| NEW | ARCHITECTURE_REVIEW | — |
| ARCHITECTURE_REVIEW | ARCHITECTURE_APPROVED | `APPROVALS/{id}.md` with `decision: APPROVED` |
| ARCHITECTURE_APPROVED | IMPLEMENTATION_IN_PROGRESS | valid lock optional |
| IMPLEMENTATION_IN_PROGRESS | IMPLEMENTATION_COMPLETE | `IMPLEMENTATION-REPORTS/{id}.md` |
| IMPLEMENTATION_COMPLETE | TESTING_IN_PROGRESS | — |
| TESTING_IN_PROGRESS | TEST_PASSED / TEST_FAILED | `TEST-REPORTS/{id}.md` |
| TEST_PASSED | VALIDATION_IN_PROGRESS | — |
| VALIDATION_IN_PROGRESS | VALIDATION_PASSED / VALIDATION_FAILED | `VALIDATION-REPORTS/{id}.md` |
| VALIDATION_PASSED | FINAL_ARCHITECTURE_REVIEW | — |
| FINAL_ARCHITECTURE_REVIEW | APPROVED | `APPROVALS/{id}.md` → `final_signoff` |
| TEST_FAILED / VALIDATION_FAILED | REWORK | blocker doc updated |
| REWORK | IMPLEMENTATION_IN_PROGRESS | architecture reapproval if scope changed |

**Forbidden:** skipping stages; setting `APPROVED` without validation + final architecture; starting P1-VAL-003 Stage 3 while P1-VAL-002 not `APPROVED`.

## Security (mandatory)

1. No secrets in json, code, or reports.
2. No live orders or live trading enablement by agents.
3. No production deploy without `NEEDS HUMAN APPROVAL`.
4. No credential rotation automation.
5. No marking failed tests as passed.

## File ownership

| Path pattern | Owner agent |
|--------------|-------------|
| `backend/**` (non-test) | implementation-agent |
| `backend/tests/**` | implementation-agent or testing-agent if tasked |
| `docs/agent-workflow/IMPLEMENTATION-REPORTS/*` | implementation-agent |
| `docs/agent-workflow/TEST-REPORTS/*` | testing-agent |
| `docs/agent-workflow/VALIDATION-REPORTS/*` | validation-agent |
| `docs/agent-workflow/APPROVALS/*` | architecture-agent |
| `TASK-REGISTER.json` | orchestrator (after script pass) |

## Locks

Before implementation, create `docs/agent-workflow/.locks/TASK-{id}.json`. Only one owner. Orchestrator clears stale locks (>4h) with note in HISTORY.