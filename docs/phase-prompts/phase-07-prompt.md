# EventFlow AI — Phase 07: Equipment & Resource Management

## Git (do this first)
git switch main && git pull && git switch -c phase/07-resources
All commits go to phase/07-resources. Follow CLAUDE.md. Never commit to main. Never connect to Neon; never read or print secrets.

## Context
Read CLAUDE.md, docs/PROJECT_PROGRESS.md, docs/DATABASE_DESIGN.md (§3.5 equipment and resources, §5.2 equipment concurrency, Q6 serial numbers per item, Q14 exact peak), ADR 0002 and 0003, docs/API_DOCUMENTATION.md conventions, and the Phase 06 code: ReservationService, ReservationLedger, VenueAccess, the job framework (PostgresJobLock), EventStatusChanger (ends reservations on cancel/delete). Reuse these patterns. The equipment tables already exist; add a migration only if strictly needed and explain why.

## Housekeeping from Phase 06 (separate commits)
1. Neon compute: background jobs keep the Neon dev database awake and consume free compute hours. In appsettings.Development.json disable all recurring jobs by default (Jobs:<Name>:Enabled=false) and document how to enable one locally. Production/other environments keep their current defaults. Add a startup log line listing which jobs are enabled (names only).
2. Venue ownership: when a VenueManager (non-admin) creates a venue, set manager_id to that user automatically. Admin-created venues stay unassigned unless a manager is given. Update tests and docs.
3. PROJECT_PROGRESS: clarify that the outbox dispatcher and notifications basics belong to Phase 09 (Public Website & Attendee Portal includes the notifications module).

## Phase objective
Equipment stock is tracked; allocations never exceed available quantity for any moment in their time window; holds expire; movements are recorded; shortages are visible.

## 1. Lock order (critical — avoid deadlocks)
Use ONE global lock order for every write path that touches events, venues and equipment, and document it in SYSTEM_ARCHITECTURE.md and in code:
event row (FOR UPDATE) → venue advisory locks (ascending id) → equipment rows FOR UPDATE (ascending id) → inserted/updated rows.
Multi-item allocation requests lock all requested equipment rows in ascending id order in one statement. Any code that changes total_quantity or unit status takes the equipment row lock first. Add a test that runs a venue hold and multi-item allocations for the same event in parallel, repeatedly, without deadlock errors.

## 2. Equipment catalog (ResourceManager: equipment.manage; read: equipment.read)
- Categories: GET /equipment-categories (equipment.read); POST/PUT/DELETE (equipment.manage; delete only if unused → 409).
- Items: GET /equipment (paging; filters category, q on name/sku, active, serialized; sort), GET /equipment/{id}, POST, PUT (If-Match/ETag), DELETE (soft delete; 409 if Held/Confirmed allocations end in the future). SKU unique among non-deleted (generated suggestion allowed). daily_rate with currency = platform default (LKR). unit_of_measure.
- Serialized units: GET/POST /equipment/{id}/units, PUT /equipment-units/{id} (status changes: Available ↔ Maintenance, → Retired). Serial number unique per equipment item (Q6). For serialized items total_quantity is derived and kept equal to the count of non-Retired units, updated in the same transaction under the equipment row lock.
- Stock adjustments for non-serialized items: POST /equipment/{id}/stock-adjustments { delta, reason } (equipment.manage) under the row lock; total_quantity never below 0; audited. A reduction that makes existing allocations exceed capacity is allowed but immediately visible in the shortage report (and returned as a warning in the response).

## 3. Availability (exact peak, Q14)
- Capacity: non-serialized = total_quantity; serialized = count of units with status Available or InUse.
- Demand for a window = the PEAK concurrent quantity of Held (unexpired) and Confirmed allocations overlapping the window, computed with a sweep over range boundaries in SQL (not the conservative sum). Unit-test the algorithm in C# and integration-test the SQL against the same cases.
- GET /equipment/{id}/availability?from&to&qty (equipment.read): capacity, peak demand, available, fits (bool), and the busy intervals with quantities (no event titles for callers without allocations.read_any).
- GET /equipment/availability?from&to&items=id:qty,id:qty (equipment.read): batch check for the planner and later the AI resource agent.

## 4. Allocations (mirror the reservation lifecycle)
- POST /events/{eventId}/allocations { items: [{ equipmentId, quantity }], from, to } (events.update_own for the owner, or events.update_any; Idempotency-Key required): event in Draft, ChangesRequested, UnderReview or Approved and not deleted; if the event has dates the window must cover them; if the event has an active venue reservation the window must lie within it (422 otherwise); lock order as above; release expired allocation holds for those items first; check fits for EVERY item at the peak; all-or-nothing (one transaction); status Held with hold_expires_at = now + Resources:HoldDuration (default 72 h). Any shortfall → 409 insufficient-stock listing each item's requested, available and peak.
- POST /allocations/{id}/confirm (allocations.confirm): Held and unexpired → Confirmed (conditional update), confirmed_by/at.
- POST /allocations/{id}/release (event owner, events.update_any or allocations.confirm): → Released with reason.
- POST /allocations/{id}/extend-hold (allocations.confirm) up to a configured maximum.
- GET /events/{eventId}/allocations (owner or read_any); GET /allocations?equipmentId&from&to&status (allocations.read_any) for the resource manager calendar.
- Event cancel/delete releases its allocations in the same transaction (extend EventStatusChanger / EventService like reservations).
- Cost estimate in responses: daily_rate × days (event time zone, rounded up) × quantity, as decimal with currency (no storage column; Phase 08 turns it into budget lines). Pure Domain function, unit-tested.
- Outbox messages: allocation.held, allocation.confirmed, allocation.released, allocation.expired.
- Job: ReleaseExpiredAllocationHolds using the existing job framework (disabled in Development by default per housekeeping).

## 5. Movements (movements.record)
- POST /allocations/{id}/movements { type: CheckOut|Return|Damaged|Lost, quantity, equipmentUnitId?, notes } — immutable ledger (append-only trigger already exists).
- Rules: only for Confirmed allocations; serialized items require equipmentUnitId and quantity = 1; CheckOut requires the unit Available → sets InUse; Return requires InUse → Available; Damaged → unit Maintenance; Lost → unit Retired (recompute total_quantity). Non-serialized: checked-out quantity minus returned/damaged/lost can never exceed the allocated quantity or go negative; Lost reduces total_quantity under the row lock. A unit cannot be checked out to two allocations at once.
- GET /allocations/{id}/movements and a per-allocation summary (allocated, out, returned, damaged, lost, outstanding).

## 6. Shortage report
- GET /resources/shortages?from&to (allocations.read_any): for each equipment item and each time segment where peak demand of Held+Confirmed allocations exceeds current capacity, list the segment, capacity, demand, shortfall and affected allocations/events. Used by the admin dashboard later.

## 7. Frontend (types and hooks only — no new pages)
Regenerate openapi/v1.json and schema.d.ts; typed hooks for categories, equipment, units, availability (single and batch), allocations, movements and shortages with MSW tests.

## 8. Tests
Integration (Testcontainers):
1. Catalog CRUD, SKU uniqueness, serial numbers unique per item only, soft delete blocked by future allocations.
2. Exact peak: allocations [9–11) and [11–13) of 6 each with stock 10 → a new [10–12) request of 4 fits... design the cases so that the exact-peak result differs from the conservative sum and assert the exact answer; include touching windows and nested windows.
3. Concurrency: stock 10, 20 parallel single-unit holds for the same window → exactly 10 succeed (loop 10 times); multi-item requests in opposite item orders run in parallel without deadlock; venue hold + allocations in parallel for one event without deadlock (loop).
4. All-or-nothing: one item short → nothing allocated.
5. Window rules: must cover event dates; must lie within the active venue reservation.
6. Confirm/expired/extend/release; expiry job (two instances → each hold released once).
7. Event cancel/delete releases allocations.
8. Movements: serialized unit lifecycle; double checkout of a unit rejected; non-serialized quantity limits; Lost/retire recomputes stock; ledger immutable.
9. Stock reduction creates a shortage that the report shows with the right segment and affected events.
10. Permission sweep for every new endpoint × 6 roles; ResourceManager vs Organizer vs Approver read access per §7.
11. Housekeeping: jobs disabled in Development config; VenueManager-created venue is auto-assigned.
Unit: peak-demand sweep, cost estimate (days rounding in event time zone), movement state rules, lock-order helper.

## 9. Documentation
- docs/API_DOCUMENTATION.md: new endpoints, error types, examples.
- docs/SYSTEM_ARCHITECTURE.md: global lock order; allocation lifecycle (Mermaid); peak-demand algorithm.
- docs/SECURITY.md: who can see allocation details.
- backend/src/EventFlow.Api/requests/resources.http.
- docs/PROJECT_PROGRESS.md: Phase 06 → Done, Phase 07 → In review.
- Save this prompt as docs/phase-prompts/phase-07-prompt.md.

## Acceptance criteria
- Release build 0 warnings; all unit and integration tests pass (report counts); scripts/check.ps1 passes for all four apps; check:api up to date.
- Concurrency, deadlock and job tests pass in repeated loops.
- Exact-peak results proven by tests where the conservative sum would give a different answer.
- Every new endpoint has permission tests. No secrets in tracked files; nothing sensitive in logs.

## Git
Commit in logical steps on phase/07-resources, e.g.:
chore(config): disable recurring jobs in Development by default
fix(venues): auto-assign venue managers to venues they create
feat(equipment): add categories, items, units and stock adjustments
feat(resources): add exact-peak availability
feat(resources): add allocations with holds, confirmation and expiry
feat(resources): add movements ledger and shortage report
feat(web): regenerate API types and add resource hooks
test: add equipment, allocation, movement and deadlock tests
docs: document resources, lock order and peak-demand algorithm
Push: git push -u origin phase/07-resources

## Completion report
1. Summary
2. Packages added
3. Files created/changed (grouped)
4. Commands and results; test counts per suite
5. Acceptance checklist with evidence
6. What the human must do — exact commands
7. Not completed / not verified
8. Deviations with reasons
9. Risks for Phase 08
