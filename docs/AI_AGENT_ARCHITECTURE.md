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

## Resource agent (Phase 16)

The backend builds the need lines (organizer entries, else the newest alive plan's equipment needs, else the request's
wishes), matches them to the active catalog, reads availability at the exact peak and prices every line
([ADR 0008](adr/0008-resource-agent-and-equipment-list.md)). The resource agent receives each need with its candidate
items as delimited data (no prices) and the quantity band, and chooses items with a short reason, caveats and an
optional substitution note. Its graph is collect needs, baseline quantities, suggest equipment, validate choices, submit
resources; it rejects its own answer when an item is not a candidate, an item repeats or a total is out of band, and the
API checks again and clamps. Runs have a `kind`; a resource run, a venue run and a planning run may be active together.
If the run fails, is rejected or hits its quota, the rule-based list stays. Fixtures in `ai-service/tests/fixtures/resource` are synthetic.

### Resource quantity ratios and match scoring (configuration)
`AiService:ResourceRatios` maps a need word to `{ perAttendee, min }` (defaults: chair/seat 1.0, table 0.1, microphone/mic
0.02 min 2, speaker 0.01 min 2, projector/screen/laptop/display/desk 0.01, light 0.04 min 4, banner 0.02 min 2). Override one
in configuration with `AiService__ResourceRatios__zorblax__PerAttendee=0.5` and `__Min=2`. A need word that has no ratio gets
the safe baseline of 1: the backend never scales up a quantity it has no rule for, and the organizer's typed quantity always
wins. Items are matched on whole words of the name and category (case, punctuation and plurals are ignored): all words
in name or category score 100, the need being the item's category 70, one word 40, otherwise 0 (never offered). Ties
break by stock, price, name, id, so the order is the same on every call. Labels with no usable word (symbols, emoji only)
are dropped, not guessed.

## Budget agent (Phase 17)

The backend computes the rule results and a closed list of candidate fixes (reduce quantity, trim to cap, add
contingency), each with its effect recomputed on a copy of the budget by the rule engine
([ADR 0009](adr/0009-ai-workflow-orchestration-and-budget-agent.md)). The agent receives them as delimited data and
returns an optional additive `budgetAdvice` section: one short explanation per failing rule, a ranking of fix ids with a
reason and trade-off, and risk notes. Graph: collect budget, explain rules, rank fixes, validate advice, submit advice;
it makes no model call when no rule fails. It cannot add a fix, number, cost, rule result or verdict; the agent and the
API both check this, and the API rebuilds everything numeric from its own computation. If the run fails or is
rejected, the rule-based check stays. The proposal contract stays frozen: `budgetAdvice` is optional and additive.
Fixtures in `ai-service/tests/fixtures/budget` are synthetic. Runs have kind `budget_check`; one may be active together
with the other kinds.
