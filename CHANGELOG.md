# Changelog

All notable changes. Format follows [Keep a Changelog](https://keepachangelog.com/); versions follow [Semantic Versioning](https://semver.org/).
Version numbers in the code are still 0.x until the final bump ([docs/RELEASE.md](docs/RELEASE.md)).

## [Unreleased] - 1.0.0

### Added
- **Foundation (01-04):** monorepo with CI per app; PostgreSQL schema on Neon with EF Core migrations and a low-privilege runtime role; authentication (Identity, JWT access tokens, rotating refresh tokens in an HttpOnly cookie for web and secure storage for mobile) and role-based access control with 41 permissions across six roles; design system with light and dark themes, accessible components and role-aware navigation.
- **Events (05):** event state machine with a single status changer, categories, ticket types, public listing, registrations with exact seat counts, waitlist with automatic promotion, signed QR tickets, check-in; API conventions (UTC times, string money, paging, ETag/If-Match, Idempotency-Key, ProblemDetails types).
- **Venues (06) and equipment (07):** venue catalogue with manager scoping, features, blocks, availability and search; reservations with holds, confirmation and expiry; equipment catalogue, serialized units, audited stock adjustments, exact peak availability, allocations with holds and movements, shortage reports; a global lock order.
- **Budgets and approvals (08):** budgets with lines and suggestions, expenses, a configurable rule engine, approval policies with a condition language and multi-approver quorum, submit, decide, schedule.
- **Public site and notifications (09):** outbox dispatcher with retry and dead letters, in-app notifications over SignalR, e-mail messages, preferences, public pages, contact form.
- **Organizer portal (10) and admin dashboard (11):** wizard, event workspace, readiness, CSV export; overview, system health, users and roles, resources, budgets and rules, approval center and policy builder, audit log with export, settings.
- **Mobile app (12):** Flutter app for attendees, organizers and approvers: offline tickets, QR check-in, approvals, live notifications, light and dark themes.
- **AI (13-17):** AI service with a LangGraph workflow, service authentication, provider boundary with tier guard and cost controls; planning, venue, equipment and budget agents, each with a rule-based baseline, closed candidate sets, backend validation and human acceptance; guided AI setup with per-event cap and cancel-all.
- **Quality (18):** real-API browser tests in CI, generated authorization matrix, IDOR, token and input-hardening tests, AI red team, supply-chain workflow, rate limits, HSTS.
- **Deployment (19):** production Docker images (API, AI service, nginx same-origin gateway), Render blueprint, configuration refused when unsafe, schema check at start-up, Resend e-mail sender, forwarded headers, deploy workflow, `scripts/deploy/prod-sim.sh`.
- **Release preparation (20A):** deployed-host QA suite (`scripts/qa`, `docs/QA_STAGING.md`) with disposable accounts (`qa-users create|disable`); `neon-setup.ps1 -SecretsId -Production`; role guides, admin guide, known limitations, roadmap; single-step version bump (`scripts/release/set-version.py`); optional release signing for the Android app.
- **Web restyle (20C):** editorial teal design for the web app in light and dark (tokens, self-hosted fonts, shared `SectionLabel` / `EditorialHeading` / `AiAssistedPanel`), redesigned public pages, attendee portal, approval center and organizer dashboard; presentation only.

### Changed
- `ExecuteProposal` OpenAPI summary now states what it does (always 501 `ai-not-enabled` by design: AI proposals are never executed automatically).
- The web app no longer asks the server for a session on first load when no session was ever started (a non-secret "session hint" in local storage); no 401 console error for anonymous visitors.
- Dependencies: Swashbuckle 11, xunit runner 4, coverlet 10, SignalR client 11, jsdom 31, cupertino_icons 2, GitHub Actions majors (cache 6, setup-dotnet 6, setup-node 7, setup-python 7, upload-artifact 7), plus the minor and patch groups of the Dependabot PRs.

### Fixed
- `InputHardeningTests` matched an SQL error code inside a trace id (whole-token match now).
- Dark theme passes the axe sweep on every route and role (now tested).

### Security
- No known vulnerable packages (npm audit, NuGet and pip-audit report nothing at 20A). Secret scanning (gitleaks, full history) is clean; one narrowly scoped allow-list entry covers the public dev store id. See [docs/SECURITY.md](docs/SECURITY.md).

### Not in 1.0
Push notifications when the app is closed, a verified e-mail domain, store publication of the mobile app, scaling past one instance: see [docs/KNOWN_LIMITATIONS.md](docs/KNOWN_LIMITATIONS.md) and [docs/ROADMAP_V1_1.md](docs/ROADMAP_V1_1.md).
