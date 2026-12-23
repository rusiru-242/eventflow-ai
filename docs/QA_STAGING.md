# QA on a deployed host

An automated suite that checks a **deployed** EventFlow (the Render web gateway, or any host you name) the way each role uses it. It is read-only by default.
It lives in `frontend/e2e/qa/` (Playwright + API calls) with wrappers in `scripts/qa/` (`qa.sh`, `qa.ps1`).

## Safety rules built in
- The suite refuses to run unless the host of `QA_BASE_URL` is listed in `QA_ALLOWED_HOSTS` (comma list of `host[:port]`).
- Without `QA_ALLOW_WRITES=1` it only reads and signs in. With it, it creates and then cleans up data named `QA <run id>`.
- Passwords are random, written once to `%TEMP%\eventflow-qa\credentials.json` (owner-only, refused inside a git work tree), never printed, never in the report.
  The report scrubs them from every text artifact. Nothing here is a secret you have to type.
- QA accounts can never be deleted (audit rows reference them). "Cleanup" locks them out for good and revokes their sessions. Their audit rows stay.
- Never run the **write** mode against a database with real customers' data unless you accept QA events appearing (cancelled/deleted afterwards) in it.

## Steps (production-like staging, run by a human)
1. Build the API once: `cd backend && dotnet build src/EventFlow.Api -c Release`; `cd ../frontend && npm ci && npx playwright install chromium`.
2. In ONE shell (never in a file) set the owner connection string of the database under test and name its host again as a guard:
   ```powershell
   $env:ConnectionStrings__MigrationsConnection = '<owner connection string>'   # from your own password manager; do not paste it anywhere else
   $env:QA_DB_HOST = '<database host name from that string>'
   $env:QA_BASE_URL = 'https://<your web gateway host>'
   $env:QA_ALLOWED_HOSTS = '<your web gateway host>'
   ```
3. `.\scripts\qa\qa.ps1 users-create` (or `scripts/qa/qa.sh users-create`): creates 7 accounts (attendee, organizer, two approvers, venue manager, resource manager, administrator).
   It stops if the host does not match `QA_DB_HOST` or if a credentials file already exists.
4. Read-only run: `.\scripts\qa\qa.ps1 run`. Takes about 3 minutes (sign-ins are paced because the API allows 10 sign-ins a minute per address).
5. Full run with the role flows: `$env:QA_ALLOW_WRITES = '1'; .\scripts\qa\qa.ps1 run`. The e-mail/notification wait can add up to 60 s.
6. Clean up and disable the accounts: `.\scripts\qa\qa.ps1 cleanup` (needs `QA_ALLOW_WRITES=1`). It cancels or deletes the QA events, deletes the QA venue and equipment, deactivates the QA policy, then locks the QA accounts and deletes the credentials file.
   An event rejected during cleanup stays as `Rejected` (a final state); that is expected.
7. Clear the owner connection string: `Remove-Item Env:ConnectionStrings__MigrationsConnection`. Open the report: `%TEMP%\eventflow-qa\report\report.md` (screenshots next to it). Send that file back; it has no secrets.

## What it checks
- **Smoke:** health/ready/ping tell nothing about configuration; public events; 401 for anonymous callers and a clean 404 problem; no demo accounts; Swagger off; security headers; the web shell, CSP, SPA fallback, cached hashed assets, no source maps, no `localhost` in the bundle; a console-clean public page.
- **Roles (UI):** each role signs in, lands in its portal, sees exactly its navigation, every entry renders with no console error or 5xx.
- **Gateway:** the refresh cookie is first-party, HttpOnly, `SameSite=Strict`, path-limited and survives a reload; SignalR negotiates and handshakes through the gateway; HSTS on https; (writes) a burst gets 429 with `Retry-After`.
- **Flows (writes):** administrator creates a venue and assigns a manager and a high-value two-approval policy; resource manager adds equipment; organizer creates an event with tickets, venue search, hold, equipment, budget, budget check, equipment proposal, submit; approver approves (the organizer cannot decide their own request); venue and resource managers confirm; organizer schedules and publishes; attendee registers, gets a QR ticket, cancels and is notified; a budget over 1,000,000 needs two different approvers; administrator reads users, audit logs, settings, overview, system health and AI usage; non-admins get 403.

## Not covered (needs a person or a device)
Real e-mail delivery, the live AI provider, the phone app, push notifications, screen readers. See `docs/QA_MANUAL_CHECKLIST.md` and `docs/ai-service/live-checks.md`.

## Proving it locally
`SIM_PG_PORT=55440 scripts/deploy/prod-sim.sh up` starts the production images. Its web image points at `https://sim.example.test`, so for a local run rebuild the bundle with
`VITE_API_BASE_URL=http://localhost:18080` (the Dockerfile refuses non-https on purpose) and serve it from the same nginx image, then use `QA_ALLOWED_HOSTS=localhost:18080` and the sim's superuser string
(`Host=localhost;Port=55440;Database=eventflow;Username=postgres;Password=<pgpw in $SIM_DIR/secrets>`, `QA_DB_HOST=localhost`).
