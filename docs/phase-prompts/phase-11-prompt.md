# EventFlow AI — Phase 11: Admin Dashboard (staff screens)

## Git (do this first)
git switch main && git pull && git switch -c phase/11-admin
All commits go to phase/11-admin. Follow CLAUDE.md. Never commit to main. Never connect to Neon; never read or print secrets.

## Context
Read CLAUDE.md, docs/PROJECT_PROGRESS.md, docs/UI_DESIGN_SYSTEM.md (page patterns, Testing section), docs/API_DOCUMENTATION.md, docs/SECURITY.md, docs/SYSTEM_ARCHITECTURE.md, ADR 0003/0004, DATABASE_DESIGN §7 (permission matrix), and the existing typed hooks and organizer pages (reuse their components for event details, budgets, approvals). The admin area routes are ComingSoon pages gated per permission (Phase 04 portal config).

## Housekeeping (separate commits)
1. Verify the Phase 10 housekeeping exists (hub-token-not-logged test, robots.txt). If either is missing, add it.
2. Add a test that every outbox message type routed by OutboxRouter has a NotificationCatalog.Audience entry (and vice versa), so a missing entry fails CI rather than at runtime.
3. Shortage notification (Phase 07 follow-up): when a stock adjustment, a Lost movement or a unit retirement creates or worsens a shortage, write an outbox message resource.shortage_detected routed to ResourceManagers and to the organizers of the affected events (respect preferences; add the catalog entry).
4. Lazy-load the charts chunk everywhere it is used (it is 416 kB); keep every chunk under 500 kB.
5. PROJECT_PROGRESS: assign "run real-API specs in CI" to Phase 18.

## Phase objective
Staff roles run the platform from the web app: approvers decide in an Approval Center, venue managers and resource managers manage their inventories and confirm holds, administrators manage users, roles, rules, policies, settings and audit logs, and see platform health. With Phase 10 this completes the manual event path entirely in the UI.

## Part A — Backend (only what the screens need; reuse existing endpoints)
- GET /admin/overview (any admin-area permission; each section included only if the caller has its permission): users by role, events by status, pending approvals, holds expiring in 48 h (venue + equipment), active shortages count, outbox pending / dead-letter counts, recent audit activity (audit.read only).
- GET /admin/system-health (settings.manage or ai.monitor): per job — enabled, last run start/end, outcome, items processed (in-memory per instance is acceptable; state it in the response), outbox pending/dead-letter, database health, app version. No secrets, no connection info.
- POST /users (users.manage): create a staff account (email, names, roles); sends the confirmation e-mail through the existing flow (Development logs the link); never sets a password for the user. Audited.
- Role permissions guard: the SystemAdministrator role's permission set cannot be reduced (409); other system roles can be edited with an audited reason.
- GET /budgets (budgets.read_any): paging/filters (status, over-limit, has blocking failures), with event title, limit, total, currency, latest rule outcome.
- Audit logs: GET /audit-logs (audit.read) with filters (actor, actor type, action, entity type, entity id, date range), paging, sort by time; GET /audit-logs/{id}; GET /audit-logs/export (CSV, streamed, max range configurable, rate limited, audited). Never return secrets (they are never stored; keep it that way).
- Settings: GET/PUT /settings (settings.manage) for a typed allow-list of system_settings keys with validation (e.g. platform.name, contact.email, approvals.reminder_hours, notifications.digest… — choose a small sensible set); currency.default is shown read-only (LKR). Audited with before/after values.
- Contact messages: GET /contact-messages (contact_messages.manage) with handled filter; POST /contact-messages/{id}/handle.
- Admin event management uses the existing events endpoints with events.read_any / events.update_any (list all events: add GET /events (events.read_any) with filters if missing).
- Tests: permission sweep for every new endpoint × 6 roles; overview sections per permission; SystemAdministrator permissions cannot be reduced; staff user creation (role assignment, confirmation required, audit); audit filters and export; settings validation and audit; shortage notification routing; catalog/router consistency test.

## Part B — Frontend (replace the admin ComingSoon pages; each gated by its permission)
Design-system components, loading/empty/error/success states, responsive, accessible, lazy routes, no sample data. Staff landing after login: Approver → Approval Center, VenueManager → Venues, ResourceManager → Resources, SystemAdministrator → Overview.

- Overview: KPI cards and charts per the permission-scoped /admin/overview; system health panel (jobs table, outbox counts with a dead-letter warning).
- Users: DataTable (search, role filter, locked filter); user detail (profile, roles editor with the admin safety rules explained, lock/unlock, recent audit entries); Create staff user dialog.
- Roles & permissions: roles list; permission matrix editor grouped by module with a required reason; SystemAdministrator row read-only.
- Events: all events with filters; event detail reuses the organizer tabs in read-only mode, plus admin actions allowed by events.update_any (cancel).
- Venues (VenueManager scoped): list with manager filter; create/edit venue (features, pricing in LKR, time zone); manager assignment (admin only); blocks management; reservation calendar (week and month views, Held vs Confirmed vs Blocked, hold expiry countdown) with Confirm / Extend hold / Release actions.
- Resources (ResourceManager): categories, equipment list/detail, serialized units, stock adjustments with reason (shortage warning displayed), allocations calendar/list with Confirm / Extend / Release, movements recording (check-out, return, damaged, lost) with the per-allocation summary, shortage report page.
- Budgets: budgets list (GET /budgets); budget rules management with typed parameter forms per rule type and an active toggle.
- Approval Center (approvals.decide_assigned): inbox of pending requests assigned to the caller's roles (excluding own events), detail page showing event summary, readiness snapshot, budget with rule evaluation, reservation and allocations, previous decisions and quorum progress; decision dialog (Approve / Request changes / Reject; comment required for the last two); Override (approvals.override) with a mandatory reason and a clear warning; approval policies management with a condition builder (field/op/value rows with all/any, validated against the backend) and a JSON preview.
- AI workflows: keep the honest ComingSoon state (Phase 17).
- Audit logs: filters, results table, detail drawer with a readable before/after diff, CSV export.
- Settings: the typed settings form.
- Contact messages: list and mark handled.
- Update e2e/mock-api.ts for every endpoint the UI calls.

## Tests
- Vitest/RTL: each page's states; matrix editor guard; decision dialog validation; condition builder validation; calendar rendering of Held/Confirmed/Blocked; permission-based visibility of overview sections.
- Playwright (mocked API): each staff role signs in and completes its main task (approver approves with quorum progress shown; venue manager confirms a hold and adds a block; resource manager confirms an allocation and records a check-out and return; admin creates a staff user and edits a role's permissions); axe scans of overview, approval detail, reservation calendar, audit logs (no serious/critical); mobile viewport for the approval center.
- Real-API headless check (throwaway Postgres): the COMPLETE manual path entirely through the UI — organizer creates and submits; approver approves (and a second approver for the high-value policy); venue manager confirms the reservation; resource manager confirms allocations; organizer schedules and publishes; attendee registers; organizer sees the attendee. Notifications arrive live for each role along the way.

## Documentation
- docs/API_DOCUMENTATION.md (admin endpoints), docs/SECURITY.md (staff user creation, permission editing guard, audit export), docs/UI_DESIGN_SYSTEM.md (calendar, matrix editor, condition builder patterns), docs/SYSTEM_ARCHITECTURE.md (system health).
- docs/PROJECT_PROGRESS.md: Phase 10 → Done, Phase 11 → In review; follow-ups updated.
- Save this prompt as docs/phase-prompts/phase-11-prompt.md.

## Acceptance criteria
- Release build 0 warnings; all backend and frontend (Vitest + Playwright + axe) tests pass (report counts); scripts/check.ps1 passes; check:api up to date.
- The complete manual path works entirely through the UI for all roles (real-API headless check).
- Every admin ComingSoon page except AI workflows is replaced; each staff role sees only its permitted pages and actions.
- Lighthouse accessibility ≥ 90 on overview, approval center and reservation calendar (report scores).
- No chunk over 500 kB; no secrets; nothing sensitive in logs or exports.

## Git
Commit in logical steps on phase/11-admin, e.g.:
chore: verify phase 10 housekeeping and add catalog consistency test
feat(resources): notify shortages through the outbox
perf(web): lazy-load charts everywhere
feat(api): add admin overview, system health, staff users and settings
feat(api): add audit log query/export, budgets list and contact messages
feat(web): add admin overview, users, roles and settings
feat(web): add venue management and reservation calendar
feat(web): add resource management, movements and shortages
feat(web): add approval center and policy builder
feat(web): add audit logs and contact messages
test: add staff role flows and full manual path UI test
docs: document admin dashboard
Push: git push -u origin phase/11-admin

## Completion report
1. Summary (screenshots in docs/screenshots/phase-11/: overview, users, role matrix, venues, reservation calendar, resources, movements, approval center inbox and detail, policy builder, audit logs, settings, mobile approval center)
2. Packages added
3. Files created/changed (grouped)
4. Commands and results; test counts; Lighthouse scores; bundle sizes
5. Acceptance checklist with evidence
6. What the human must do — exact commands (including any Neon migration via neon-setup.ps1)
7. Not completed / not verified
8. Deviations with reasons
9. Risks for Phase 12
