# EventFlow AI — AI Agent Architecture

Agents only propose. Executing a proposal needs backend validation and human approval.

## Phase 13: foundation
- One LangGraph planning graph in `ai-service/app/graphs`: collect context → plan → check venue → check resources →
  check budget → assemble proposal. Only `plan` calls a model; the rest is plain code on the API's context.
- The model sits behind `app/llm` (`AI_PROVIDER=fake|gemini`). `fake` is deterministic demo output. `gemini` is a
  stub adapter that needs a key and a model name from configuration and has not been run against Google.
- No agent has tools or database access. Guardrails: input treated as data, structured output with limited retries,
  time, step and call budgets per run, a concurrency limit.
- Lifecycle and transport: [SYSTEM_ARCHITECTURE.md](SYSTEM_ARCHITECTURE.md), AI run lifecycle. Security:
  [SECURITY.md](SECURITY.md) §19 and [ADR 0005](adr/0005-ai-service-authentication.md). Running it:
  [ai-service/README.md](../ai-service/README.md).

## Later phases
| Phase | Adds |
|---|---|
| 14 | Planning and coordination agent with a real model |
| 15 | Venue scheduling agent |
| 16 | Resource allocation agent |
| 17 | Budget and compliance agent, multi-agent integration |
