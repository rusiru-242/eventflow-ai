# Runbook

Operating EventFlow AI in production. Setup: [DEPLOYMENT.md](DEPLOYMENT.md). Items marked **(verify on the host)** are written without access to
the host's documentation.

## 1. Observability

- Logs: Serilog writes compact JSON to stdout; read them in the host's log view. Every error response (ProblemDetails) carries a `traceId`; ask the user for it and search the logs for it.
  AI runs carry their own correlation id (the run id, sent to the AI service as `X-Request-ID`).
- No personal data in logs: e-mail addresses, passwords, tokens, API keys and connection strings are not logged (tests assert it for sign-in, create-admin and Resend).
- Health: `GET /health/live` (process up), `GET /health/ready` (database reachable). Admin overview > System health shows jobs, the outbox, the AI service and
  **E-mail delivery** (`DISABLED` / `configured`, sent / failed / dropped counters since start).
- Startup warnings worth knowing: "E-mail delivery is DISABLED", "No XML encryptor configured" (expected: keys are stored in the database, see DEPLOYMENT §7).

## 2. Deploy, roll back

- Deploy: push to `main` (Render auto-deploys after checks) or tag `vX.Y.Z` (`deploy.yml`).
- Roll back the application: Render > service > Events/Deploys > *Rollback* to the last good deploy (or redeploy the previous tag). **(verify on the host)**
- Roll back the database: migrations are forward-only in production. A bad migration is fixed with a new migration, or by restoring (next section).
  Always take a Neon branch before applying a new migration to production: `neon-setup.ps1` for the production branch should be preceded by a *backup branch*.

## 3. Backup and restore (Neon)

- Before each schema change: Neon console > Branches > *Create branch* from `production` (point-in-time = now). Delete it when the change is proven.
- Point-in-time restore: Neon console > *Restore* the branch to a timestamp inside the retention window (free plans keep a short window — **check the plan's retention**).
  Restoring rewinds data written after that time; announce it, then redeploy the API (nothing else caches data).
- Disaster restore into a new branch: create a branch at the timestamp, point `ConnectionStrings__DefaultConnection` at the new branch's runtime role, redeploy.
- After a restore run the smoke test and check *System health*.

## 4. Rotating secrets

| Secret | Effect of rotation | Steps |
|---|---|---|
| `Jwt__SigningKey` | every access token becomes invalid (users sign in again; refresh tokens are stored hashed and stay valid, they mint new access tokens) | set a new value (≥ 32 random bytes), redeploy the API. Do it after any suspected leak. |
| `Qr__SigningKey` | issued ticket QR codes stop validating | rotate only after a leak; attendees re-open their ticket to get a fresh code **(confirm in the ticket flow before doing this at an event)** |
| AI service token (`AiService__SharedSecret` = `SERVICE_SHARED_SECRET`) | calls between the services fail while the two differ | zero downtime: set `AiService__PreviousSharedSecret` on the API and `SERVICE_SHARED_SECRET_PREVIOUS` on the AI service to the *old* value, set the new value in both, redeploy both, then remove the *PREVIOUS* variables and redeploy |
| `RESEND_API_KEY` | e-mail fails until the new key is live | create a second key in Resend, set it, redeploy the API, delete the old key in Resend |
| `GOOGLE_API_KEY` (Gemini) | AI model calls fail | set the new key on the AI service, redeploy it, revoke the old key |
| Neon runtime password | the API cannot connect | Neon console > reset the `eventflow_app` password, update `ConnectionStrings__DefaultConnection`, redeploy at once |
| Deploy hooks | deploys from CI fail | regenerate in Render, update the GitHub secret |

## 5. Switching on Gemini (configuration only)

1. Use a **paid** Gemini tier (the free tier is refused in Production by design: free-tier prompts may be used by the provider).
2. On `eventflow-ai`: `AI_PROVIDER=gemini`, `AI_PROVIDER_TIER=paid`, `GOOGLE_API_KEY=<secret>`, optionally `GEMINI_MODEL`; keep the daily caps.
3. Redeploy the AI service. Check *System health > AI service*, run one planning request. To switch off: `AI_PROVIDER=fake` and redeploy.

## 6. Incidents

| Symptom | First checks |
|---|---|
| API deploy fails, log says *schema is missing or out of date* | the schema was not applied to this Neon branch: run `scripts/db/neon-setup.ps1` for it, redeploy |
| API deploy fails, log says *refuses to start in Production* | the list names the settings; fix them in the dashboard (values are never printed) |
| Everyone is signed out suddenly | the JWT key changed, or the instance restarted with a new key; check the deploy history |
| Sign-in works but a refresh sends users to the login page | the cookie is not first-party: the web app must call the **gateway's** origin (`VITE_API_BASE_URL`), see ADR 0013 |
| Live bell does not update | WebSocket path `/hubs/` blocked or the instance sleeps; REST still works (SignalR has no backplane, single instance) |
| Rate limiting blocks everybody / audit `ip` is private | `ForwardedHeaders__KnownNetworks` does not contain the proxy's range |
| E-mail shows DISABLED | key or sender not set, or only one of them is set (the API refuses a half configuration) |
| E-mail *failed* counter rises | Resend rejects (sender not verified, key revoked) or is down; notification mails retry from the outbox and dead-letter after the limit (health shows Degraded); read the log line (status code only, never the key) |
| First request after idle takes ~30–60 s | free instance wake-up **(verify on the host)**; paid plans do not sleep |
| Database errors "too many connections" | use Neon's pooled host in the runtime connection string; one API instance only |

## 7. Free-tier limits and costs (all to be verified on the host)

Render free web services sleep after a period without traffic and have monthly instance-hour limits; private services (the AI service) may need a paid plan;
Neon's free plan has storage, compute-hour and history-retention limits and scales to zero when idle; Resend's free plan limits mails per day/month and domains.
Check the current pricing pages before launch and before an event with real traffic.
