# Known limitations (version 1.0)

Honest list of what version 1.0 does not do or has not been proven to do. Items marked **unverified** need a person, a device or the live host: see [QA_MANUAL_CHECKLIST.md](QA_MANUAL_CHECKLIST.md). Planned work is in [ROADMAP_V1_1.md](ROADMAP_V1_1.md).

## Product
- **No push notifications when the phone app is closed.** The device registration API and sender boundary exist; delivery needs Firebase Cloud Messaging (v1.1). While the app is open, notifications are live (SignalR).
- **No e-mail until a sender is configured.** E-mail uses Resend; without a verified sender the system runs with e-mail `DISABLED` (health says so), registration by e-mail answers 503 `email-not-configured`, and notification mails retry and then dead-letter. A verified domain (SPF, DKIM, DMARC) is an owner task.
- **AI is rule-based at launch.** The four agents (planning, venue, equipment, budget) are implemented and tested with fakes and red-team cases, but **have not been run against the live provider by the assistant** (unverified). The free Gemini tier is refused in production.
- **Accepted AI proposals are partly proposal-only:** agenda, tasks, venue criteria and equipment needs are stored on the proposal but have no tables of their own. Only the budget outline is applied.
- **Fix suggestions** in the budget agent are limited to the backend's fix kinds; "cheaper alternative" and "shift categories" fixes are not offered yet.
- **Deep links** from notifications into the phone app need a custom domain (v1.1). Links open the web app.
- **Single currency (LKR) and no payments:** ticket prices are recorded; there is no payment processing.
- **No list of sign-in sessions** in the API; the app can sign out everywhere.
- **No sitemap** for the public site (`robots.txt` exists).

## Scale and operations
- **One API instance.** Rate limits, SignalR connections, job status and data-protection keys assume a single instance (keys are stored in the database). Scaling out needs a shared rate-limit store, a SignalR backplane (Redis or Azure SignalR), persisted job status and a dedicated worker for background jobs.
- **Rate limits** are per IP and per process; the attendee-export limit is per IP, not per user.
- **Free-tier hosting** sleeps when idle: the first request after a quiet period is slow. Neon cold starts add to it.
- Migrations are applied by a person (`neon-setup.ps1`), never by the app; production indexes on a very large database should be created concurrently ([DEPLOYMENT.md](DEPLOYMENT.md) section 10).
- QA accounts cannot be deleted (the audit log refers to them); they are disabled for good.

## Mobile
- **Not published to a store.** A release build runs with `--dart-define=API_BASE_URL`. Signing uses `mobile/android/key.properties` (git-ignored) when present, otherwise the debug key, which cannot be uploaded to a store. The application id `com.eventflow.eventflow_mobile` becomes permanent once published. No iOS build or signing is set up.
- **Unverified on hardware:** install, TalkBack/VoiceOver, camera QR scanning quality, haptics, startup time and scrolling smoothness. Widget tests pass at 2.0 text scale; a release APK builds.
- `permission_handler` stays on 12.x: 13.x needs Android platform 37 and its release build was not verified.

## Dependencies deliberately held back
`Serilog.AspNetCore` 11 (pulls `System.Text.Json` 11, which is vulnerable and targets .NET 11), `@tanstack/react-table` 9 (API rewrite), `pydantic-ai-slim` 2.x (breaks the repaired-output fixtures). Details and when to revisit: [ROADMAP_V1_1.md](ROADMAP_V1_1.md).

## Accessibility
Automated axe checks pass for every route and role in light and dark themes, and widget tests pass at 2.0 text scale on mobile. Screen-reader use has not been tested by a person (unverified).

## Hosting specifics not verified
Render private-network names, proxy address ranges, the blueprint and the deploy workflow were written without access to the host; verify them in Phase 20B ([DEPLOYMENT.md](DEPLOYMENT.md) section 11).
