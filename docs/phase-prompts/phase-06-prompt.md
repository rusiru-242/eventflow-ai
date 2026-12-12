# EventFlow AI — Phase 06: Venue & Scheduling Management

## Git (do this first)
git switch main && git pull && git switch -c phase/06-venues
All commits go to phase/06-venues. Follow CLAUDE.md. Never commit to main. Never connect to Neon; never read or print secrets.

## Context
Read CLAUDE.md, docs/PROJECT_PROGRESS.md, docs/DATABASE_DESIGN.md (§3.4 venues, §4.1–4.2 exclusion constraints and the block/reservation trigger, §5.1 venue concurrency, Q8 VenueManager scoping), docs/API_DOCUMENTATION.md (conventions from Phase 05), ADR 0002, and the Phase 05 code (EventAccess, EventStatusChanger, ProblemResults, IdempotencyFilter, EntityTags, CheckInService TODO(Phase 06)). The venue tables, exclusion constraints and the EF001/EF002 trigger already exist. Add a migration only if strictly needed and explain why.

## Housekeeping from Phase 05 (do first, separate commits)
1. Line endings: add .gitattributes (`* text=auto eol=lf`, plus binary rules for images/fonts and `*.ps1`/`*.cmd`/`*.bat` as appropriate for Windows — keep PowerShell scripts working in Windows PowerShell 5.1), set Prettier `endOfLine: "lf"`. Run `git add --renormalize .` and confirm the index diff is end-of-line only (expected: none, since the index is LF). Then, ONLY if `git status` is clean, refresh the working copy so files are checked out with LF (e.g. `git rm -r --cached . -q` followed by `git reset --hard`) and confirm `npm run lint` passes locally without workarounds. If the tree is not clean, stop and report instead.
2. ADR 0003: record the decision that application services live in Infrastructure next to the DbContext (Domain holds invariants and the state machine; Api endpoints stay thin), with the trade-offs. Update SYSTEM_ARCHITECTURE.md accordingly.
3. PROJECT_PROGRESS follow-ups: assign the outbox dispatcher to Phase 09 (Notifications); the idempotency cleanup job is done in this phase.

## Phase objective
Venues and their availability are managed; reservations can never overlap; holds expire automatically; Venue Managers act only on their own venues.

## 1. Background job infrastructure
- A small job framework (BackgroundService-based) for recurring jobs: configurable interval, structured logging, per-run metrics in logs, graceful shutdown, exceptions never crash the host.
- Safe with multiple API instances: each job takes a PostgreSQL advisory lock (pg_try_advisory_lock with a per-job key) or claims rows with FOR UPDATE SKIP LOCKED, so two instances never do the same work. Works through the Neon pooler (prefer transaction-scoped locks).
- Jobs can be disabled via configuration (Jobs:<Name>:Enabled) and are disabled automatically in the integration test host unless a test enables them.
- Jobs in this phase:
  a. ReleaseExpiredVenueHolds: Held reservations with hold_expires_at < now → Released (status history in audit), batch size configurable.
  b. CleanupIdempotencyKeys: delete expired idempotency_keys rows in batches.

## 2. Venues, features, blocks (Venue Manager scoping per Q8)
Scoping rule: a VenueManager with venues.manage may manage a venue only if venues.manager_id = current user OR manager_id is NULL (unassigned venues are manageable by any VenueManager); SystemAdministrator manages all. Only SystemAdministrator can assign/change manager_id. Implement this once in a VenueAccess service (like EventAccess) and use it everywhere.
- GET /venues (venues.read): paging, filters (city, minCapacity, feature codes, active), sort.
- GET /venues/{id} (venues.read): details, features, pricing.
- POST /venues, PUT /venues/{id} (venues.manage, scoped): name, slug (generated, unique among non-deleted), description, address, country (ISO-2), capacity, hourly_rate, daily_rate, currency (must be the platform default LKR for now), time_zone (IANA, validated), is_active, feature links with notes. If-Match/ETag on PUT.
- PUT /venues/{id}/manager (users.manage or SystemAdministrator only): assign/unassign a VenueManager (must hold the VenueManager role).
- DELETE /venues/{id} (venues.manage, scoped): soft delete; 409 if the venue has Held/Confirmed reservations ending in the future.
- GET/POST/PUT/DELETE /venue-features (venues.manage; only SystemAdministrator may delete a feature in use → 409 otherwise).
- Blocks: GET /venues/{id}/blocks?from&to, POST /venues/{id}/blocks { from, to, reason }, DELETE /venues/{id}/blocks/{blockId} (venues.manage, scoped). Overlapping blocks → 409 (23P01); block over an active reservation → 409 venue-block-conflict (EF002) with the conflicting reservation's time window (and event title only if the caller may see it).

## 3. Availability and pricing
- Pricing (Domain, pure function, unit-tested): for a window of H hours (rounded up to the next full hour) and D calendar days in the venue's time zone (rounded up), price = hourly_rate × H, or daily_rate × D if daily_rate is set and cheaper. Always numeric/decimal; never floats.
- GET /venues/search?from&to&minCapacity&features=CODE,CODE&city (venues.read): venues that are active, not deleted, capacity ≥ minCapacity, have all features, and have NO Held/Confirmed reservation and NO block overlapping [from, to). Return a price estimate per venue. Half-open ranges: back-to-back windows are available. Paging.
- GET /venues/{id}/availability?from&to (venues.read): busy intervals (blocks and Held/Confirmed reservations) within the window, max window 92 days. For callers who cannot manage the venue, return only the intervals and their kind (blocked/reserved) — no event titles, organizers or reasons (privacy).

## 4. Reservations
Lifecycle per design §5.1: Held (with hold_expires_at) → Confirmed (by a VenueManager), or → Released (expiry, organizer release, or later proposal rejection), or → Cancelled.
- POST /events/{eventId}/reservations { venueId, from, to } (events.update_own for the owner, or events.update_any; Idempotency-Key required): event must be in Draft, ChangesRequested, UnderReview or Approved and not deleted; venue active and capacity ≥ event expected_attendance (409 capacity-too-small otherwise); if the event has dates, [from, to) must cover them; at most one Held/Confirmed reservation per event (409); price computed and stored with currency; hold_expires_at = now + Venues:HoldDuration (default 72 h, configurable). Before inserting, release expired holds for that venue in the same transaction (design §4.2). Overlap → 409 venue-conflict (23P01) or venue-blocked (EF001). Run at READ COMMITTED inside the execution strategy (retry-on-failure is enabled) — document why in code.
- POST /reservations/{id}/confirm (reservations.confirm, venue-scoped): conditional update Held → Confirmed only if hold_expires_at > now (0 rows → 409 hold-expired or invalid-state); sets confirmed_by/at.
- POST /reservations/{id}/release (event owner, events.update_any, or reservations.confirm venue-scoped): Held/Confirmed → Released, with reason.
- POST /reservations/{id}/extend-hold (reservations.confirm venue-scoped): extend hold_expires_at up to a configurable maximum.
- GET /reservations?venueId&from&to&status (reservations.read_any, VenueManager scoped to manageable venues): calendar data for managers, with event title and organizer name.
- GET /events/{eventId}/reservations (event owner or read_any).
- Every reservation state change is audited. Write outbox messages reservation.held, reservation.confirmed, reservation.released, reservation.expired for Phase 09 to deliver.
- Map database errors to ProblemDetails with the conflicting window: 23P01 → venue-conflict; EF001 → venue-blocked; EF002 → venue-block-conflict.

## 5. Check-in scoping (Phase 05 TODO)
Resolve the TODO in CheckInService: a VenueManager (checkin.perform_any without being SystemAdministrator) may check in attendees only for events that have a Confirmed reservation at a venue they can manage. SystemAdministrator keeps full access. Update the Phase 05 test that documented the old behaviour.

## 6. Frontend (types and hooks only — no new pages)
Regenerate openapi/v1.json and src/lib/api/schema.d.ts; add typed hooks for venues, features, blocks, availability, search and reservations with MSW tests. Keep e2e/mock-api.ts in sync if anything the UI calls changed.

## 7. Tests
Integration (Testcontainers):
1. Venue CRUD with scoping: VenueManager A cannot edit/delete/block venue managed by B (403); can manage unassigned; admin can manage all and assign managers; only users with the VenueManager role can be assigned.
2. Search correctness: capacity, features (must have all), city, active/deleted, blocks and active reservations exclude a venue; Released/Cancelled reservations do not; back-to-back windows are available; price estimate matches the pricing function.
3. Availability privacy: non-managers see only kind + interval.
4. Reservations: hold succeeds; overlap → 409 venue-conflict; block overlap → 409 venue-blocked; block over reservation → 409 venue-block-conflict; capacity-too-small; event window coverage; one active reservation per event; idempotent replay.
5. Concurrency: 2 and 20 parallel holds for the same venue/slot → exactly 1 success, loop 10 times; parallel block + hold → exactly one succeeds.
6. Confirm: only Held and unexpired; expired hold → 409; venue scoping enforced.
7. Expiry job: an expired hold becomes Released and the slot becomes available; two job instances running concurrently release each hold exactly once (audit rows counted).
8. Idempotency cleanup job deletes only expired rows.
9. Check-in scoping for VenueManagers (allowed with Confirmed reservation at own venue; denied otherwise).
10. Permission sweep: every new endpoint × 6 roles (extend the existing sweep).
11. Venue soft delete blocked by future active reservations; slug reusable after delete.
Unit: pricing (hours/days rounding, daily cheaper vs hourly cheaper, venue time zone across DST-free and DST zones, e.g. Asia/Colombo and Europe/London), window validation, VenueAccess rules, job lock behaviour (with a fake lock).

## 8. Documentation
- docs/API_DOCUMENTATION.md: all new endpoints, error types and examples.
- docs/SYSTEM_ARCHITECTURE.md: background jobs section; reservation lifecycle (Mermaid state diagram).
- docs/SECURITY.md: venue scoping, availability privacy.
- ADR 0003 (service placement) as above.
- backend/src/EventFlow.Api/requests/venues.http.
- docs/PROJECT_PROGRESS.md: Phase 05 → Done, Phase 06 → In review, follow-ups updated.
- Save this prompt as docs/phase-prompts/phase-06-prompt.md.

## Acceptance criteria
- Release build 0 warnings; all unit and integration tests pass (report counts); scripts/check.ps1 passes for all four apps INCLUDING `npm run lint` without line-ending workarounds; check:api up to date.
- Concurrency and job tests pass in repeated loops.
- Every new endpoint has permission and scoping tests.
- No secrets in tracked files; nothing sensitive in logs.

## Git
Commit in logical steps on phase/06-venues, e.g.:
chore(repo): normalize line endings with .gitattributes
docs(adr): record service placement decision
feat(jobs): add background job framework with distributed locking
feat(venues): add venues, features and blocks with manager scoping
feat(venues): add availability search and pricing
feat(reservations): add holds, confirmation, release and expiry
fix(checkin): scope venue manager check-in to own venues
feat(web): regenerate API types and add venue hooks
test: add venue, reservation, job and scoping tests
docs: document venues, reservations and background jobs
Push: git push -u origin phase/06-venues

## Completion report
1. Summary
2. Packages added
3. Files created/changed (grouped)
4. Commands and results; test counts per suite
5. Acceptance checklist with evidence
6. What the human must do — exact commands
7. Not completed / not verified
8. Deviations with reasons
9. Risks for Phase 07
