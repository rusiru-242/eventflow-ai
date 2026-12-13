# EventFlow AI — Phase 10: Organizer Portal (+ AI API contract)

## Git (do this first)
git switch main && git pull && git switch -c phase/10-organizer
All commits go to phase/10-organizer. Follow CLAUDE.md. Never commit to main. Never connect to Neon; never read or print secrets.

## Context
Read CLAUDE.md, docs/PROJECT_PROGRESS.md, docs/UI_DESIGN_SYSTEM.md (page patterns, Testing section), docs/API_DOCUMENTATION.md, docs/SYSTEM_ARCHITECTURE.md (event lifecycle, manual approval path, lock order, outbox/OutboxRouter), docs/SECURITY.md, and the existing typed hooks for events, ticket types, venues, reservations, equipment, allocations, budgets, approvals and notifications. The Phase 04 portal config already lists the organizer routes as ComingSoon pages.

## Housekeeping from Phase 09 (separate commits)
1. Add an automated test proving the SignalR hub access_token never appears in logs (capture logs during a hub connection in the Development configuration).
2. Add robots.txt (allow public pages; disallow /app, /organizer, /admin, /api) and make sure it is served by the preview/production build.
3. Add GET /me/tickets/{id} (ticket owner only) returning the ticket with its event summary; switch the ticket page to it (remove the pageSize=100 lookup).
4. Notification preferences matrix: show only the notification types relevant to the user's roles/permissions (attendee types for everyone; organizer, approver, venue/resource manager types by permission). Server validates the same rule.
5. Notifications: any new notification types in this phase go through the outbox and OutboxRouter only.

## Phase objective
Organizers can run the complete manual event path from the web UI: create an event, add ticket types, find and hold a venue, allocate equipment, build a budget, submit for approval, follow the approval status, schedule once managers confirm, publish, and see attendees. The AI API contract is defined and frozen; AI pages exist with an honest disabled state.

## Part A — Backend

### A1. Organizer support endpoints
- GET /organizer/dashboard (events.read_own): counts by status for the caller's events; upcoming scheduled/published events; pending actions (holds expiring within 48 h, events waiting for approval, approved events waiting for confirmations, events ready to schedule/publish); registration totals.
- GET /events/{id}/readiness (owner or read_any): a checklist used by the UI before submit/schedule/publish — each item { key, label, ok, detail, link } (dates set, ticket types valid, active venue reservation covering the dates and its hold expiry, allocations status, budget exists with items, rule evaluation result with blocking/warnings, approval status, confirmations pending, publish guards). It must reuse the same checks the commands enforce (single source of truth), not duplicate them.
- GET /events/{id}/attendees/export (owner via attendees.read_own_events, or attendees.read_any): CSV (name, ticket type, status, registered at, checked in at). No emails unless the caller has attendees.read_any. Rate limited. Audited.

### A2. AI API contract (frozen now, implemented in Phases 13–17)
- Define DTOs and OpenAPI for:
  - POST /events/{id}/planning-requests (planning.submit_own): body = objectives, requirements { expectedAttendance, preferredWindow { from, to }, durationHours, format (InPerson|Hybrid|Online), requiredVenueFeatures[], equipmentWishes [{ categoryOrItem, quantity }], budgetLimit, notes }.
  - GET /ai/workflows/{id}, GET /ai/workflows/{id}/steps
  - GET /proposals/{id}, GET /proposals/{id}/validation, POST /proposals/{id}/execute
  - ProposalV1 response shape: requirements summary, venueOptions[] (venueId, rank, fitReasons, conflicts, priceEstimate), resourcePlan[] (equipmentId, quantity, window, alternatives, shortage), costEstimate (lines by category, total, currency), risks[], requiredApprovals[], complianceFlags[], schemaVersion "1.0".
- Behaviour now: POST /planning-requests validates and SAVES a new event_requests version (real persistence, audited) and returns 201 with { eventRequest, aiStatus: "not-enabled" } — no workflow is created and the event status does not change. All other AI endpoints return 501 with ProblemDetails type ai-not-enabled.
- ADR 0004 "AI API contract v1" freezing these shapes; changes later require a new ADR.

### A3. Backend tests
Dashboard numbers for a seeded scenario; readiness matches command preconditions (for each failing item, the corresponding command is rejected and vice versa); CSV export permissions, no email leakage, audit row; planning-requests saves versions and returns not-enabled; AI endpoints 501; GET /me/tickets/{id} ownership; preferences per role; hub-token log test; permission sweep for every new endpoint × 6 roles.

## Part B — Frontend (replace the organizer ComingSoon pages)
Design-system components; loading, empty, error, success states; responsive (375/768/1280); accessible; lazy routes; Recharts lazy-loaded; no sample data.

- Dashboard: data from /organizer/dashboard; pending-actions list with direct links; small charts (registrations by event, events by status).
- My events: DataTable with status filter, search, paging, sort; StatusBadge; quick actions.
- New event: multi-step form (Basics → Schedule (dates + IANA time zone, optional now) → Audience & visibility → Review) using RHF + Zod mirroring backend validators; creates a Draft; then go to Event details.
- Event details (/organizer/events/:id): header with status and the allowed actions for this state only (Edit, Submit for approval, Schedule, Publish, Cancel, Complete) driven by the readiness endpoint; tabs:
  - Overview: details, status timeline from /history, readiness checklist.
  - Tickets: ticket types CRUD within the backend rules (explain why fields are locked when Published).
  - Venue (Venue Recommendations page): search (/venues/search) with capacity/features/city filters prefilled from the event, availability view, price estimate, Hold button (Idempotency-Key), current reservation card with status and hold countdown, release.
  - Resources (Resource Recommendations page): equipment search, batch availability (/equipment/availability), multi-item allocation form (all-or-nothing errors shown per item), allocation list with statuses, release.
  - Budget (Budget Overview): create budget, items CRUD (frozen states explained), suggestions accept (snapshot explained), live rule evaluation (Blocking vs Warning), expenses (after scheduling), variance chart.
  - Approvals (Approval Status): GET /events/{id}/approvals timeline (requests, decisions, comments, quorum progress), Submit for approval with the readiness checklist, resubmission after ChangesRequested.
  - Attendees: list with search/status filter, checked-in status, CSV export.
  - AI planning: the planning request form (saves real event_requests versions, shows version history) and AI Proposal page with a clear "AI planning is enabled in Phase 13–17" state — no fake proposals.
- Optimistic concurrency: on 412 show "This event was changed elsewhere — reload" with a reload action; send If-Match from the last loaded ETag.
- Toasts for success/failure; confirm dialogs for destructive actions (cancel event, release hold).
- Notifications and Profile pages reuse the Phase 09 components.
- Update e2e/mock-api.ts for every endpoint the UI calls.

## Tests
- Vitest/RTL: each page's states; the create-event form validation; action visibility per status; readiness rendering; 412 handling; allocation per-item error rendering; budget frozen-state behaviour.
- Playwright (mocked API): organizer creates an event → adds a ticket type → holds a venue → allocates equipment → builds a budget with suggestions → submits for approval → sees UnderReview; after (mocked) approval and confirmations → schedules → publishes. Plus: AI planning request saved with not-enabled message; mobile viewport run; axe scans of dashboard, event details tabs (no serious/critical).
- Real-API headless check (throwaway Postgres): the organizer flow through the UI, with approver/manager steps performed via the API in the test, ending with a Published event visible on the public events page.

## Documentation
- docs/API_DOCUMENTATION.md (organizer endpoints, readiness, export, AI contract v1 with "not enabled until Phase 13").
- ADR 0004 (AI API contract).
- docs/UI_DESIGN_SYSTEM.md (organizer page patterns, readiness checklist component).
- docs/PROJECT_PROGRESS.md: Phase 09 → Done, Phase 10 → In review.
- Save this prompt as docs/phase-prompts/phase-10-prompt.md.

## Acceptance criteria
- Release build 0 warnings; all backend and frontend (Vitest + Playwright + axe) tests pass (report counts); scripts/check.ps1 passes; check:api up to date.
- The complete manual path is usable from the organizer UI (real-API headless check passes).
- All organizer ComingSoon pages are replaced; AI pages show an honest disabled state and the planning request is really saved.
- Lighthouse accessibility ≥ 90 on the organizer dashboard and event details (report scores).
- No chunk over 500 kB; no secrets; nothing sensitive in logs.

## Git
Commit in logical steps on phase/10-organizer, e.g.:
test(security): prove hub token is never logged
chore(web): add robots.txt and single-ticket endpoint
feat(api): add organizer dashboard, readiness and attendee export
feat(ai): define and freeze AI API contract v1
feat(web): add organizer dashboard and events list
feat(web): add event creation and event details tabs
feat(web): add venue, resource, budget and approval tabs
feat(web): add AI planning request page
test: add organizer flow, readiness and contract tests
docs: document organizer portal and AI contract
Push: git push -u origin phase/10-organizer

## Completion report
1. Summary (screenshots in docs/screenshots/phase-10/: dashboard, events list, new event wizard, event details overview, venue tab, resources tab, budget tab, approvals tab, AI planning page, mobile view)
2. Packages added
3. Files created/changed (grouped)
4. Commands and results; test counts; Lighthouse scores; bundle sizes
5. Acceptance checklist with evidence
6. What the human must do — exact commands (including any Neon migration via neon-setup.ps1)
7. Not completed / not verified
8. Deviations with reasons
9. Risks for Phase 11
