# Agent communication

## Bus pattern

Agents do **not** pass free-text in chat as the source of truth. They read and write repository paths.

```text
Orchestrator
    → selects task from TASK-REGISTER.json
    → invokes @specialist-agent (or Task + agent .md body)
Specialist
    → writes scoped report file
    → updates task fields listed in agent definition
Orchestrator
    → runs validate-agent-workflow.ps1
    → updates PROJECT-STATUS.md
```

## Standard handoff header

Every report must start with:

```yaml
task_id: P0-SEC-002
agent: testing-agent
completed_at: 2026-12-01T08:19:00+05:30
verdict: PASS # if applicable
next_required_agent: validation-agent
recommended_action: "Run @validation-agent for {task_id}"
```

## Parallel work

| Safe parallel | Unsafe parallel |
|---------------|-----------------|
| architecture audit + explore on different dirs | two agents editing `BrokerAuthController.cs` |
| testing-agent run while user runs manual Stage 2 gates | two tasks same lock |

## Delegation prompt template (orchestrator → Task tool)

```text
You are acting as the testing-agent for Trade With Beast.
Read: .cursor/agents/testing-agent.md
Read: docs/agent-workflow/TASK-REGISTER.json task {id}
Read: docs/agent-workflow/IMPLEMENTATION-REPORTS/{id}.md
Execute testing-agent duties. Write TEST-REPORTS/{id}.md only.
Do not modify production code.
```

## Evidence links

Use repo-relative paths only, e.g. `docs/phase1d.1/evidence/market-open-0920.json`. Never embed tokens.