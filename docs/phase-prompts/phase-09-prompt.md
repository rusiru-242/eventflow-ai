# EventFlow AI — Phase 09: Public Website & Attendee Portal (+ Notifications)

## Git (do this first)
git switch main && git pull && git switch -c phase/09-public-attendee
All commits go to phase/09-public-attendee. Follow CLAUDE.md. Never commit to main. Never connect to Neon; never read or print secrets.

## Context
Read CLAUDE.md, docs/PROJECT_PROGRESS.md, docs/UI_DESIGN_SYSTEM.md (tokens, components, how to add a page, PortalPage component field), docs/API_DOCUMENTATION.md, docs/SECURITY.md (CSP), docs/SYSTEM_ARCHITECTURE.md (outbox, jobs, lock order), and the existing frontend (portal config, ComingSoon pages, typed hooks for events/registrations/tickets, api-client, auth store, e2e/mock-api.ts). Backend: Outbox, job framework, ApprovalReminderJob (it finds the last reminder via the outbox payload), notifications/notification_preferences/device_tokens/contact_messages tables.

## Phase objective
Guests and attendees can do everything in their area against the real API, and the platform delivers notifications (in-app live + email in development) from the outbox queued since Phase 05. No mocked data in production code.

## Part A — Backend

### A1. Outbox dispatcher (notifications delivery)
- OutboxDispatcherJob using the job framework: claims batches with FOR UPDATE SKIP LOCKED (design §5.7), processes each message, sets processed_at on success, increments attempts with exponential backoff via next_attempt_at on failure, stores a sanitized last_error, gives up after a configurable max attempts (dead-letter state = processed_at stays null, attempts ≥ max; expose a count in logs/health). NEVER delete outbox rows in the dispatcher (the approval reminder job relies on them).
- Low-latency and Neon-friendly: after a transaction that writes outbox rows commits, signal the dispatcher in-process (a Channel/semaphore "kick") so delivery is near-immediate; keep a slow fallback poll for retries and other instances (Development default 10 minutes, other environments 30 s). Document why (Neon scale-to-zero). The dispatcher is ENABLED in Development (kick-driven); other jobs stay disabled there.
- Handlers map each existing message type to recipients and channels: event.cancelled, registration.cancelled, registration.promoted, reservation.held/confirmed/released/expired/cancelled, allocation.held/confirmed/released/expired, approval.requested (all users holding the required role except the organizer), approval.decided (organizer), approval.reminder, event.scheduled. Unknown types → logged and marked failed (not dropped silently).
- Channels: InApp (notifications row + SignalR push) and Email (IEmailSender: Development logs a rendered message without secrets; NotConfigured elsewhere fails clearly and is retried later). Respect notification_preferences (channel × type, with "*" wildcard; defaults: InApp on, Email on for approval.* and registration.* and event.cancelled).
- Simple text/HTML email templates per type (no external template engine needed), with deep links built from a configured App:WebBaseUrl.
- Add a retention job CleanupProcessedOutbox: deletes processed rows older than 30 days (configurable, never less than 7 days so reminders still deduplicate), batch-limited; disabled in Development by default.
- Check the approval reminder payload query with EXPLAIN against a realistic row count; if it seq-scans, add a migration with a suitable expression/partial index and explain it.

### A2. Notifications API and SignalR
- GET /notifications?unread=true&page&pageSize (own only), GET /notifications/unread-count, POST /notifications/{id}/read, POST /notifications/read-all.
- GET/PUT /me/notification-preferences (list of { channel, type, enabled }; validated types).
- SignalR hub /hubs/notifications: JWT auth (access_token query string allowed ONLY for the hub path), user-scoped groups, server → client events notificationCreated and unreadCountChanged. Rate-limit/size limits sensible. Works with credentialed CORS for the configured origins.

### A3. Other endpoints needed by the UI
- POST /contact (anonymous, rate limited 3/min/IP, validation, stores contact_messages; honeypot field for bots; no email sending required).
- GET /events/{id}/approvals (event owner or events.read_any): the organizer's view of approval requests and decisions for their event (needed in Phase 10).
- GET /me/dashboard (authenticated): counts and next items for the attendee dashboard (upcoming registrations, ticket count, waitlist entries, unread notifications) — one call.
- Make sure GET /events/public returns everything the listing needs (category name, starts/ends, time zone, venue city if a Confirmed reservation exists — add it if missing; no organizer email).

### A4. Backend tests
Dispatcher: each message processed exactly once with two instances in parallel (loop); retry/backoff and max attempts; kick triggers delivery without waiting for the poll; preferences respected per channel; unknown type marked failed; rows never deleted by the dispatcher; retention job keeps ≥ 7 days. SignalR: unauthenticated connection rejected; a user receives only their own notifications (two test clients). Notification endpoints ownership. Contact rate limit and honeypot. Organizer approvals list ownership. Dashboard counts. Permission sweep for all new endpoints × 6 roles.

## Part B — Frontend (replace ComingSoon pages for Phase 09 with real pages)

Use the design system components; every page has loading, empty, error and success states; responsive (test at 375 px, 768 px, 1280 px); accessible (labels, focus, keyboard). Lazy-loaded routes. No sample data.

### Public website (PublicLayout)
- Home: hero, how-it-works (AI proposes, humans approve), feature highlights, the next 6 upcoming public events from the API, call to action. Honest copy — do not claim AI features are live yet (they arrive in Phases 13–17); describe them as part of the platform.
- Events: search box, category filter, date range, pagination via URL query params (shareable links), cards with date/time in the event's time zone and the viewer's local time, remaining seats indicator when known.
- Event details (/events/:slug): description, date/time, venue city, ticket types with price (LKR formatting), remaining seats and sales window; Register button → login with returnTo if signed out; sold out → Join waitlist.
- About, Features (static, honest), Contact (form → POST /contact, success state).
- SEO: per-page title and meta description; Open Graph tags on event details.

### Attendee portal (/app)
- Dashboard: data from GET /me/dashboard; upcoming registrations, quick links, unread notifications.
- Discover: the events listing inside the portal.
- Registration flow: choose ticket type → confirm dialog → POST with a fresh Idempotency-Key per attempt (reuse it on network retry) → success with link to the ticket; handle sold-out (offer waitlist), already-registered, sales-closed errors with clear messages.
- My registrations: list with status; cancel with confirmation (explain cancellation rules); waitlist entries with leave action.
- My tickets and ticket detail: render the QR from GET /tickets/{id}/qr client-side (add a small QR library that works under the CSP — no external requests), event info, "add to calendar" (.ics download generated client-side), offline-friendly display (keep the last QR in memory only, not localStorage).
- Notifications page: list with unread filter, mark read / mark all read, live updates via SignalR; the top-bar bell shows the live unread count (replace the placeholder).
- Profile: edit profile (PUT /me/profile), change password, notification preferences matrix.

### Frontend plumbing
- SignalR client (@microsoft/signalr) with the access token factory from the auth store; reconnect with backoff; disconnect on sign out; invalidate TanStack queries on events.
- CSP: add the API WebSocket origin to connect-src; keep script-src strict.
- Update e2e/mock-api.ts for every endpoint the UI calls.

### Frontend tests
Vitest/RTL for each page's states and the registration flow branches; SignalR client behaviour (mocked); QR rendering. Playwright (mocked API): guest browses events → event details → register prompts login → attendee registers → sees ticket with QR → cancels; sold-out → waitlist; notifications bell updates on a simulated server event; mobile viewport run of the main flow; axe scans of home, events, event details, ticket page (no serious/critical). A headless real-API check (throwaway Postgres as in earlier phases): register for a seeded published event, see the ticket, receive an in-app notification after cancelling.

## Documentation
- docs/API_DOCUMENTATION.md (notifications, hub, contact, dashboard, organizer approvals list).
- docs/SYSTEM_ARCHITECTURE.md (dispatcher design with the kick + fallback poll, handler map, SignalR).
- docs/SECURITY.md (hub auth, query-string token restriction, contact abuse protection, email content rules).
- docs/UI_DESIGN_SYSTEM.md (new page patterns).
- docs/PROJECT_PROGRESS.md: Phase 08 → Done, Phase 09 → In review; follow-ups updated.
- Save this prompt as docs/phase-prompts/phase-09-prompt.md.

## Acceptance criteria
- Release build 0 warnings; all backend, frontend (Vitest + Playwright + axe) tests pass (report counts); scripts/check.ps1 passes; check:api up to date.
- Every Phase 09 ComingSoon page is replaced by a real page; no mocked data in production code.
- Outbox messages from Phases 05–08 are delivered as in-app notifications (live) and dev emails, exactly once.
- Lighthouse accessibility ≥ 90 on Home, Events and Event details (report the scores).
- No chunk over 500 kB; no secrets; nothing sensitive in logs.

## Git
Commit in logical steps on phase/09-public-attendee, e.g.:
feat(notifications): add outbox dispatcher, handlers and retention
feat(notifications): add notifications API, preferences and SignalR hub
feat(api): add contact, dashboard and organizer approvals endpoints
feat(web): add public website pages
feat(web): add attendee portal pages and registration flow
feat(web): add live notifications and bell
test: add dispatcher, hub and attendee flow tests
docs: document notifications and attendee experience
Push: git push -u origin phase/09-public-attendee

## Completion report
1. Summary (with screenshots in docs/screenshots/phase-09/: home, events, event details, register flow, ticket with QR, notifications, mobile view)
2. Packages added
3. Files created/changed (grouped)
4. Commands and results; test counts; Lighthouse scores; bundle sizes
5. Acceptance checklist with evidence
6. What the human must do — exact commands (including applying any new migration to Neon with neon-setup.ps1)
7. Not completed / not verified
8. Deviations with reasons
9. Risks for Phase 10
