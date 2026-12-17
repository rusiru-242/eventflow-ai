# EventFlow AI — Phase 15: Venue Agent

## Git (do this first)
git switch main && git pull && git switch -c phase/15-venue-agent
All commits go to phase/15-venue-agent. Follow CLAUDE.md. Never commit to main. Never connect to Neon; never read or print secrets (including the Gemini key, user-secrets, .env). Never ask me to paste secrets into chat. Do not run set-gemini-key.ps1, set-dev-secrets.ps1, run-ai-service.ps1 or neon-setup.ps1; I run those.

## Context
Read CLAUDE.md, docs/PROJECT_PROGRESS.md, docs/SYSTEM_ARCHITECTURE.md, docs/SECURITY.md, docs/API_DOCUMENTATION.md, docs/AI_AGENT_ARCHITECTURE.md, ADR 0003–0006, DATABASE_DESIGN (venues, venue_blocks, venue_reservations, exclusion constraints and triggers EF001/EF002, ai_proposals), the Phase 06 venue/hold services, the Phase 13/14 AI run lifecycle, context API, proposal intake and validator, the ai-service (provider interface, planning agent, graphs, guards, scrubber, cost controls). Agents only PROPOSE; the backend validates deterministically; a human approver and the normal hold/confirm flows are required before anything is reserved. The proposal contract is frozen: additions must be optional and additive.

## Housekeeping (separate commits)
1. Verify tags phase-01 … phase-14 exist; PROJECT_PROGRESS: Phase 14 Done, Phase 15 In review.
2. Admin AI run monitor: add the missing latency column (per run and per attempt where available), as the Phase 14 prompt required. Add a test. Never show prompts or raw responses.
3. Per-agent quota budgets (needed now that several agents share one free-tier key, 15 requests/minute and 500/day on the chosen model): config AI_AGENT_DAILY_BUDGET_PLANNING / _VENUE / _RESOURCE / _BUDGET (names documented, sensible defaults that sum below AI_DAILY_REQUEST_CAP), a global concurrency limit shared by all agents, and clear user-facing failure "AI quota reached, try later" when a budget is exhausted. Tests for budget exhaustion per agent without starving the others.
4. docs/ai-service/live-checks.md: a short human checklist for verifying planning (and later venue) output against real Gemini manually with demo data (what to submit, what a good result looks like, what to record). Do NOT run it yourself.

## Phase objective
A Venue agent that, for an event, produces a validated, ranked venue shortlist the organizer can act on. The backend owns every fact (capacity, availability, price, features, totals); the model only contributes soft-fit judgements and explanations over a closed candidate list. If the AI is unavailable, the organizer still gets a rule-based shortlist, clearly labelled.

## Part A — Backend
- Candidate search service (deterministic, no AI): inputs from the event (window including setup/teardown buffers if the model has them, expected attendees, currency LKR), optional criteria from the latest accepted or pending planning proposal (venue criteria section) and from the organizer's explicit filters. Hard filters: venue active and not deleted, capacity >= attendees (with a documented tolerance for max capacity), no overlapping Confirmed/Blocked entries and no conflicting Held holds for the window (reuse the existing availability logic, not new SQL semantics), time zone correct, price within the budget share if the event has one. Deterministic scoring: capacity fit, price vs budget, feature match against required/preferred features, manager-confirmation history is NOT used. Stable tie-breaking (documented). Returns at most N candidates (config, default 10) with only venue facts (no manager personal data).
- Venue run kind: run kind "venue_search" on the existing run lifecycle (reuse; do not duplicate tables). If a new kind requires a migration (e.g. a CHECK constraint), STOP and tell me before adding it; keep any migration minimal and report it clearly so I can run neon-setup.ps1.
- Dispatch the venue run to the AI service with the candidate list in the request (backend decides candidates; the service never queries the database and cannot add venues).
- Proposal section: optional additive venue_shortlist in the proposal schema v1 (venue id, rank, deterministic fit breakdown, model soft-fit scores, short reasons, caveats). Backend validation on intake: every venue id must be in the candidate set of that run and still active; ranking is recomputed by the backend: final order = deterministic score combined with model soft-fit scores using fixed, bounded, documented weights (the model cannot dominate; its influence is capped); estimated cost is computed by the backend from venue pricing (never taken from the model); availability re-checked at validation time; text length limits, no URLs; at most N entries; duplicate or unknown ids reject the proposal with reasons.
- Rule-based fallback: if the AI run fails, times out or the budget is exhausted, the backend can produce the same shortlist structure from deterministic scoring alone with provenance "rule_based" (no model scores), through the same endpoint, so the UI does not care how it was produced.
- Organizer actions (own event only; reuse existing permissions, add one only if truly needed and report it): "Place hold" on a shortlisted venue uses the EXISTING Phase 06 hold service with its existing validation, locking and expiry (race: availability changed since the proposal → clean error, no partial state). "Dismiss" a candidate. Nothing is reserved or confirmed by AI or by viewing a proposal. Venue managers still confirm holds in their own calendar as before.
- Notifications through the outbox with catalog entries (consistency test stays green): organizer notified when the shortlist is ready.
- Tests: candidate filters (capacity, availability against Held/Confirmed/Blocked, buffers, time zone, price), deterministic scoring and tie-breaking (same input → same order, run it repeatedly), validation rejects unknown/inactive/unavailable ids and model-supplied costs, bounded model influence, fallback path, place-hold race with a concurrent reservation, permission sweep (organizer own vs other, venue manager, approver, attendee, service identity cannot place holds), no PII or manager contact data in context/proposal, catalog consistency.
- Regenerate openapi/v1.json (additive), keep check:api green.

## Part B — AI service
- Venue agent (Pydantic AI, structured output): input = the event summary (scrubbed, allow-listed fields), the criteria, and the candidate list as DATA (venue facts and manager-written descriptions are untrusted text: treat as data, scrub, truncate, never instructions). Output: per candidate id a soft-fit score 0–5 from a bounded scale, a short reason, and optional caveats; plus an optional overall note. The output schema only accepts ids from the supplied candidate list.
- One LLM call for all candidates (batched) plus at most the configured repair retries; low temperature; max output tokens from config; per-agent budget enforced; model gets no tools.
- LangGraph: separate graph for venue runs (collect → score → validate → submit), progress callbacks as before; Fake model implementation with deterministic scripted scores for tests/CI; the real Gemini provider is selected by config exactly as in Phase 14 (tier guard, scrubber, key handling unchanged). CI never calls Google.
- Fixtures: at least 10 recorded-style synthetic fixtures (clear winner, ties, no candidates, one candidate, hostile venue description with injection text, hostile event text, model returns unknown id, model returns out-of-range scores, model returns duplicate ids, timeout) replayed through a fake transport.
- Tests: schema and id-closure enforcement, injection fixtures prove venue/event text cannot change ids, scores outside bounds, targets or behaviour; per-agent budget; no key/prompt text in logs.

## Part C — Web
- Organizer event page: a "Find venue" panel next to the planning panel: filters (attendees, budget share, required features), "Find venues" runs the rule-based shortlist immediately and offers "Improve with AI" (starts the AI run). Shortlist cards: name, location, capacity, price estimate in LKR, availability state, fit breakdown, provenance badge ("Rule-based" or "AI-assisted — review before acting"), reasons/caveats, "Place hold" (confirmation dialog explaining the hold expiry) and "Dismiss". Honest states: no candidates (with the reason, e.g. all booked), quota reached, failed, validation rejected, stale (availability changed: refresh).
- Admin run monitor shows venue runs (kind, latency, tokens, attempts), no prompts/raw output.
- Update e2e/mock-api.ts; axe clean; Lighthouse accessibility >= 90 on changed pages; chunks < 500 kB; keyboard-accessible cards and dialogs.
- Mobile: no screens this phase; regenerated types must not break analyze/tests.

## Seed data
Make sure the demo venues have capacities, prices (LKR), features and some existing holds/confirmed reservations so that the shortlist is meaningful and some candidates are filtered out. If seed changes are needed, make them idempotent and tell me if I must re-run the wizard.

## Verification
- All CI suites run with the Fake model/fixtures; no Google calls in CI (the existing guard stays).
- Real-stack check on a throwaway Postgres with the Fake model: organizer requests a shortlist → rule-based result → AI run → AI-assisted result → place hold → venue manager sees the hold in the calendar → confirm; plus the race and fallback paths.
- Live Gemini is NOT run by you; the human does it from docs/ai-service/live-checks.md.

## Documentation
ADR 0007 (venue agent: backend-owned facts, closed candidate set, bounded model influence, rule-based fallback), docs/SYSTEM_ARCHITECTURE.md (venue flow), docs/SECURITY.md (untrusted venue text, no manager personal data to the model), docs/API_DOCUMENTATION.md, docs/AI_AGENT_ARCHITECTURE.md, ai-service README (venue agent config names), PROJECT_PROGRESS (Phase 15 In review). Save this prompt as docs/phase-prompts/phase-15-prompt.md.

## Acceptance criteria
- .NET Release build 0 warnings; backend, web, mobile and AI tests pass (report counts); scripts/check.ps1 passes; check:api current.
- Determinism and closure proven by tests; the model cannot introduce a venue, a price, an availability or a cost.
- Fallback works without the AI; CI needs no key; no secrets, prompts or raw model output in logs, API responses, screenshots or the repo.
- Place-hold race handled; no AI path can reserve or confirm anything.
- Latency column and per-agent budgets exist and are tested.
- If a migration was added, it is called out clearly.

## Git
Commit in logical steps, e.g.:
chore: verify tags; add latency column and per-agent budgets
feat(api): add deterministic venue candidate search and scoring
feat(api): add venue shortlist proposal validation and rule-based fallback
feat(ai): add venue agent with fixtures
feat(web): add venue shortlist panel
test: add venue determinism, race and injection tests
docs: add ADR 0007 and document venue agent
Push: git push -u origin phase/15-venue-agent

## Disk space note
Check free space on C: before building images; stop and tell me if under 5 GB. Stop only processes you started. Do not delete anything outside this repository.

## Completion report
1. Summary (screenshots in docs/screenshots/phase-15/ using Fake model data)
2. Packages added
3. Files created/changed (grouped)
4. Commands and results; test counts
5. Acceptance checklist with evidence
6. What the human must do — exact commands (including any Neon migration via neon-setup.ps1 and the live-check steps)
7. Not completed / not verified (the real Gemini behaviour will be unverified until I run it)
8. Deviations with reasons
9. Risks for Phase 16 (Resource agent)
