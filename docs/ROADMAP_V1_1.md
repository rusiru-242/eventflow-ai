# Roadmap: version 1.1 and later

Ordered by value. Nothing here is in 1.0.

## Features
1. **Push notifications (FCM).** Implement the sender behind the existing push boundary, device token cleanup on failure, background delivery on Android (and iOS with APNs). Needs a Firebase project owned by the team.
2. **Custom domain, real e-mail sender.** Verify the domain with Resend (SPF, DKIM, DMARC), turn on e-mail, run the mailbox checks in the manual checklist. Unlocks mobile deep links (Android App Links, iOS Universal Links).
3. **Budget agent fix kinds:** "cheaper alternative" (swap an item or venue for a cheaper candidate) and "shift categories" (move money between lines within the limit). Both stay backend-generated and human-applied.
4. **Accepted AI proposals into real tables:** agenda, tasks, venue criteria, equipment needs.
5. **Store release of the mobile app:** upload key, store listing, app icon set, iOS build, crash reporting.
6. **Payments** for paid tickets (provider choice first), refunds, invoices.
7. **Sitemap and SEO** for the public site; sign-in session list; per-user export limits.

## Scaling the platform beyond one instance
- Shared rate-limit store (Redis or the database).
- SignalR backplane (Redis or Azure SignalR).
- Persist job status; run background jobs in a dedicated worker.
- `CREATE INDEX CONCURRENTLY` migration path for large databases.
- Persisted, rotated data-protection keys in a managed secret store (today: database).
- Read replicas for reporting; connection pooling review under load (see [PERFORMANCE_REPORT.md](PERFORMANCE_REPORT.md)).

## Dependency majors deferred in 1.0
| Package | Held at | Why | Revisit when |
|---|---|---|---|
| `Serilog.AspNetCore` | 10.x | 11 pulls `System.Text.Json` 11.0.0: flagged vulnerable (NU1903, fails the build) and aimed at .NET 11 | A release that depends on a patched `System.Text.Json`, or when the API moves to .NET 11 (LTS decision) |
| `@tanstack/react-table` | 8.x | 9 removes `useReactTable`/`getCoreRowModel`; every table needs a rewrite; only a deprecated `/legacy` shim remains | A scheduled UI task: port the shared table composite once, then each screen |
| `pydantic-ai-slim` | `>=1.0,<2` | 2.x changes output repair, 15 repaired-output fixture tests fail | Port the repair fixtures to the 2.x behaviour, re-run the red-team tests |
| `permission_handler` (mobile) | 12.0.1 | 13.x needs Android platform 37 (compileSdk) | Install the platform on the build machine and CI, then rebuild and test on a device |
| TypeScript | 6.0.x | typescript-eslint does not support 7 yet | typescript-eslint adds TS 7 support |
| `openapi-typescript` peer | override to TS 6 | peer declares TS 5 | Upstream peer range update |

## Hardening and quality
- Move required checks into branch protection (security, real-api, coverage workflows).
- A scheduled staging QA run using [QA_STAGING.md](QA_STAGING.md) with the writes flag, reporting to the team.
- Load test against the deployed host; review Neon `jit=off` and pool sizing with real numbers.
- Real screen-reader audit by a person; user research on the organizer wizard.
