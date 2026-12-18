# EventFlow AI — Phase 16: Resource Agent

## Git (do this first)
git switch main && git pull && git switch -c phase/16-resource-agent
All commits go to phase/16-resource-agent. Follow CLAUDE.md. Never commit to main. Never connect to Neon; never read or print secrets (including the Gemini key, user-secrets, .env). Never ask me to paste secrets into chat. Do not run set-gemini-key.ps1, set-dev-secrets.ps1, run-ai-service.ps1 or neon-setup.ps1; I run those.

## Context
Read CLAUDE.md, docs/PROJECT_PROGRESS.md, docs/SYSTEM_ARCHITECTURE.md, docs/SECURITY.md, docs/API_DOCUMENTATION.md, docs/AI_AGENT_ARCHITECTURE.md, ADR 0003–0007, DATABASE_DESIGN (equipment, categories, allocations, stock movements, ai_workflows/steps/proposals, lock order), the Phase 07 availability (exact-peak) and allocation services, and the Phase 13–15 AI code (run lifecycle, context API, proposal intake/validator, venue agent and shortlist as the pattern to follow, ai-service guards, per-agent budgets). Agents only PROPOSE; the backend validates deterministically; a human places allocation holds and a resource manager confirms. The proposal contract is frozen: additions optional and additive.

## Housekeeping (separate commits)
1. Verify tags phase-01 … phase-15; PROJECT_PROGRESS: Phase 15 Done, Phase 16 In review.
2. Run kind becomes a real column. Add migration 7: a `kind` column on the AI workflow/run table (planning | venue_search | resource_search), backfilled from the existing step-row convention in the same migration, NOT NULL with a CHECK constraint, grants consistent with existing rules, expand-style (no data loss, reversible). Replace the step-row hack and the run-list join. Replace the "one active run per event" rule with "one active run per (event, kind)": a venue run and a resource run may run side by side; two runs of the same kind may not; a new run never cancels another kind. Update DATABASE_DESIGN.md (table/column notes, migration list) and db/migrations.sql. Tell me clearly that migration 7 exists so I run neon-setup.ps1.
3. Admin run monitor: run Lighthouse accessibility on it and fix issues (≥ 90). Real-stack venue spec: make the venue-manager step go through the venue-manager UI (calendar confirm) instead of the API.
4. Extend docs/ai-service/live-checks.md with a resource-run section. Do NOT run live checks yourself.

## Phase objective
A Resource agent that, for an event, proposes which equipment to request, in what quantities, validated against real availability. The backend owns every fact (catalog, stock, exact-peak availability, shortages, costs); the model only maps free-text needs onto a closed catalog and suggests bounded quantities with reasons. If the AI is unavailable, the organizer still gets a rule-based proposal, clearly labelled.

## Part A — Backend
- Needs input (deterministic): from the latest accepted or pending planning proposal's "equipment needs" section (categories + rough quantities, free text), the event window (with setup/teardown widening as in Phase 15), expected attendees, and optional organizer-entered needs. Normalise into structured need lines.
- Catalog candidates (deterministic, no AI): for each need, candidate equipment items from the closed catalog by category/feature match; per item exact-peak available quantity for the window (reuse Phase 07 availability, do not reimplement), unit price in LKR, whether serialized, shortage indicator. Cap candidates per need and in total (config). Return catalog facts only; no PII.
- Resource run kind "resource_search" on the existing lifecycle (now with the real kind column). The request to the AI service carries the need lines and the candidate catalog; the service cannot query the database or add items.
- Proposal section: optional additive `resourceProposal` in schema v1: per need line, zero or more chosen items with quantity, rank, short reason, caveats, substitution notes. Backend validation on intake: every item id must be in the candidate set for that run and active; quantity integer ≥ 1 and ≤ bounded maximum (documented) and flagged (not rejected) when above current exact-peak availability so shortages are explicit; costs and totals computed by the backend from catalog prices, never taken from the model; duplicate/unknown ids or model-supplied costs reject the proposal with reasons; text limits, no URLs; model influence on quantities is advisory: the backend computes a deterministic baseline quantity per need (rules documented, e.g. per-attendee ratios by category from config) and clamps model suggestions to a documented band around it.
- Rule-based fallback: same output structure from deterministic baselines only, provenance "rule_based", produced if the AI run fails, times out, or the resource budget is exhausted.
- Organizer actions (own event only; reuse existing permissions, add one only if truly needed and report it): "Request allocation" for a proposed line uses the EXISTING Phase 07 allocation/hold service with its validation, lock order (event row → venue → equipment rows ascending id) and expiry; availability changed since the proposal → clean error, no partial state; a multi-line "request all" applies each line independently and reports per-line outcomes (never one big atomic AI-driven action). "Dismiss" per line. Nothing is allocated, confirmed or checked out by AI or by viewing a proposal. Resource managers confirm in their own screens.
- Notifications via the outbox with catalog entries (consistency test stays green): organizer notified when the resource proposal is ready. Existing shortage notifications are unchanged.
- Tests: need-line normalisation, candidate selection, exact-peak availability against overlapping allocations/holds, serialized vs quantity items, baseline quantities and clamping, validation rejects unknown/inactive ids and model-supplied costs, shortage flagging, fallback path, request-allocation race with a concurrent allocation, per-line outcomes, permission sweep (organizer own vs other, resource manager, approver, attendee, service identity cannot allocate), concurrent runs of different kinds on one event, migration 7 on a fresh Testcontainers DB and on a DB with existing runs (backfill correctness), catalog/router consistency.
- Regenerate openapi/v1.json (additive), keep check:api green.

## Part B — AI service
- Resource agent (Pydantic AI, structured output): input = need lines (scrubbed, allow-listed) and the candidate catalog as DATA (equipment names/descriptions are manager-written untrusted text: scrub, truncate, never instructions). Output per need line: chosen candidate ids from the supplied list with suggested quantities, reasons, caveats; schema accepts only supplied ids, quantity bounds enforced.
- One batched LLM call per run plus configured repair retries; low temperature; per-agent budget (AI_AGENT_DAILY_BUDGET_RESOURCE) enforced and tested; model gets no tools.
- LangGraph: separate graph for resource runs (collect → baseline → suggest → validate → submit) with progress callbacks; Fake model with scripted deterministic outputs for CI; real Gemini via the existing provider config; CI never calls Google.
- Fixtures (>= 12 synthetic): clear match, no candidates, shortage, serialized item, substitution, hostile equipment description with injection text, hostile need text, unknown id, out-of-band quantity, duplicate ids, negative/huge quantity, timeout.
- Tests: closure and bounds, injection fixtures, per-agent budget, no key/prompt text in logs.

## Part C — Web
- Organizer event page: a "Find equipment" tab beside "Find venue" and AI planning. "Build list" shows the rule-based proposal immediately; "Improve with AI" starts the AI run. Per need line: chosen items, quantity (editable by the organizer before requesting), availability indicator at peak, shortage warning, LKR line total and grand total (backend-computed), provenance badge ("Rule-based" or "AI-assisted — review before acting"), reasons/caveats, "Request allocation" with a confirmation dialog (explains hold expiry), "Request all" with per-line results, "Dismiss". Honest states: no candidates, shortage, quota reached, failed, stale (availability changed, refresh).
- Admin run monitor lists resource runs with kind/latency/tokens/attempts; no prompts/raw output.
- Update e2e/mock-api.ts; axe clean; Lighthouse accessibility ≥ 90 on changed pages; chunks < 500 kB; keyboard accessible.
- Mobile: no screens; regenerated types must not break analyze/tests.

## Seed data
Ensure demo equipment has categories, quantities, LKR prices, serialized and non-serialized items, and overlapping demo allocations so shortages and filtering are visible. Idempotent; tell me if I must re-run the wizard.

## Verification
- CI suites with Fake model/fixtures only; no Google calls.
- Real-stack check on a throwaway Postgres with the Fake model: planning proposal with equipment needs → rule-based list → AI-assisted → request allocation (one line succeeds, one hits a race/shortage and reports cleanly) → resource manager confirms through the UI; a venue run and a resource run active at the same time on one event; fallback with the AI service stopped.
- Live Gemini is run by the human only.

## Documentation
ADR 0008 (resource agent: closed catalog, backend baselines and clamping, per-line human actions, kind column and per-kind active-run rule), docs/SYSTEM_ARCHITECTURE.md, docs/SECURITY.md, docs/API_DOCUMENTATION.md, docs/DATABASE_DESIGN.md, docs/AI_AGENT_ARCHITECTURE.md, ai-service README, PROJECT_PROGRESS (Phase 16 In review). Save this prompt as docs/phase-prompts/phase-16-prompt.md.

## Acceptance criteria
- .NET Release build 0 warnings; backend, web, mobile and AI tests pass (report counts); scripts/check.ps1 passes; check:api current.
- Closure, bounds and determinism proven by tests; the model cannot introduce an item, a price, an availability or a cost.
- Migration 7 backfills correctly, is covered by tests, and is called out clearly.
- Venue and resource runs can be active together; same-kind duplicates are rejected; no run cancels another kind.
- Fallback works without AI; CI needs no key; no secrets, prompts or raw model output anywhere.
- Allocation race handled; no AI path can allocate, confirm, check out or release anything.

## Git
Commit in logical steps, e.g.:
chore: verify tags and fix admin monitor accessibility
feat(db): add run kind column and per-kind active run rule (migration 7)
feat(api): add resource candidate search, baselines and proposal validation
feat(ai): add resource agent with fixtures
feat(web): add find equipment tab
test: add resource determinism, race and concurrency tests
docs: add ADR 0008 and document resource agent
Push: git push -u origin phase/16-resource-agent

## Disk space note
Check free space on C: before building images; stop and tell me if under 5 GB. Stop only processes you started. Do not delete anything outside this repository.

## Completion report
1. Summary (screenshots in docs/screenshots/phase-16/ using Fake model data)
2. Packages added
3. Files created/changed (grouped)
4. Commands and results; test counts
5. Acceptance checklist with evidence
6. What the human must do — exact commands (migration 7 via neon-setup.ps1, live-check steps)
7. Not completed / not verified (real Gemini behaviour stays unverified until I run it)
8. Deviations with reasons
9. Risks for Phase 17 (Budget & Compliance agent and AI workflow orchestration)
