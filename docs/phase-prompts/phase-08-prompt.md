# EventFlow AI — Phase 08: Budget & Approval Management

## Git (do this first)
git switch main && git pull && git switch -c phase/08-budget-approvals
All commits go to phase/08-budget-approvals. Follow CLAUDE.md. Never commit to main. Never connect to Neon; never read or print secrets.

## Context
Read CLAUDE.md, docs/PROJECT_PROGRESS.md, docs/DATABASE_DESIGN.md (§3.6 budget, §3.8 approvals, §5.4 approvals concurrency, §7 default budget rules and approval policies, Q1, Q10, Q13), ADR 0002/0003, docs/SYSTEM_ARCHITECTURE.md (global lock order, event lifecycle), and the Phase 05–07 code (EventStateMachine, EventStatusChanger, EventAccess, ReservationService, AllocationService, LockOrder, job framework, IdempotencyFilter, Outbox). Tables for budgets, budget items, expenses, budget rules, approval policies, requests and decisions already exist. Add a migration only if strictly needed and explain why (prefer none).

## Housekeeping from Phase 07
- Add a test proving the raised global rate limit (100000) applies ONLY to the integration test host and that the API's default configuration keeps its normal limits.
- Fix the confusing wording of Phase 07 deviation #8 wherever it was written in docs (it concerns venues, not equipment).

## Phase objective
Events have budgets checked by a configurable rule engine; approvals are routed by policy with quorum and separation of duties; the manual (non-AI) event path works end to end: Draft → submit → approval → Approved → managers confirm venue and equipment → Schedule (one transaction) → Published.

## 1. Money and rounding
All money uses decimal with currency (platform default LKR). Rounding must match PostgreSQL numeric round() (half away from zero): use MidpointRounding.AwayFromZero everywhere and unit-test it against the CHECK amount = round(quantity * unit_cost, 2).

## 2. Budgets (budgets.manage_own for the event owner, budgets.manage_any, budgets.read_any)
- POST /events/{id}/budget { totalLimit } (currency = platform default); one budget per event; GET /events/{id}/budget returns the budget, items, totals per category, expenses, variance (planned vs actual per category and overall) and the latest rule evaluation.
- Items: POST/PUT/DELETE /events/{id}/budget/items — category, description, quantity (numeric 12,2), unit_cost; amount computed server-side = round(quantity × unit_cost, 2). DELETE allowed only while the budget is Draft (never-delete rule applies once Locked — and the app role cannot delete budget items per Q4: implement "remove" as allowed only before lock, otherwise 409; confirm against the grants in scripts/sql and adjust behaviour, not the grants).
- Locked budget: no item changes (409 budget-locked). Expenses are still allowed (they are actuals).
- Resource cost suggestions (no migration): GET /events/{id}/budget/suggestions returns suggested lines computed from the event's active venue reservation price and each active allocation's current cost estimate (Phase 07 domain function). POST /events/{id}/budget/suggestions/accept { keys[] } creates Manual items with the unit_cost SNAPSHOT at that moment (so later rate changes do not alter the budget). Re-accepting the same source line updates it only while the budget is Draft.
- Expenses: POST /events/{id}/expenses { amount, incurredAt, description, budgetItemId? , receipt? (skip file upload — leave receipt_attachment_id null; uploads come later) } allowed when the event is Scheduled, Published or Completed; GET list with paging. Audited.
- If-Match/ETag on budget and item updates.

## 3. Budget rule engine (shared with the AI validator in Phase 16)
- A pure, deterministic RuleEngine (Domain or Application) that evaluates the active budget_rules against a budget snapshot and returns results { ruleCode, severity, passed, message, details }.
- Rule types: TotalWithinLimit, CategoryShareMax {category, maxPercent}, ItemAmountMax {maxPercentOfTotal}, ContingencyMin {category, minPercent}. Validate parameters per type on create/update (422 with field errors).
- Admin CRUD: GET/POST/PUT /budget-rules (budget_rules.manage; GET also budgets.read_any). Deactivate instead of delete.
- GET /events/{id}/budget/evaluation — runs the engine now.
- Table-driven unit tests for each rule type including boundaries (exactly at the limit, just above, empty budget, zero total).

## 4. Approval policies
- Condition DSL evaluator (pure, unit-tested): { "all"|"any": [ { field, op, value } ] } with ops eq, ne, gt, gte, lt, lte, in; fields: budget.total, budget.limit, budget.categoryTotals.<Category>, event.expectedAttendance, event.categorySlug, event.durationHours. Unknown field/op → validation error on save. {} = always.
- Admin CRUD: GET/POST/PUT /approval-policies (approval_policies.manage); deactivate instead of delete. First active match by sort_order wins; if none matches → 409 no-approval-policy (and log a warning).

## 5. Manual approval path (state machine additions — domain only, no migration)
- Add transitions: Draft → UnderReview (manual submit), ChangesRequested → UnderReview (manual resubmit), UnderReview → Rejected/ChangesRequested/Approved (already exist), Approved → Scheduled (manual schedule). Keep the AI path transitions intact for later phases. Update the Mermaid diagram.
- POST /events/{id}/submit-for-approval (events.update_own owner or events.update_any): preconditions — dates set; one active (Held or Confirmed) venue reservation covering the dates; budget exists with ≥ 1 item; no Blocking rule failures (409 listing them; Warnings allowed and recorded). In one transaction (lock order!): pick the ManualEvent policy, create approval_requests (copy required_role_id and min_approvals, policy_id), extend the venue and allocation holds to cover the review window (now + Approvals:ReviewHoldDuration, default 7 days, capped by the configured maximum), move the event to UnderReview, write outbox approval.requested, audit.
- One pending request per event (unique index already exists).

## 6. Decisions
- GET /approvals?status=Pending|...&mine=true (approvals.decide_assigned): requests whose required role the caller holds, EXCLUDING events the caller organizes; paging; includes event summary.
- GET /approvals/{id}: request, decisions, event summary, budget summary with current rule evaluation, reservation and allocations.
- POST /approvals/{id}/decisions { decision: Approve|Reject|RequestChanges, comment } (approvals.decide_assigned, caller must hold required_role_id) — or with override: true (approvals.override; comment required; is_override = true). In one transaction: lock the request row (FOR UPDATE); must be Pending; caller is NOT the event organizer — this binds everyone including SystemAdministrator and overrides (Q10); insert decision (unique per approver); Reject → request Rejected, event Rejected, release reservation and allocations; RequestChanges → request ChangesRequested, event ChangesRequested (holds stay until they expire or are extended); Approve → if approvals ≥ min_approvals (override counts as completing it) → request Approved, event Approved. Outbox approval.decided; audit.
- Resubmission after ChangesRequested creates a NEW approval request (history kept).

## 7. Schedule (manual execution)
POST /events/{id}/schedule (owner events.update_own, or events.update_any): event Approved; the venue reservation is Confirmed (by a VenueManager) and every active allocation is Confirmed (by a ResourceManager) — otherwise 409 listing the pending confirmations; budget exists and has no Blocking failures. In ONE transaction following the global lock order: re-check all of the above, lock the budget (status Locked, locked_by/at), move the event Approved → Scheduled, outbox event.scheduled, audit. Idempotent if called twice (second call 409 invalid-state or returns the same result — choose and document). Publishing remains the existing Scheduled → Published transition.

## 8. Reminders job
ApprovalReminderJob (job framework, disabled in Development by default): for Pending requests older than Approvals:ReminderAfter (default 24 h) write outbox approval.reminder once per request per interval (no duplicates; record the last reminder in the outbox payload or a query over existing messages — no migration).

## 9. Frontend (types and hooks only — no new pages)
Regenerate openapi/v1.json and schema.d.ts; typed hooks for budgets, items, suggestions, expenses, evaluation, rules, policies, approvals inbox/detail/decisions, submit-for-approval and schedule, with MSW tests.

## 10. Tests
Integration (Testcontainers):
1. Budget CRUD, server-side amount rounding matches PostgreSQL, locked budget blocks item changes, expenses allowed after scheduling.
2. Suggestions snapshot: accept → change venue/equipment rates → budget unchanged.
3. Rule engine end to end: Blocking failure prevents submission; Warning allowed and visible.
4. Policy selection: High-value (> LKR 1,000,000, 2 approvals) vs Standard vs ManualEvent; no matching policy → 409.
5. Full manual path happy path: create event → reservation hold → allocation hold → budget + accepted suggestions → submit → approve (quorum where required, using approver and approver2) → VenueManager confirms reservation → ResourceManager confirms allocations → schedule → publish → an attendee registers. Assert every state, history row, audit row and outbox message.
6. Self-approval forbidden for everyone including SystemAdministrator and override.
7. Reject releases holds; RequestChanges keeps holds; resubmission creates a new request.
8. Concurrency: two approvers deciding the same min_approvals=1 request in parallel → exactly one decision closes it and the other gets 409; quorum 2 with parallel approvals closes exactly once; double vote by the same approver rejected (loop 10 times).
9. Schedule refuses with pending confirmations; schedule is atomic (inject a failure after locking the budget and assert nothing changed).
10. Reminder job: one reminder per interval, two instances do not duplicate.
11. Rate-limit housekeeping test.
12. Permission sweep for every new endpoint × 6 roles.
Unit: rounding, each rule type, DSL evaluator (all ops, any/all, unknown fields), state machine additions (exhaustive table still passes).

## 11. Documentation
- docs/API_DOCUMENTATION.md: new endpoints, errors, examples.
- docs/SYSTEM_ARCHITECTURE.md: manual approval path sequence diagram (Mermaid) and the updated state diagram.
- docs/SECURITY.md: separation of duties, override auditing.
- backend/src/EventFlow.Api/requests/approvals.http and budgets.http.
- docs/PROJECT_PROGRESS.md: Phase 07 → Done, Phase 08 → In review.
- Save this prompt as docs/phase-prompts/phase-08-prompt.md.

## Acceptance criteria
- Release build 0 warnings; all unit and integration tests pass (report counts); scripts/check.ps1 passes for all four apps; check:api up to date.
- The full manual path test (test 5) passes and proves venue, resources and budget are consistent after one scheduling transaction.
- Concurrency tests pass in repeated loops. Every new endpoint has permission tests. No secrets; nothing sensitive in logs.

## Git
Commit in logical steps on phase/08-budget-approvals, e.g.:
test(config): prove raised rate limit is test-host only
feat(budgets): add budgets, items, suggestions and expenses
feat(budgets): add configurable budget rule engine
feat(approvals): add approval policies and condition evaluator
feat(approvals): add manual submission, decisions and quorum
feat(events): add manual scheduling transaction
feat(jobs): add approval reminder job
feat(web): regenerate API types and add budget/approval hooks
test: add budget, approval, end-to-end manual path tests
docs: document budgets, approvals and manual event path
Push: git push -u origin phase/08-budget-approvals

## Completion report
1. Summary
2. Packages added
3. Files created/changed (grouped)
4. Commands and results; test counts per suite
5. Acceptance checklist with evidence
6. What the human must do — exact commands
7. Not completed / not verified
8. Deviations with reasons
9. Risks for Phase 09
