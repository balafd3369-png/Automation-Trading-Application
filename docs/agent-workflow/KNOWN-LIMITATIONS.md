# Known limitations

| Limitation | Mitigation |
|------------|------------|
| No automatic agent-to-agent messaging without a parent Cursor turn | Use `@orchestrator-agent` between hops; file reports as bus |
| Task tool types are not custom agents | Orchestrator embeds `.cursor/agents/*.md` body in Task prompt |
| Manual slash prompts still work but should end in repo files | Agents must write TEST/VALIDATION reports |
| STATUS files can be edited without script | Run `validate-agent-workflow.ps1` before trust |
| Cursor Automations not configured | Optional future scheduled orchestrator |
| Full unattended lifecycle | Not claimed; demo used scripted files + one orchestrator session |