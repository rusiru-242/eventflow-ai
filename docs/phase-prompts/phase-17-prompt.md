# EventFlow AI — Phase 17: Budget & Compliance Agent and AI Workflow Orchestration

## Git (do this first)
git switch main && git pull && git switch -c phase/17-orchestration
All commits go to phase/17-orchestration. Follow CLAUDE.md. Never commit to main. Never connect to Neon; never read or print secrets (including the Gemini key, user-secrets, .env). Never ask me to paste secrets into chat. Do not run set-gemini-key.ps1, set-dev-secrets.ps1, run-ai-service.ps1 or neon-setup.ps1; I run those. Never kill processes you did not start. Do not stop after a first piece: complete the WHOLE scope below, including the real-stack verification, screenshots, Lighthouse and the full re-run of every suite, before giving the final report. Stop early only if blocked by something that needs me.

## Context
Read CLAUDE.md, docs/PROJECT_PROGRESS.md, docs/SYSTEM_ARCHITECTURE.md, docs/SECURITY.md, docs/API_DOCUMENTATION.md, docs/AI_AGENT_ARCHITECTURE.md, docs/ai-service/live-checks.md, ADR 0003–0008, DATABASE_DESIGN (budgets, budget rules, rule evaluations, approval policies, ai_workflows/steps/proposals, event state machine with its AI-path transitions), the Phase 08 rule engine and approval flow, and the Phase 13–16 AI code (run lifecycle with run kinds, planning/venue/resource agents, proposal intake and validators, per-agent budgets, per-kind active-run rule, fallbacks, guards). Agents only PROPOSE; the backend validates deterministically; a human approver is required before any execution. The proposal contract is frozen: additions optional and additive.

## Housekeeping (separate commits)
1. Verify tags phase-01 … phase-16; PROJECT_PROGRESS: Phase 16 Done, Phase 17 In review.
2. Quantity ratios and match scoring (Phase 16 risks): make the per-category ratios configurable and documented, and add a test that unusual item names fall back to a safe, explainable result rather than an odd ranking.
3. Verify the real-API specs can run repeatedly: add a documented reset step or per-run fresh database helper so holds from earlier runs do not break the next run, and handle the login rate limit gracefully in the helpers.

## Phase objective
(a) A Budget & Compliance agent that, for an event, explains the deterministic budget and rule evaluation in plain language and proposes ways to fix violations or reduce risk; the backend rule engine remains the ONLY authority on compliance. (b) An orchestrator that runs the four agents as one traceable AI workflow with human checkpoints, ending in a clear "AI-assisted package" that the organizer can submit through the existing approval flow, with full provenance visible to approvers. No AI path executes, approves, reserves, allocates or publishes anything.

## Part A — Budget & Compliance agent
- Inputs (deterministic, from the backend): the event's current budget (lines, totals, limit, currency LKR), the CURRENT rule evaluation results from the Phase 08 engine (per rule: pass/fail/warn, parameters, amounts), the accepted/pending planning, venue and resource proposals with their backend-computed costs, and the active approval policy outcome (e.g. whether the high-value threshold LKR 1,000,000 applies and how many approvals would be needed).
- Candidate fixes (deterministic, no AI): the backend generates a closed list of candidate adjustments (e.g. reduce a quantity within the Phase 16 band, choose a cheaper alternative from the shortlists, shift a line within allowed categories), each with its backend-computed effect on totals and on each rule result (re-evaluate the rules on a copy; never mutate real data). The model never invents numbers.
- Agent (Pydantic AI, structured output): given the evaluation, the candidate fixes (closed ids) and context as DATA, it returns a plain-language explanation per failing/warning rule, an ordered recommendation of candidate-fix ids with reasons and trade-offs, and risk notes. Output schema accepts only supplied ids; text limits; no URLs; one batched call plus configured repair retries; low temperature; per-agent budget AI_AGENT_DAILY_BUDGET_BUDGET enforced; no tools.
- Backend validation on intake: ids closed over the supplied set, no model-supplied numbers accepted, all effects recomputed by the backend, explanation text length-limited and stripped of URLs. Additive optional proposal section (e.g. budgetAdvice).
- Rule-based fallback: explanations from deterministic templates per rule type and recommendations ordered by the deterministic effect on the rule outcome, provenance "rule_based", produced when the AI run fails, times out or its budget is exhausted.
- Organizer actions (own event only; reuse existing permissions): "Apply this fix" performs the adjustment through the EXISTING budget/allocation services with their validation (the organizer's explicit, audited action, per line); failure is reported cleanly with no partial state. The agent can never edit a budget, change a rule, waive a rule, or lower an approval requirement. Rule violations that block submission still block it.
- Run kind "budget_check" on the existing lifecycle (add to the kind CHECK constraint via migration 8 ONLY if the constraint requires it; keep it minimal and tell me clearly).

## Part B — Orchestrator (deterministic, no LLM in control)
- A backend orchestrator drives an "AI workflow": ordered stages planning → (venue_search and resource_search, independent, may run concurrently under the per-kind rule) → budget_check, using the existing runs. The orchestrator is plain code/state machine: the LLM never decides what runs next.
- Human checkpoints: after planning the organizer reviews and accepts/rejects the plan (existing action) before dependent stages use it; venue and resource stages use the accepted plan (or the organizer's explicit inputs); budget_check runs on the current actual state of the event after the organizer has requested holds/allocations. The organizer can run any stage individually (as today) or use a guided "AI-assisted setup" flow that proposes the next stage; nothing proceeds past a checkpoint without the organizer's action.
- Workflow record: reuse ai_workflows/steps to represent the whole workflow and its stages with status, timings, provenance (rule_based vs ai_assisted per stage), attempts, sanitised errors, and links to proposals; cancel-all cancels active stages without touching human-created holds or allocations. Partial failures are normal: a failed stage leaves its rule-based result available and does not block the others. If a schema change is unavoidable, STOP and ask before adding migration 8; keep it minimal.
- Quota: one full guided setup uses at most about four LLM runs; enforce a per-event daily cap on AI runs (configurable) so one event cannot consume the shared key's daily quota; clear "AI quota reached, try later" messaging; the rule-based path always remains available.
- Event state: read the event state machine and its AI-path transitions. Use the minimum necessary, only where a transition has a clear meaning and every transition is audited; do not change statuses merely because an AI run exists (Phase 13 decision stays). Submission for approval remains the existing organizer action with the existing validations.
- Approver visibility: the approval detail page shows an "AI assistance" panel when any AI-assisted or rule-based AI stage contributed: which stages ran, provenance badges, which proposals the organizer accepted or applied (with times), the compliance explanation, and clearly that the deterministic rule results are the authoritative ones. Approvers' decision flow and quorum are unchanged. AI provenance is part of the audit trail.
- Notifications via the outbox with catalog entries (consistency test green): organizer when a stage is ready or failed; approvers only through the normal submission path.

## Part C — AI service
- Budget agent module, graph (collect → explain → rank → validate → submit), Fake model with scripted deterministic outputs for CI, real Gemini via existing config; guards unchanged (tier guard, scrubber, key handling, cost controls); CI never calls Google.
- Fixtures (>= 12 synthetic): all rules pass, one failing rule, several failing rules, conflicting fixes, no candidate fix, hostile budget line text with injection, hostile event text, unknown fix id, model-supplied number, duplicate ids, timeout, high-value policy scenario.
- Tests: closure, no numbers from the model, injection fixtures, per-agent budget, no key/prompt text in logs.

## Part D — Web
- Organizer event page: a "Budget check" tab (rule-by-rule status from the backend, plain-language explanations with provenance badge, candidate fixes with computed effects, "Apply fix" with confirmation and per-fix outcome, "Improve with AI" button) and an "AI-assisted setup" guided panel showing the stages as a timeline with status, provenance, checkpoints, cancel-all, and honest partial-failure states. Everything keyboard accessible; loading/empty/error/quota states.
- Approval detail (approver): the "AI assistance" panel described above.
- Admin: the run monitor gets a workflow view (stages timeline per workflow, kinds, latency, tokens, attempts, sanitised errors); no prompts or raw output anywhere.
- Update e2e/mock-api.ts; axe clean; Lighthouse accessibility >= 90 on every new/changed page (report scores); chunks < 500 kB.
- Mobile: no screens; regenerated types must not break analyze/tests.

## Tests
- Backend: orchestrator state machine (stage ordering, checkpoints, concurrency of independent stages, partial failure, cancel-all leaves human actions intact, per-event daily cap), budget candidate-fix generation and effect recomputation on a copy, validation rejects unknown ids and model numbers, fallback, "Apply fix" race and rollback cleanliness, permission sweep (organizer own vs other, approver read-only on the panel, venue/resource manager, attendee, service identity cannot apply fixes or submit), audit of every human action, provenance shown to approvers, catalog/router consistency, migration 8 (if any) on fresh and populated databases.
- AI service: as above.
- Web unit + Playwright (mock) for each screen's states; real-stack check below.

## Real-stack verification (throwaway Postgres, Fake model; create and remove only your own container)
Organizer runs guided setup: planning → accept → venue and resource stages together → place hold and request allocations → budget_check with at least one failing rule → apply a fix → rule passes → submit for approval → approver sees the AI assistance panel and approves (and a second approver if the high-value policy applies) → venue manager and resource manager confirm through their UIs → organizer schedules/publishes. Also: fallback with the AI service stopped, cancel-all, quota-reached message. Take screenshots into docs/screenshots/phase-17/ (budget check, guided timeline, partial failure, approver AI panel, admin workflow view). Live Gemini is run by the human only.

## Documentation
ADR 0009 (orchestrator is deterministic code; checkpoints; backend is the only compliance authority; budget agent explains and ranks closed fixes; provenance in the audit trail), docs/SYSTEM_ARCHITECTURE.md (workflow sequence), docs/SECURITY.md (untrusted budget text, no authority for AI over rules), docs/API_DOCUMENTATION.md, docs/DATABASE_DESIGN.md if changed, docs/AI_AGENT_ARCHITECTURE.md, ai-service README, docs/ai-service/live-checks.md (budget agent and the guided workflow sections), PROJECT_PROGRESS (Phase 17 In review). Save this prompt as docs/phase-prompts/phase-17-prompt.md.

## Acceptance criteria
- .NET Release build 0 warnings; ALL backend (unit + integration, full), web, mobile and AI suites pass (report counts); scripts/check.ps1 including the frontend target passes; check:api current.
- The model cannot introduce a fix, a number, a rule result or a compliance verdict; the backend rule engine alone decides; no AI path can edit, apply, approve, submit, reserve, allocate or publish.
- The full manual-plus-AI path works in the real stack for all roles; fallbacks work without AI; CI needs no key; no secrets, prompts or raw model output anywhere.
- Per-event AI daily cap and per-agent budgets enforced and tested.
- Lighthouse accessibility >= 90 on all new pages (scores reported).
- Any migration is minimal, tested, and called out clearly.

## Git
Commit in logical steps, e.g.:
chore: verify tags, configurable ratios and repeatable real-api specs
feat(api): add budget candidate fixes and effect recomputation
feat(api): add budget check run kind, proposal validation and fallback
feat(api): add deterministic ai workflow orchestrator and per-event cap
feat(ai): add budget agent with fixtures
feat(web): add budget check tab, guided setup and approver ai panel
test: add orchestrator, fix-apply and provenance tests
docs: add ADR 0009 and document orchestration
Push: git push -u origin phase/17-orchestration

## Disk space note
Check free space on C: before building images; stop and tell me if under 5 GB. Do not delete anything outside this repository (your own scratch files and containers excepted).

## Completion report
1. Summary (screenshots in docs/screenshots/phase-17/)
2. Packages added
3. Files created/changed (grouped)
4. Commands and results; test counts (full suites)
5. Acceptance checklist with evidence
6. What the human must do — exact commands (any migration via neon-setup.ps1, live-check steps)
7. Not completed / not verified
8. Deviations with reasons
9. Risks for Phase 18 (Testing, security and performance)
