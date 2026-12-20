# Deployment

How EventFlow AI runs in production (v1.0: one instance per service), step by step. Provider-neutral where possible; the
blueprint [render.yaml](../render.yaml) is the Render version. Decisions and reasons: [ADR 0013](adr/0013-deployment-and-cookie-cors-model.md).
Operations (rollback, restore, key rotation, incidents): [RUNBOOK.md](RUNBOOK.md).

No secret value is ever stored in the repository, a workflow, a Dockerfile or a blueprint. Every value below is a placeholder; real
values are set in the host dashboard (or GitHub secrets) by you.

## 1. Topology

```
 browser ──https──> eventflow-web  (nginx: static app, same-origin proxy of /api /hubs /health) ──private──> eventflow-api ──private──> eventflow-ai
 mobile  ──https──────────────────────────────────────────────────────────────────────────────> eventflow-api (public URL)
                                                                                               eventflow-api ──TLS──> Neon (PostgreSQL)
```

- The **gateway** (`frontend/Dockerfile`) serves the built web app and forwards `/api/`, `/hubs/` and `/health/` to the API over the host's private
  network. The browser sees one origin, so the refresh cookie stays first-party (why: ADR 0013).
- The **API** (`backend/Dockerfile`) is the only component that talks to the database. It never applies migrations.
- The **AI service** (`ai-service/Dockerfile`) has no database access and no public URL. It authenticates to the API with a service token.
- Images run as non-root, have health checks, listen on `$PORT`, and contain no development settings.

## 2. First deployment, in order

1. **Schema (you, locally).** Run `scripts/db/neon-setup.ps1 -SkipDemo` against the Neon **production** branch (see [NEON_SETUP.md](NEON_SETUP.md)).
   **`-SkipDemo` is essential:** without it the wizard also creates demo users with a shared password. It applies all 10 migrations (including `DataProtectionKeys`),
   creates the runtime role `eventflow_app`, grants it table privileges and seeds the *reference* rows (roles, categories …) only. Take a Neon backup branch first (RUNBOOK §3).
   Use the runtime role's pooled connection string (Neon console, role `eventflow_app`) as `ConnectionStrings__DefaultConnection`.
2. **Create the services.** Render: New > Blueprint > this repository. The dashboard asks for every `sync: false` variable (section 3).
   Use the web service's public URL (it is known after the first create; set `App__PublicWebUrl`, `Cors__AllowedOrigins__0` and
   `VITE_API_BASE_URL` to it, then redeploy the API and rebuild the web service).
3. **Wait for green health.** `eventflow-api` starts only when the schema is current; if not, its log says
   *"The database schema is missing or out of date … The API never applies migrations"* and the deploy fails (by design).
4. **Create the first administrator** (once; never in a file or a log): from a machine with the repository's API image or build, with the
   **owner** connection string of the production database in an environment variable of that shell only:
   ```bash
   export ConnectionStrings__MigrationsConnection='<owner connection string>'      # shell only; not saved anywhere
   docker run --rm -it -e ConnectionStrings__MigrationsConnection <your-registry>/eventflow-api create-admin \
       --email you@example.org --first-name Ada --last-name Admin     # asks for the password twice, hidden
   # or, without Docker:  dotnet run --project backend/src/EventFlow.Api -- create-admin --email … --first-name … --last-name …
   ```
   Exit codes: 0 created, 1 failure, 2 invalid input / weak password, 3 an administrator already exists (nothing changed). The password
   is never an argument, never printed, never audited. `--password-stdin` reads one line from a pipe (for automation that already holds a secret store).
   Further staff are created in the web app (Admin > Users).
5. **Smoke test:** `scripts/deploy/smoke.sh https://<web-url>` (add the API URL as a second argument when it is on another origin;
   `SMOKE_EMAIL` / `SMOKE_PASSWORD` also checks a real sign-in). A free instance may be asleep: `SMOKE_WAIT=300 SMOKE_TIMEOUT=60`.
6. **E-mail, later** (section 6): set `RESEND_API_KEY` and `EMAIL_FROM_ADDRESS` on the API and redeploy. Until then the admin overview shows
   *E-mail delivery: DISABLED*, registration and password reset answer 503, and notification e-mails wait in the outbox (not lost).
7. **CI/CD** (section 8): create the GitHub secrets/variables, then protect `main` with the required checks.

## 3. Environment variables

`S` = secret (set only in the host dashboard / secret store). "Required" = the API (or service) refuses to start in Production without it.

### API (`eventflow-api`)
| Variable | Required | S | Example (placeholder) | Notes |
|---|---|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | yes | | `Production` | set by the image |
| `PORT` | host | | `10000` | the API binds `0.0.0.0:$PORT` |
| `ConnectionStrings__DefaultConnection` | yes | S | `Host=<neon-pooled-host>;Database=<db>;Username=eventflow_app;Password=<pw>;SSL Mode=Require` | the **runtime** role, not the owner |
| `ConnectionStrings__MigrationsConnection` | no (only for `create-admin`/`seed`, run by you) | S | owner role | never set on the running service |
| `Jwt__SigningKey` | yes | S | ≥ 32 random bytes | placeholders and low-entropy keys are refused |
| `Jwt__Issuer`, `Jwt__Audience` | yes | | `eventflow-api`, `eventflow-clients` | names containing docker/localhost/dev/test are refused |
| `Qr__SigningKey` | yes | S | ≥ 32 random bytes, different from the JWT key | |
| `App__PublicWebUrl` | yes | | `https://<web-host>` | https, not local; used in e-mail links |
| `Cors__AllowedOrigins__0` (`__1` …) | yes | | `https://<web-host>` | https only, no localhost, no wildcard |
| `ForwardedHeaders__KnownNetworks` / `__KnownProxies` | yes (or `__AllowNoTrustedProxies=true`) | | `10.0.0.0/8,172.16.0.0/12,192.168.0.0/16,fc00::/7` | the proxies whose `X-Forwarded-*` are trusted; not "everything" |
| `AiService__BaseUrl` | optional | | `http://eventflow-ai:10000` | unset = AI features answer "unavailable" |
| `AiService__SharedSecret` | with `BaseUrl` | S | ≥ 32 random bytes | equals `SERVICE_SHARED_SECRET` of the AI service; differs from JWT/QR keys |
| `AiService__PreviousSharedSecret` | rotation only | S | | see RUNBOOK |
| `RESEND_API_KEY` | optional | S | `re_…` | with `EMAIL_FROM_ADDRESS` enables e-mail |
| `EMAIL_FROM_ADDRESS` | optional | | `no-reply@<verified-domain>` | must be set together with the key |
| `EMAIL_FROM_NAME` | optional | | `EventFlow` | |
| `Email__BaseUrl`, `__Timeout`, `__MaxAttempts`, `__RetryBaseDelay`, `__RetryMaxDelay` | optional | | `https://api.resend.com/`, 10 s, 4 … | Resend endpoint (https), per-attempt timeout (1–60 s), tries (1–10) |
| `Auth__RefreshCookie__SameSite` / `__Domain` | optional | | `Strict` (default) | only for a topology with sibling subdomains (ADR 0013); `None` forces `Secure` |
| `Https__RedirectEnabled` | optional | | `false` | the host's edge already redirects; enable only if it does not |
| `Startup__RequireCurrentSchema` | optional | | default `true` in Production | fail fast when migrations are missing |
| `Swagger__Enabled`, `Seed__Demo`, `Seed__DemoUserPassword` | must stay unset/false | | | Production refuses them |
| `Jobs__<Name>__…` | optional | | | background job cadence; defaults are fine |

### AI service (`eventflow-ai`)
| Variable | Required | S | Example | Notes |
|---|---|---|---|---|
| `ENVIRONMENT` | yes | | `Production` | any value except `Development` counts as production |
| `PORT` | host | | `10000` | |
| `BACKEND_BASE_URL` | yes | | `http://eventflow-api:10000` | private URL of the API |
| `SERVICE_SHARED_SECRET` | yes | S | ≥ 32 random bytes | same value as the API's `AiService__SharedSecret` |
| `AI_PROVIDER` | optional | | `fake` (launch) / `gemini` | `fake` = rule-based fallbacks only |
| `AI_PROVIDER_TIER` | with gemini | | `paid` | `free` + `gemini` is **refused** in Production |
| `GOOGLE_API_KEY`, `GEMINI_MODEL` | with gemini | S (key) | | switching on Gemini is configuration only |
| `AI_*_BUDGET`, `AI_DAILY_REQUEST_CAP`, `GEMINI_*`, `RUN_*`, `MAX_CONCURRENT_RUNS`, `LOG_LEVEL` | optional | | | see `.env.example` |

### Web gateway (`eventflow-web`)
| Variable | When | Example | Notes |
|---|---|---|---|
| `VITE_API_BASE_URL` | **build time** | `https://<web-host>` | the gateway's own public URL (same origin). The Docker build refuses a non-https URL; baked into the JavaScript, so a change needs a rebuild. Not a secret. |
| `API_UPSTREAM` | run time | `http://eventflow-api:10000` | private URL the gateway forwards to |
| `PORT` | run time | `10000` | default 8080 |

### Mobile
Release builds take the API URL at build time: `flutter build apk --release --dart-define=API_BASE_URL=https://<api-or-gateway-host>`
(`mobile/lib/core/env/env.dart` has no default). **Release signing is not set up** (no keystore, store listings, icons or iOS build): the
owner creates the keystore and keeps it out of the repository. The mobile app sends the refresh token in the request body
(`X-Client: mobile`), so cookies do not apply to it. Push notifications (FCM) are **not in v1.0** (planned v1.1).

## 4. Configuration is refused when unsafe

In Production the API checks its configuration before it builds anything and stops with a list of **setting names** (never values):
missing or short/placeholder JWT or QR key, dev-looking issuer/audience, missing connection string, empty/non-https/localhost CORS origins, non-https
`App:PublicWebUrl`, AI secret missing/short/equal to another key, Swagger enabled, demo seeding configured, no trusted proxies, invalid
cookie or e-mail options. The AI service refuses a missing backend URL or secret and `gemini` on the free tier. A missing schema stops the API
(section 2, step 3). Tests: `Deployment/*` in the unit and integration projects, `tests/test_production_config.py`.

## 5. Reverse proxy, HTTPS, client IP

- The platform edge terminates TLS and redirects http to https. The gateway forwards `X-Forwarded-For` (one client address) and
  `X-Forwarded-Proto`; the API honours them only from `ForwardedHeaders__KnownNetworks/KnownProxies`. The correct client IP feeds rate limiting and audit.
- HSTS is sent by the API (outside Development) and by the gateway when the forwarded protocol is https.
- Which address ranges Render's proxy uses **must be verified on the host**: if rate-limit buckets all show one address, or the audit `ip` is a
  private address, the range is wrong. Do not set it to "everything".

## 6. E-mail (Resend) and domain verification

There is no domain yet, so e-mail ships **off**. When you have one:
1. Create a Resend account and add the domain; publish the DNS records Resend shows: **SPF** (TXT, includes Resend's sender), **DKIM** (TXT/CNAME selector records),
   and a **DMARC** TXT at `_dmarc.<domain>` — start with `v=DMARC1; p=none; rua=mailto:<mailbox>` and tighten to `quarantine` after reports look clean.
2. Create an API key limited to sending; set `RESEND_API_KEY` (secret) and `EMAIL_FROM_ADDRESS=no-reply@<domain>` on the API; redeploy.
3. Check: the admin overview shows *E-mail delivery: configured*; request a password reset for yourself.
Behaviour: HTTP API with a per-attempt timeout, retries with backoff on timeouts/network errors/429/5xx, one idempotency key per mail,
no key in logs. Notification e-mails go through the outbox (retry, then dead-letter, visible in the admin health). Account e-mails
(confirmation, reset) are queued in memory (tokens are deliberately not stored in the database) and a failed send is counted as *failed* in the
admin overview; the user can request a new one.

## 7. Data protection keys and single-instance limits

Data-protection keys (they protect the e-mail confirmation/reset tokens) are stored in the database (`data_protection_keys`, migration 10),
so restarts and redeploys keep them. They are stored unencrypted: anyone who can read the database can already read everything that matters.

v1.0 is **one API instance**. What changes when you scale out:
- SignalR has no backplane: a live notification reaches only connections on the same instance (REST stays correct). Add Redis/Azure SignalR first.
- The rate limiter is in memory per instance (limits multiply by the instance count).
- The account-e-mail queue and job status are per instance. Recurring jobs elect one leader through advisory locks, so they stay correct.
- Free-tier instances sleep when idle; the first request after a pause takes tens of seconds (to be verified on the host).

## 8. CI/CD

- `docker-images.yml`: builds the three images on every relevant PR/push (no push, no deploy).
- `deploy.yml`: runs only for a `v*` tag or by hand. It waits for the commit's check runs to be green, rebuilds the images, calls the Render
  **deploy hooks**, then runs `scripts/deploy/smoke.sh`. It never runs for a pull request. Render also deploys `main` itself once its checks pass (`autoDeployTrigger: checksPass`);
  turn that off in `render.yaml` if you want tags to be the only path.
- GitHub **secrets** (names): `RENDER_DEPLOY_HOOK_API`, `RENDER_DEPLOY_HOOK_AI`, `RENDER_DEPLOY_HOOK_WEB` (Render > service > Settings > Deploy Hook).
  GitHub **variables**: `PRODUCTION_WEB_URL`, optional `PRODUCTION_API_URL`. Environment `production` (optional required reviewers).
- Make the required checks of ADR 0012 *required* in the branch protection of `main` (backend, frontend, ai-service, mobile, real-api, security, docker-images).
- Local rehearsal of the production images against a throwaway database: `scripts/deploy/prod-sim.sh up|smoke|down`.

## 9. Web hosting details

- Build: `VITE_API_BASE_URL` from the build environment, no hard-coded localhost. **Source maps are not published** (`build.sourcemap: false`):
  stack traces in the browser are minified; client errors are not sent anywhere in v1.0.
- Headers (CSP with `frame-ancestors 'none'`, nosniff, Referrer-Policy, X-Frame-Options, Permissions-Policy) are generated from `frontend/security-headers.ts`
  into `dist/_headers` (static hosts that read it, e.g. Netlify/Cloudflare Pages) and `dist/security-headers.conf` (the nginx gateway).
- Cache: `/assets/*` (content-hashed) is `public, max-age=31536000, immutable`; `index.html` is `no-cache`; unknown paths fall back to `index.html` (SPA).
- A **static-site** variant (no gateway) works only when the web and API share a registrable domain or the refresh cookie is configured for it (ADR 0013).

## 10. Production indexes (large databases)

The three Phase 18 indexes are created by migration 9 with `CREATE INDEX IF NOT EXISTS`, inside the migration transaction, which blocks writes on those tables while
they build. That is instant on a fresh or small database. On a large live one, build them without the lock **before** applying migration 9 (the migration then finds them
and skips them). Run each statement on its own (`CONCURRENTLY` cannot run inside a transaction), with the owner role:
```sql
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_audit_logs_occurred_at_id ON audit_logs (occurred_at DESC, id DESC);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_events_starts_at_id ON events (starts_at DESC, id) WHERE deleted_at IS NULL;
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_budget_items_live_amount ON budget_items (budget_id) INCLUDE (amount) WHERE removed_at IS NULL;
```
If a concurrent build fails it leaves an INVALID index: `DROP INDEX CONCURRENTLY <name>;` and repeat. Also set `jit = off` for the application role
(`ALTER ROLE eventflow_app SET jit = off;`): the API's queries are short and JIT compilation only adds latency on small hosts.

## 11. What is unverified

Written without access to the host's documentation or a real deployment: Render blueprint field names and plan names (private services may have no free plan),
private-network hostnames and the default port 10000, Render's proxy address ranges, WebSocket behaviour and idle timeouts on the free tier,
deploy-hook URL behaviour, Resend delivery and DNS, a GitHub Actions run of the two new workflows (actionlint is clean), and cold-start times.
Verified locally: the three images build, start as non-root, answer their health checks, the API refuses an unmigrated database and unsafe config,
the gateway proxies `/api`, `/health` and WebSocket paths, `create-admin` works end to end, and `smoke.sh` passes against that stack.
