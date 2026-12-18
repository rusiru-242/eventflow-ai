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
| 08 | Budget & Approval Management | Done | Money rounding half away from zero (matches PostgreSQL), budgets with lines, suggestions from reservations and allocations, expenses (Idempotency-Key), configurable budget rule engine (`/budget-rules`, Warning/Blocking), approval policies with a condition DSL (`/approval-policies`), submit for approval (holds extended for the review), decisions with quorum, audited overrides and separation of duties, atomic schedule that locks the budget, `ApprovalReminders` job, web API types and hooks. One migration (`BudgetItemRemovalAndSource`: soft-removed lines and suggestion source; see DATABASE_DESIGN.md §8). |
| 09 | Public Website & Attendee Portal | Done | Outbox dispatcher (SKIP LOCKED, savepoint per message, retry with backoff, dead letters with a Degraded health check, kicked on commit, every instance shares the work), handlers for every Phase 05–08 message, per-recipient e-mail messages, `CleanupProcessedOutbox` retention job; notifications API, preferences (channel × type), SignalR hub `/hubs/notifications` (user groups, query token on the hub path only); attendee dashboard, contact form (honeypot, 3/min), organizer `GET /events/{id}/approvals`, venue city / seats / price on `/events/public`. Web: public home, events (filters in the URL), event details with registration and waitlist, features, about, contact; attendee dashboard, discover, registrations, tickets with on-device QR and `.ics`, notifications, profile with the preferences matrix; live bell. SEO/Open Graph tags, CSP WebSocket origin. Lighthouse accessibility 100 on Home, Events and Event details. One migration (`OutboxIndexes`; see DATABASE_DESIGN.md §8). |
| 10 | Organizer Portal | Done | Organizer dashboard, event readiness and attendee CSV export endpoints; AI API contract v1 (planning requests stored, everything else 501 until Phases 13–17, [ADR 0004](adr/0004-ai-api-contract-v1.md)); web portal: dashboard, my events, new-event wizard, event workspace (overview, tickets, venue, resources, budget, approvals, attendees, AI planning). Lighthouse accessibility 100 on the dashboard and event details. No migration. |
| 11 | Admin Dashboard | Done | Staff screens for approvers, venue and resource managers and administrators (overview and system health, users and staff accounts, role matrix, events, venues and reservation calendar, resources, movements and shortages, budgets and rules, approval center and policy builder, audit logs with CSV export, settings, contact messages); admin API for them; shortage notifications; charts lazy-loaded. Lighthouse accessibility 100 on the overview, approval center and reservation calendar. No migration. |
| 12 | Flutter Mobile Application | Done | Flutter app for attendees, organizers and approvers (tickets offline, QR check-in, approval decisions, live notifications) with Inter and light/dark themes; push device registration API and sender boundary (no delivery yet); readiness times as structured fields; shortage notification for units moved to maintenance. Checked on an Android emulator against a throwaway database ([screenshots](screenshots/phase-12/)); iOS and a physical phone not run. Migration 5. |
| 13 | AI Service Foundation | Done | API run lifecycle, dispatch with retries, service authentication ([ADR 0005](adr/0005-ai-service-authentication.md)), context and proposal intake; AI service with a LangGraph workflow and a Fake model (no real model call anywhere); web run panel and admin run monitor. Checked across the real web app, API and AI service on a throwaway database ([screenshots](screenshots/phase-13/)). Migration 6. |
| 14 | AI Planning & Coordination Agent | Done | Gemini provider behind a boundary ([ADR 0006](adr/0006-llm-provider-strategy.md)) with tier guard, data minimisation and cost controls; planning agent with typed output and repair retries; backend rule-by-rule validation and organizer accept/reject (budget outline applied, the rest proposal-only); web review UI. CI uses the Fake model and synthetic fixtures; **the real Gemini call has not been run** (the human runs it). No migration. |
| 15 | AI Venue Scheduling Agent | Done | Deterministic venue candidate search and scoring, `venue_search` runs on the existing lifecycle, additive `venueShortlist` proposal section validated at intake (closed candidate set, backend-computed prices, bounded model influence), rule-based fallback, venue agent in the AI service with its own graph and 13 synthetic fixtures, per-agent daily budgets, latency in the run monitor, web Find venue tab (holds through the existing reservation flow). Checked across the real web app, API and AI service on a throwaway database ([screenshots](screenshots/phase-15/)); **the real Gemini call has not been run** ([live checks](ai-service/live-checks.md)). No migration. See [ADR 0007](adr/0007-venue-agent-and-shortlist.md). |
| 16 | AI Resource Allocation Agent | Done | Deterministic equipment candidate search with exact-peak availability, backend baselines and a quantity band, `resource_search` runs on the existing lifecycle, additive `resourceProposal` section validated at intake (closed catalog, backend-computed costs, no model cost), rule-based fallback, resource agent in the AI service with its own graph and 16 synthetic fixtures, web Find equipment tab with per-line allocation requests through the existing allocation flow (resource manager confirms). Demo seed: idempotent equipment demand on the demo events (re-run `seed --demo`/`neon-setup.ps1`) so shortages show. Checked across the real web app, API and AI service on a throwaway database ([screenshots](screenshots/phase-16/)); Lighthouse accessibility 100 on the Find equipment tab and the admin run monitor. **Migration 7** adds `ai_workflows.kind` and a per-(event, kind) active-run rule: run `neon-setup.ps1`. **The real Gemini call has not been run** ([live checks](ai-service/live-checks.md)). See [ADR 0008](adr/0008-resource-agent-and-equipment-list.md). |
| 17 | Budget and Compliance Agent, AI Workflow Orchestration | In review | Deterministic AI workflow orchestrator (guided "AI setup": venue and equipment side by side, human checkpoints, cancel-all that never touches bookings, per-event daily cap 429 `ai-event-cap`), budget agent (explains failing rules and ranks backend-generated fixes; additive optional `budgetAdvice`; rule-based fallback), organizer *Budget check* tab with Apply fix, approver "AI assistance" panel, admin workflow view. Checked across the real web app, API and AI service on a throwaway database with the Fake model ([screenshots](screenshots/phase-17/)); Lighthouse accessibility 100 on all new or changed pages. **Migration 8** adds `budget_check` to the run-kind CHECK: run `neon-setup.ps1`. **The real Gemini call has not been run** ([live checks](ai-service/live-checks.md)). See [ADR 0009](adr/0009-ai-workflow-orchestration-and-budget-agent.md). |
| 18 | Testing, Security, Performance & Bug Fixes | Not started | |
| 19 | Deployment & CI/CD | Not started | |
| 20 | Final QA, Documentation & Release | Not started | |

## Known follow-ups

- Gemini adapter: written and tested with fakes only; never run against Google. Run the opt-in `live_gemini` smoke test with your key (ai-service README) before relying on it.
- Seeded demo workflows are labelled "Sample definition, never run" in the run monitor (`isSample`).
- Agenda, tasks, venue criteria and equipment needs of an accepted proposal stay proposal-only: no tables hold them yet (Phase 15–17 may add them).
- Mobile checks still to do (Phase 18): run on a physical device, TalkBack, 2.0 text scale on the emulator, and watch
  a live approval notification arrive.
- Configure `ForwardedHeaders:KnownProxies` / `KnownNetworks` for the real proxy, or client IPs (rate limits, audit) are the proxy's (Phase 19).
- HTTPS redirection and HSTS to be enabled when hosting is decided (Phase 19).
- Re-check typescript-eslint support for TypeScript 7 before upgrading.
- Real e-mail delivery for confirmation and password-reset links; outside Development, registration answers 503 until then (Phase 19).
- Persist and share ASP.NET data-protection keys across API instances (Phase 19).
- The web host must send `productionHeaders()` from `frontend/security-headers.ts` as HTTP headers (CSP with `frame-ancestors`, nosniff, Referrer-Policy, X-Frame-Options, Permissions-Policy) (Phase 19).
- Portal pages: done in Phase 09 (`PORTAL_PAGES` in `src/app/route-modules.ts`); unmapped pages stay placeholders.
- Inter is bundled in the Flutter app: done in Phase 12.
- Mobile refresh token in secure storage with `X-Client: mobile`: done in Phase 12.
- Expired venue and equipment holds: done (`ReleaseExpiredVenueHolds` in Phase 06, `ReleaseExpiredAllocationHolds` in Phase 07).
- Venue-scoped check-in for VenueManagers: done in Phase 06 (Confirmed reservation at a managed venue).
- Outbox dispatcher and notifications: done in Phase 09. Push registration and the sender boundary: done in Phase 12;
  delivery needs FCM (Phase 19). E-mail waits for a real sender (Phase 19); until then production
  `notification.email` messages retry and then dead-letter (the health check shows Degraded).
- Purge expired `idempotency_keys` rows: done in Phase 06 (`CleanupIdempotencyKeys` job).
- `openapi-typescript` declares a TypeScript 5 peer; an npm override points it at TypeScript 6. Re-check on upgrades.
- Line endings: done in Phase 06 (`.gitattributes` with `eol=lf`, Prettier `endOfLine: lf`).
- Apply the schema to the Neon production branch in Phase 19 (same wizard, `scripts/db/neon-setup.ps1`; see NEON_SETUP.md).
- Background jobs run in every API instance (only one runs each job at a time). If the API is scaled out a lot, move them to a dedicated worker (Phase 19).
- Venue manager UI (venues, reservation calendar, blocks): done in Phase 11. Organizers search and hold venues since Phase 10.
- Resource manager UI (catalogue, allocations, movements, shortage report): done in Phase 11.
- Allocation cost estimates use the item's current daily rate when read; freeze the rate on the allocation if
  budgets (Phase 08) need the price at booking time (a migration would add the column).
- Shortage notifications: done in Phase 11 for stock adjustments, Lost movements and unit retirements. Moving units to
  Maintenance or Damaged notifies since Phase 12.
- Approval reminders read earlier reminders from the outbox: done in Phase 09 (expression index in migration 4,
  and `CleanupProcessedOutbox` keeps processed rows at least 7 days).
- Organizer view of approval requests: done in Phase 10.
- Web UI for budget rules, approval policies and the approval inbox: done in Phase 11.
- Allocation and reservation costs in budget suggestions are priced when read; accepting one snapshots the cost.
- Contact messages can be read and marked handled in the admin portal (Phase 11).
- Notification preferences show only the types for the user's permissions: done in Phase 10.
- SignalR across several API instances needs a backplane (Redis or Azure SignalR) so a notification created on one
  instance reaches a connection on another (Phase 19). Until then each instance pushes only to its own connections;
  the REST endpoints stay correct.
- A sitemap for the public site (`robots.txt` done in Phase 10) (Phase 19).
- The attendee export rate limit counts per IP, not per user (the limiter runs before authentication).
- Run the real-API Playwright specs (`playwright.real-api.config.ts`) in CI against a throwaway Postgres (Phase 18).
- System health job status is kept in memory per API instance; persist it if a fleet-wide view is needed (Phase 19).
- `GET /budgets` runs the budget rules and filters in memory; move to stored outcomes if the number of budgets grows (Phase 18).
- `PUT /settings` has no `If-Match`: concurrent edits of the same key are last-write-wins (both are audited).
- Readiness times are structured fields shown in the event's time zone: done in Phase 12.
- Mobile release signing, store listings, app icons and an iOS build are not set up (Phase 19).
- E-mail confirmation and reset links open the web app; mobile deep links need a hosted domain (Phase 19).
- There is no API to list sign-in sessions; the app's screen lists push devices and offers "sign out everywhere".
