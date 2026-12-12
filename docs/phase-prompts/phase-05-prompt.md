# EventFlow AI — Phase 05: Event & Registration Management

## Git (do this first)
git switch main && git pull && git switch -c phase/05-events
All commits go to phase/05-events. Follow CLAUDE.md. Never commit to main. Never connect to Neon; never read or print secrets.

## Context
Read CLAUDE.md, docs/PROJECT_PROGRESS.md, docs/DATABASE_DESIGN.md (§3.2 events, §3.3 attendance, §5.3 ticket capacity and waitlist), docs/SECURITY.md, docs/UI_DESIGN_SYSTEM.md, and the Phase 03 auth code (permission constants, IResourceAuthorizer, ICurrentUserAccessor, audit service). The schema for events, event_categories, event_status_history, ticket_types, event_registrations, waitlist, tickets and check_ins already exists. Add a migration only if strictly needed and explain why.

Phase 04 follow-ups to handle in this phase:
- CLAUDE.md: correct the Cors:AllowedOrigins description (an array in appsettings is only overridden by indexed env vars such as Cors__AllowedOrigins__0; a comma-separated value is ignored).
- Keep frontend/e2e/mock-api.ts in sync with any endpoint the frontend calls (no pages call new endpoints in this phase, so only types/hooks are added).

## Phase objective
Events can be created, edited, moved through the state machine and published (manual path), and attendees can register, join a waitlist, receive signed QR tickets and be checked in — all with correct ownership checks and concurrency safety.

## 1. Shared API conventions (define once, use everywhere from now on)
- Paging: query page (≥1), pageSize (1–100, default 20); response envelope { items, page, pageSize, totalCount, totalPages }.
- Sorting: sort=field[:asc|desc] with an allow-list per endpoint.
- Times: always UTC ISO-8601 in the API; events also return their IANA time_zone. Reject non-UTC or offset-less input.
- Money: decimal with currency; never floats in JSON contracts (string or number with 2 decimals — choose, document, apply consistently).
- Errors: existing ProblemDetails mapping; add domain error types (e.g. invalid-transition, sold-out, sales-closed, already-registered, check-in-window-closed, duplicate-check-in, invalid-ticket).
- Idempotency: an Idempotency-Key header middleware/filter backed by the idempotency_keys table (design §3.9 #45): same key + same body → replay stored response; same key + different body → 422; in-flight → 409. Required on POST registrations and POST waitlist; optional elsewhere.
- Document all of this in docs/API_DOCUMENTATION.md "Conventions".

## 2. Event state machine (Domain)
- An EventStateMachine in Domain with the full transition table for ALL 13 statuses (as per the plan: Draft→Submitted|Cancelled; Submitted→Planning; Planning→ProposalReady|PlanningFailed; PlanningFailed→Planning|Draft; ProposalReady→UnderReview; UnderReview→Approved|ChangesRequested|Rejected; ChangesRequested→Submitted|Draft; Approved→Scheduled; Scheduled→Published|Cancelled; Published→Completed|Cancelled). Terminal: Completed, Cancelled, Rejected.
- Each transition declares: who may trigger it (Organizer-owner, Admin, System/workflow), and guards (e.g. Published requires starts_at/ends_at, at least one ticket type with sales window ending before ends_at, and visibility set; Completed requires now ≥ ends_at).
- Every transition: one EventStatusChanger service → updates the event (xmin), writes event_status_history and an audit entry, in one transaction. Illegal transitions → 409 invalid-transition.
- Exposed via API in THIS phase (manual path): Draft→Cancelled, Scheduled→Published, Scheduled→Cancelled, Published→Cancelled, Published→Completed. All other transitions exist in the domain but are only callable internally by later phases (approvals Phase 08, AI Phases 13–17). Document this clearly.
- Cancelling an event (any allowed source state) cancels all active registrations and tickets, clears the waitlist, writes outbox messages (type event.cancelled per affected attendee) for Phase 09 to deliver, all in one transaction.

## 3. Events, categories, ticket types
Permissions: use the seeded codes and IResourceAuthorizer for _own checks (organizer_id = current user); events.read_any / events.update_any for admins/approvers per §7.
- Categories: GET /event-categories (anonymous, active only); POST/PUT /event-categories (event_categories.manage).
- Events:
  - POST /events (events.create): title, description, category, time_zone, expected_attendance, visibility, optional starts_at/ends_at. Status Draft. Slug generated from title, unique among non-deleted events.
  - GET /events/mine (events.read_own) with paging/filter by status.
  - GET /events/{id} (owner via events.read_own, or events.read_any).
  - PUT /events/{id} (owner events.update_own or events.update_any): editable fields depend on status (Draft/ChangesRequested: everything; Scheduled/Published: description and visibility only; terminal: nothing). Optimistic concurrency via an ETag/If-Match header built from xmin → 412 on mismatch.
  - DELETE /events/{id}: soft delete, Draft only.
  - POST /events/{id}/transitions { to, reason } (permission per transition: events.publish_own / events.cancel_own / events.update_any).
  - GET /events/{id}/history (owner or read_any).
- Public:
  - GET /events/public (anonymous): Published + Public + not deleted; filters q (title/description, case-insensitive), category slug, from/to (date range overlap), sort by starts_at; paging.
  - GET /events/public/{slug} (anonymous): Published events by slug, including Private visibility (reachable by direct link, never listed). Include ticket types with remaining seats and sales window.
- Ticket types (owner or update_any), under /events/{id}/ticket-types: list, create, update, delete. Rules: editable in Draft/ChangesRequested/Approved/Scheduled; in Published only capacity increases and sales window extensions; capacity can never go below sold; delete only if sold = 0. Currency must equal the platform default (LKR) for now (Q1).

## 4. Registrations, waitlist, tickets
- POST /events/{id}/registrations { ticketTypeId } (registrations.create, Idempotency-Key required): event Published; sales window open; atomic seat claim per design §5.3 (UPDATE … SET sold = sold + 1 WHERE sold < capacity …); creates registration + ticket (random URL-safe code) in one transaction; duplicate active registration → 409 already-registered; sold out → 409 sold-out with a hint that the waitlist is available. Organizers may not register for their own events (409) — staff and attendees otherwise may.
- DELETE /registrations/{id} (owner via registrations.manage_own): allowed until the event starts; marks registration and ticket Cancelled, decrements sold, then promotes the next waitlist entry for that ticket type in the same transaction (creates their registration + ticket, sets promoted_at, writes outbox message registration.promoted). Writes outbox registration.cancelled.
- POST /events/{id}/waitlist { ticketTypeId } (registrations.create, Idempotency-Key required): only when sold out; position assigned under the ticket-type row lock; duplicate → 409.
- DELETE /waitlist/{id} (owner): hard delete (design D5), audited.
- GET /me/registrations, GET /me/tickets, GET /me/waitlist (registrations.manage_own) with paging.
- GET /events/{id}/attendees (attendees.read_own_events for the owner, attendees.read_any): paging, search by name/email, status filter. Never return other users' data to non-authorized callers.

## 5. QR tickets and check-in
- Configuration Qr:SigningKey (≥ 32 bytes); fail fast at startup if missing (no value printed). Extend scripts/dev/set-dev-secrets.ps1 to also generate Qr:SigningKey (idempotent, -Rotate supported). Tests generate their own key.
- GET /tickets/{id}/qr (ticket owner only): returns a compact signed payload string: version . ticketId . eventId . HMAC-SHA256(key, version|ticketId|eventId|code) in base64url. The ticket code itself is never placed in the QR. The client renders the QR image (no server-side image).
- POST /checkins/scan { payload, eventId } (checkin.perform_own_events for the event organizer, or checkin.perform_any): constant-time signature verification; ticket exists, Valid, belongs to eventId, registration Registered; check-in window = starts_at − 2 h to ends_at (configurable); inserts check_ins and sets ticket Used in one transaction; the unique index on check_ins.ticket_id guarantees one check-in; duplicate → 409 duplicate-check-in including the first check-in time. Return attendee display name and ticket type only (no email/phone). Audit every scan result (success and failure reason category, never the payload).
- VenueManager scoping (Q8) depends on venue reservations (Phase 06): for now checkin.perform_any applies to all events; leave a TODO referencing Phase 06 and a test documenting the current behaviour.

## 6. Frontend (types and hooks only — no new pages)
- Add openapi-typescript: npm run gen:api generates src/lib/api/schema.d.ts from the backend OpenAPI document (exported to a committed file backend/.../openapi/v1.json by a small build step or test). CI fails if the generated types are out of date.
- Typed TanStack Query hooks per feature folder (events, registrations, tickets, check-in) with query keys and invalidation rules. Zod schemas only where forms will need them later.
- Unit tests for the hooks with MSW (success + main error cases).

## 7. Tests
Integration (Testcontainers):
1. State machine: every allowed transition succeeds with history + audit rows; every disallowed one returns 409; Published guards enforced; transitions not exposed in this phase are rejected at the API.
2. Ownership: organizer A cannot read/edit/transition organizer B's event (403/404 — choose and document, apply consistently); admin can.
3. ETag/If-Match: stale update → 412.
4. Public listing returns only Published+Public; private Published event reachable by slug; drafts never visible anonymously.
5. Ticket type rules (capacity ≥ sold, Published restrictions, delete only when sold = 0).
6. Concurrency: 50 parallel registrations for 10 seats → exactly 10 registered, 40 sold-out; sold = 10; loop 10 times.
7. Duplicate registration → 409; re-register after cancel works.
8. Idempotency: same key + body replays the same response without a second registration; different body → 422.
9. Cancel registration promotes the next waitlist entry atomically (registration, ticket, promoted_at, outbox row); waitlist positions; parallel waitlist joins get unique positions.
10. Event cancellation cancels all registrations/tickets, clears the waitlist, writes outbox rows.
11. QR: valid payload checks in; tampered payload, wrong event, cancelled ticket, outside window → specific errors; 20 parallel scans of the same ticket → exactly 1 success.
12. Organizer cannot register for own event.
13. Attendee list access rules and no data leakage.
14. No ticket code, QR payload or signing key appears in logs or audit_logs.
Unit: state machine table (exhaustive), slug generation, QR signing/verification (constant-time), editable-field rules per status, paging/sort parsing.

## 8. Documentation
- docs/API_DOCUMENTATION.md: conventions + all new endpoints with examples and error types.
- docs/SYSTEM_ARCHITECTURE.md: event lifecycle with a Mermaid state diagram marking which transitions are exposed now vs later.
- docs/SECURITY.md: QR signing, check-in rules, idempotency.
- CLAUDE.md: the CORS note above; the paging/time/money conventions in one short list.
- backend/src/EventFlow.Api/requests/events.http with example calls (variables, no secrets).
- docs/PROJECT_PROGRESS.md: Phase 04 → Done (if not already), Phase 05 → In review.
- Save this prompt as docs/phase-prompts/phase-05-prompt.md.

## Acceptance criteria
- Release build 0 warnings; all unit and integration tests pass (report counts); scripts/check.ps1 passes; frontend gen:api is up to date.
- Concurrency tests pass in repeated loops.
- Every new endpoint has a permission/ownership test.
- No secrets in tracked files; nothing sensitive in logs (test).

## Git
Commit in logical steps on phase/05-events, e.g.:
feat(api): add paging, idempotency and shared API conventions
feat(events): add event state machine and status changer
feat(events): add events, categories and ticket types endpoints
feat(registrations): add registrations, waitlist and promotion
feat(tickets): add signed QR tickets and check-in
feat(web): add generated API types and event hooks
test: add event, registration and check-in tests
docs: document events, registrations and check-in
Push: git push -u origin phase/05-events

## Completion report
1. Summary
2. Packages added
3. Files created/changed (grouped)
4. Commands and results; test counts per suite
5. Acceptance checklist with evidence
6. What the human must do (e.g. re-run set-dev-secrets.ps1 for Qr:SigningKey) — exact commands
7. Not completed / not verified
8. Deviations with reasons
9. Risks for Phase 06
