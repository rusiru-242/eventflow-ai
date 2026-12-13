# EventFlow AI — Phase 12: Flutter Mobile Application

## Git (do this first)
git switch main && git pull && git switch -c phase/12-mobile
All commits go to phase/12-mobile. Follow CLAUDE.md. Never commit to main. Never connect to Neon; never read or print secrets.

## Context
Read CLAUDE.md, docs/PROJECT_PROGRESS.md, docs/API_DOCUMENTATION.md, docs/SECURITY.md (mobile auth: X-Client: mobile, refresh token in body), docs/UI_DESIGN_SYSTEM.md (tokens: indigo/violet), docs/SYSTEM_ARCHITECTURE.md, ADR 0003/0004, DATABASE_DESIGN, and the existing /mobile skeleton from Phase 01 (Riverpod, Dio, GoRouter, secure storage already chosen). Reuse the generated OpenAPI v1 contract (openapi/v1.json) as the source of truth.

## Housekeeping (separate commits)
1. Readiness text: stop emitting raw UTC timestamps inside human-readable readiness messages. Return structured values (ISO timestamps in separate fields) and let clients format in the event time zone; update web to match.
2. Shortage notification for units moved to Maintenance or Damaged (same outbox pattern as resource.shortage_detected; catalog entry; test).
3. Verify git tags exist: phase-01 … phase-11.

## Phase objective
A real, usable mobile app for Attendees, Organizers and Approvers, talking only to the ASP.NET Core API (never to the database or the AI service). Push delivery itself (FCM) is NOT in this phase; build everything up to the provider boundary.

## Part A — Backend (small)
- Migration 5: device_tokens (id UUIDv7, user_id, platform [android|ios], token_hash + encrypted/opaque token as appropriate — store only what is needed to send later, never log it, last_seen_at, created_at, revoked_at). Unique per (user, token). Grants for eventflow_app consistent with existing rules. Update DATABASE_DESIGN.md (table count) and db/migrations.sql.
- Endpoints (authenticated, any role): POST /me/devices (register/refresh), DELETE /me/devices/{id}, GET /me/devices. Rate limited; audited without the token value.
- IPushSender abstraction + LoggingPushSender (Development: logs notification id/type only, never the token). Outbox dispatcher fans out to the sender for users with active devices, respecting notification preferences. FCM implementation is explicitly deferred to Phase 19; document the config keys it will need (names only, no values).
- Logout and password change revoke the device registration for that session where applicable.
- Confirm a check-in endpoint exists for organizers/staff scanning attendee QR codes (Phase 05); if something is missing for mobile scanning, add the smallest change and test it.
- Tests: device endpoints (ownership, rate limit, audit has no token), push fan-out respects preferences, permission sweep, migration applies on a fresh Testcontainers DB.
- Regenerate openapi/v1.json and keep check:api green.

## Part B — Flutter app (/mobile)
Architecture: feature folders, Riverpod, Dio with a typed API client generated or hand-written from openapi/v1.json (state which), GoRouter with auth guards, freezed/json_serializable if already chosen, no secrets in code, API base URL from --dart-define/flavors (dev emulator 10.0.2.2:5000).
Security: sign in with X-Client: mobile; refresh token only in flutter_secure_storage; access token in memory; automatic single-flight refresh on 401 with rotation; reuse detection → forced sign-out; sign out clears everything; no tokens or PII in logs; certificate/HTTPS required outside Development; screens hide sensitive content in app switcher where feasible.
Design: Material 3 theme matching the web tokens (indigo/violet), light and dark, bundled Inter font (follow-up from Phase 01), accessibility (semantics labels, 48dp targets, text scaling, contrast), loading/empty/error states, offline-friendly error messages.

Screens:
- Auth: sign in, register (attendee), forgot/reset password, email confirmation prompt, sessions.
- Attendee: discover/search events (filters), event detail, register/cancel, My tickets with QR code (brightness boost, works offline once loaded), profile, notification preferences.
- Organizer: my events list with status, event overview (registrations, readiness, budget summary), registrations list, QR check-in scanner (camera permission handling, success/duplicate/invalid feedback with haptics), quick approvals status.
- Approver: approval inbox, detail (summary, readiness, budget and rule results, quorum), decision with required comment rules, override only with permission and reason.
- Notifications: in-app inbox with unread badge, live updates through SignalR /hubs/notifications (reconnect with backoff, token refresh on reconnect; the hub access_token query is already handled server-side; never log it), mark read.
- Role-aware navigation (bottom bar) built from the permissions returned by /me.
- Push groundwork: request notification permission, register device token via POST /me/devices behind an interface with a no-op implementation until Firebase is configured in Phase 19.

## Tests
- Unit tests: auth/token refresh single-flight, reuse detection, repositories, permission-based navigation.
- Widget tests: key screens in loading/empty/error/success states, QR ticket screen, scanner result states, decision dialog validation, text scale 2.0 no overflow.
- Integration test on emulator (flutter test integration_test) for sign in → browse → register → ticket; and organizer check-in using a fake scanner source.
- Real-API headless/emulator check against a throwaway Postgres: attendee registers, organizer checks the ticket in, approver approves, notification arrives live.
- flutter analyze 0 issues; format check; CI mobile workflow green (Flutter 3.47.5 pinned).

## Documentation
- docs/API_DOCUMENTATION.md (device endpoints), docs/SECURITY.md (mobile token storage, refresh rotation, device tokens never logged), docs/UI_DESIGN_SYSTEM.md (mobile section), docs/SYSTEM_ARCHITECTURE.md (push provider boundary), a mobile README (run on emulator and physical device, flavors, how to point at the API).
- docs/PROJECT_PROGRESS.md: Phase 11 → Done, Phase 12 → In review.
- Save this prompt as docs/phase-prompts/phase-12-prompt.md.

## Acceptance criteria
- Release build 0 warnings; all backend, web and mobile tests pass (report counts); scripts/check.ps1 passes; check:api current.
- flutter analyze clean; debug APK builds; app runs on emulator for the three roles end to end (screenshots in docs/screenshots/phase-12/).
- Tokens only in secure storage; no secrets in repo; no tokens, device tokens or PII in logs.
- Accessibility checks pass at 2.0 text scale; light and dark themes verified.

## Git
Commit in logical steps on phase/12-mobile, e.g.:
chore: format readiness timestamps and notify maintenance shortages
feat(api): add device registration and push sender boundary
feat(mobile): add foundation, theme, API client and secure auth
feat(mobile): add attendee flows and tickets
feat(mobile): add organizer flows and QR check-in
feat(mobile): add approver flows
feat(mobile): add notifications and push groundwork
test(mobile): add unit, widget and integration tests
docs: document mobile app
Push: git push -u origin phase/12-mobile

## Completion report
1. Summary with screenshots
2. Packages added (Flutter and .NET)
3. Files created/changed (grouped)
4. Commands and results; test counts
5. Acceptance checklist with evidence
6. What the human must do — exact commands (this phase adds migration 5, so include the neon-setup.ps1 steps)
7. Not completed / not verified
8. Deviations with reasons
9. Risks for Phase 13 (AI service)
