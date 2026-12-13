# EventFlow AI — Project Progress

Status values: Not started · In progress · In review · Done.

| Phase | Title | Status | Notes |
|---|---|---|---|
| 01 | Project Initialization & Repository Setup | Done | Local checks, CI and Android emulator verified. |
| 02 | Database Architecture & Neon PostgreSQL Integration | Done | Applied to Neon dev branch via neon-setup.ps1; all verification checks passed. |
| 03 | Authentication & Role-Based Access Control | Done | Identity + JWT/refresh rotation, permission policies (§7 matrix tested), admin endpoints, web login. Headless login verified against a local API. |
| 04 | UI/UX Design System & Frontend Foundation | Done | Tokens (light/dark, AA contrast tested), shadcn + composites, public/portal layouts, data-driven nav and guards for 6 roles, lazy routes, CSP and API security headers, Playwright + axe in CI, Flutter theme aligned. See [UI_DESIGN_SYSTEM.md](UI_DESIGN_SYSTEM.md). |
| 05 | Event & Registration Management | Done | Shared API conventions (UTC, string money, paging, sort, ProblemDetails types, ETag/If-Match, Idempotency-Key), event state machine and status changer, events/categories/ticket types/public listing, registrations with atomic seat claims, waitlist with promotion, signed QR tickets and check-in, generated web API types and hooks. See [ADR 0002](adr/0002-api-conventions-and-attendance-consistency.md). |
| 06 | Venue & Scheduling Management | Done | Venues with manager scoping (`VenueAccess`), features and blocks, availability (private details only for managers) and search with price estimates, reservations (hold/confirm/extend/release, conflict windows from the DB constraints, event cancel/delete cascade), background job framework with advisory-lock leader election (expired holds, idempotency cleanup), venue-scoped check-in, web API types and hooks. No migration. See [ADR 0003](adr/0003-application-services-in-infrastructure.md). |
| 07 | Equipment & Resource Management | Done | Global lock order (event → venues → equipment rows → booking rows) in `LockOrder`, equipment catalogue (categories, items with SKU suggestions, serialized units, audited stock adjustments with shortage warnings), exact peak-demand availability (SQL sweep, single and batch), all-or-nothing allocations (hold/confirm/extend/release, cost estimates, event cancel/delete cascade, `ReleaseExpiredAllocationHolds` job), movement ledger (check-out/return/damaged/lost), shortage report, deadlock-checked concurrency tests, web API types and hooks. No migration. |
| 08 | Budget & Approval Management | In review | Money rounding half away from zero (matches PostgreSQL), budgets with lines, suggestions from reservations and allocations, expenses (Idempotency-Key), configurable budget rule engine (`/budget-rules`, Warning/Blocking), approval policies with a condition DSL (`/approval-policies`), submit for approval (holds extended for the review), decisions with quorum, audited overrides and separation of duties, atomic schedule that locks the budget, `ApprovalReminders` job, web API types and hooks. One migration (`BudgetItemRemovalAndSource`: soft-removed lines and suggestion source; see DATABASE_DESIGN.md §8). |
| 09 | Public Website & Attendee Portal | Not started | |
| 10 | Organizer Portal | Not started | |
| 11 | Admin Dashboard | Not started | |
| 12 | Flutter Mobile Application | Not started | |
| 13 | AI Planning & Coordination Agent | Not started | |
| 14 | AI Venue Scheduling Agent | Not started | |
| 15 | AI Resource Allocation Agent | Not started | |
| 16 | AI Budget & Compliance Agent | Not started | |
| 17 | Complete Multi-Agent Workflow Integration | Not started | |
| 18 | Testing, Security, Performance & Bug Fixes | Not started | |
| 19 | Deployment & CI/CD | Not started | |
| 20 | Final QA, Documentation & Release | Not started | |

## Known follow-ups

- Configure `ForwardedHeaders:KnownProxies` / `KnownNetworks` for the real proxy, or client IPs (rate limits, audit) are the proxy's (Phase 19).
- HTTPS redirection and HSTS to be enabled when hosting is decided (Phase 19).
- Re-check typescript-eslint support for TypeScript 7 before upgrading.
- Real e-mail delivery for confirmation and password-reset links; outside Development, registration answers 503 until then (Phase 19).
- Persist and share ASP.NET data-protection keys across API instances (Phase 19).
- The web host must send `productionHeaders()` from `frontend/security-headers.ts` as HTTP headers (CSP with `frame-ancestors`, nosniff, Referrer-Policy, X-Frame-Options, Permissions-Policy) (Phase 19).
- Portal pages are all placeholders: the first phase that builds one adds a component field to `PortalPage` (Phase 09/10 use the Phase 05 hooks).
- Bundle Inter in the Flutter app (it uses the platform font for now) (Phase 12).
- Mobile: store the refresh token in secure storage and use the `X-Client: mobile` flow (Phase 12).
- Expired venue and equipment holds: done (`ReleaseExpiredVenueHolds` in Phase 06, `ReleaseExpiredAllocationHolds` in Phase 07).
- Venue-scoped check-in for VenueManagers: done in Phase 06 (Confirmed reservation at a managed venue).
- Outbox dispatcher and the basics of notifications: Phase 09 (Public Website & Attendee Portal), which includes the notifications module. Until then the outbox only queues messages: `event.cancelled`, `registration.cancelled`, `registration.promoted`, `reservation.*` (Phase 06), `allocation.*` (Phase 07), `approval.requested`, `approval.decided`, `approval.reminder` and `event.scheduled` (Phase 08).
- Purge expired `idempotency_keys` rows: done in Phase 06 (`CleanupIdempotencyKeys` job).
- `openapi-typescript` declares a TypeScript 5 peer; an npm override points it at TypeScript 6. Re-check on upgrades.
- Line endings: done in Phase 06 (`.gitattributes` with `eol=lf`, Prettier `endOfLine: lf`).
- Apply the schema to the Neon production branch in Phase 19 (same wizard, `scripts/db/neon-setup.ps1`; see NEON_SETUP.md).
- Background jobs run in every API instance (only one runs each job at a time). If the API is scaled out a lot, move them to a dedicated worker (Phase 19).
- Web UI for venues, the reservation calendar and blocks (hooks exist): Phase 10/11.
- Web UI for the equipment catalogue, allocations, movements and the shortage report (hooks exist): Phase 10/11.
- Allocation cost estimates use the item's current daily rate when read; freeze the rate on the allocation if
  budgets (Phase 08) need the price at booking time (a migration would add the column).
- The shortage report has no notification yet: send one through the outbox dispatcher when stock drops below
  allocated demand (Phase 09).
- Approval reminders find the last reminder through `outbox_messages.payload->>'approvalRequestId'`. If the Phase 09
  dispatcher deletes or archives delivered messages, keep reminder rows (or add a `last_reminded_at` column) so
  approvers are not reminded every 15 minutes. The query has no index yet; add one if the outbox grows large.
- Organizers have no endpoint listing their own approval requests yet (they see the event status and history);
  the organizer portal (Phase 10) can add it.
- Web UI for budgets, rules, policies and the approval inbox (hooks exist): Phase 10/11.
- Allocation and reservation costs in budget suggestions are priced when read; accepting one snapshots the cost.
