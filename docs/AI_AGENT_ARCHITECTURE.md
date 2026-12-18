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
| 15 | Venue scheduling agent (done, see below) |
| 16 | Resource allocation agent |
| 17 | Budget and compliance agent, multi-agent integration |

## Planning agent (Phase 14)

The first real agent. Input: an allow-listed, scrubbed projection of the event, delimited as data. Output: a typed
`PlanDraft` (Pydantic, strict, cleaned text) with agenda, tasks, venue criteria, equipment needs, a budget outline,
assumptions and risks. The model has no tools and chooses no identifiers. `check_plan` re-checks the draft in the
service (repair retries feed the problems back to the model); the API validates it again with deterministic rules and
stores each result. Provider choice, tier guard, quotas and key handling: [ADR 0006](adr/0006-llm-provider-strategy.md).
Fixtures in `ai-service/tests/fixtures/planning` are synthetic, not recordings of Gemini.


## Venue agent (Phase 15)

The backend filters and scores venues deterministically (hard filters, then capacity 0-40, price 0-30, features 0-30,
stable tie-break; [ADR 0007](adr/0007-venue-agent-and-shortlist.md)). The venue agent is optional polish: it receives
the scrubbed event summary, the criteria and the candidate list as delimited data (venue descriptions are untrusted),
and answers once, in one batch, with a soft-fit score from 0 to 5, a short reason and caveats per candidate. It has no
tools, cannot name a venue that was not supplied and never states a price, availability or cost. Its own graph is
collect candidates, score venues, validate scores, submit shortlist; the Fake model gives scripted scores and CI never
calls Google. The API validates the result again, recomputes the ranking (the model can move a venue by at most 20 of
100 points) and rebuilds every fact from the live venue. If the run fails, is rejected or hits its quota, the
rule-based list stays. Fixtures in `ai-service/tests/fixtures/venue` are synthetic, not recordings of Gemini.
