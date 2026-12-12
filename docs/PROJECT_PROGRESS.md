# EventFlow AI — Project Progress

Status values: Not started · In progress · In review · Done.

| Phase | Title | Status | Notes |
|---|---|---|---|
| 01 | Project Initialization & Repository Setup | Done | Local checks, CI and Android emulator verified. |
| 02 | Database Architecture & Neon PostgreSQL Integration | Done | Applied to Neon dev branch via neon-setup.ps1; all verification checks passed. |
| 03 | Authentication & Role-Based Access Control | Done | Identity + JWT/refresh rotation, permission policies (§7 matrix tested), admin endpoints, web login. Headless login verified against a local API. |
| 04 | UI/UX Design System & Frontend Foundation | Done | Tokens (light/dark, AA contrast tested), shadcn + composites, public/portal layouts, data-driven nav and guards for 6 roles, lazy routes, CSP and API security headers, Playwright + axe in CI, Flutter theme aligned. See [UI_DESIGN_SYSTEM.md](UI_DESIGN_SYSTEM.md). |
| 05 | Event & Registration Management | In review | Shared API conventions (UTC, string money, paging, sort, ProblemDetails types, ETag/If-Match, Idempotency-Key), event state machine and status changer, events/categories/ticket types/public listing, registrations with atomic seat claims, waitlist with promotion, signed QR tickets and check-in, generated web API types and hooks. See [ADR 0002](adr/0002-api-conventions-and-attendance-consistency.md). |
| 06 | Venue & Scheduling Management | Not started | |
| 07 | Equipment & Resource Management | Not started | |
| 08 | Budget & Approval Management | Not started | |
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
- Expired-hold release job (venue/equipment holds): Phase 06/07.
- Restrict `checkin.perform_any` for VenueManagers to events at their venues; change `VenueManagerCanScanAnyEventForNow` (Phase 06).
- Outbox dispatcher for `event.cancelled`, `registration.cancelled` and `registration.promoted` (notifications; not yet scheduled to a phase).
- Purge expired `idempotency_keys` rows (expired keys are only replaced when reused) (Phase 18/19).
- `openapi-typescript` declares a TypeScript 5 peer; an npm override points it at TypeScript 6. Re-check on upgrades.
- This Windows working copy has `core.autocrlf=true`, so Prettier reports CRLF files locally (CI is LF and passes); consider a `.gitattributes` with `eol=lf`.
- Apply the schema to the Neon production branch in Phase 19 (same wizard, `scripts/db/neon-setup.ps1`; see NEON_SETUP.md).
