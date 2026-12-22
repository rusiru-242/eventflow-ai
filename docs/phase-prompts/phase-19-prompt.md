# EventFlow AI — Phase 19: Deployment and CI/CD

(Reconstructed from the owner's Phase 19 prompt as received; wording condensed, scope and rules preserved.)

## Git
git switch main && git pull && git switch -c phase/19-deployment
All commits go to phase/19-deployment; push it at the end. The human opens the PR, waits for CI, merges with "Create a merge commit" (never squash) and tags `phase-19`.

## Owner decisions
- Hosting: a Docker-based PaaS (target Render; keep everything provider-neutral so Railway/Fly.io stay possible). Single instance for v1.0, web as a static site.
- E-mail: Resend (HTTP API) as the production sender. No domain yet: sending must work as soon as a verified sender/domain is configured; until then the system runs safely.
- AI in production: launches rule-based (AI_PROVIDER=fake or AI service disabled); Gemini switchable later by configuration only. The free Gemini tier stays refused in Production. A paid-tier switch needs only env/secret changes.
- Push notifications (FCM): not in v1.0; documented as v1.1.
- Database: Neon production branch (already created). The human applies the schema with `scripts/db/neon-setup.ps1`.

## Hard rules
Never connect to Neon; never read or print secrets or user-secrets; never put any secret in a file, workflow, Dockerfile, blueprint or doc (placeholders and "set in the host dashboard").
Do not run neon-setup.ps1, set-gemini-key.ps1, set-dev-secrets.ps1, run-ai-service.ps1 (the human runs them). Stop only processes you started; check C: free space first (stop under 5 GB);
delete only your own scratch files and containers. No web access: for host-specific syntax use what you know, keep it simple, and list in the report what could not be verified.

## Scope
1. Containers: production Dockerfiles for the API (multi-stage, non-root, health check, PORT, no dev settings), AI service, static web build (nginx variant); `.dockerignore` everywhere; run locally against a throwaway Postgres; migrations NOT applied at startup in Production (fail fast with a clear message).
2. Production config: env vars only, all listed in docs/DEPLOYMENT.md (required/optional, placeholder, service); refuse to start on unsafe config (JWT key, dev defaults, Development CORS, free AI tier, missing service secret, missing connection strings) + tests.
3. Reverse proxy: ForwardedHeaders with trusted proxies, HTTPS/HSTS behind the proxy, client IP for rate limiting/audit, explicit cookie decision across web/API origins, documented and tested; if the cross-site cookie flow cannot work, propose the alternative and tell the user before changing the auth design.
4. E-mail: Resend sender behind the existing abstraction (timeout, retries with backoff, no secret in logs, failures into the outbox retry path, never block a request); RESEND_API_KEY, sender address and name; without a sender the app starts and reports e-mail DISABLED; tests with a fake HTTP handler; document SPF/DKIM/DMARC.
5. Data protection keys persist across restarts/deploys; document single-instance limits (SignalR, in-memory rate limiter); no backplane.
6. Production indexes: the Phase 18 indexes come from the migration; add an optional CONCURRENTLY runbook and a `jit=off` note.
7. No demo seed in Production; a safe one-time way to create the first SystemAdministrator (CLI, hidden password, never logged), tested.
8. Blueprint `render.yaml` (API, AI service, web; env var names; secrets `sync:false`; health check paths; auto-deploy after CI); private networking API↔AI; the AI service not public.
9. CI/CD: deploy workflow only on tags/main after required checks; builds images; deploy hook stored as a GitHub secret name; post-deploy smoke script (usable by hand); minimal permissions; actionlint clean; nothing deploys from a PR.
10. Ops docs: docs/DEPLOYMENT.md (Neon schema → host secrets → deploy → first admin → smoke → e-mail later), docs/RUNBOOK.md (rollback, restore, rotations, incidents), observability notes, free-tier limits flagged "to be verified on the host".
11. Web: build-time API base URL, CSP and security headers on the static host, source-map policy, cache headers, SPA fallback.
12. Mobile: API base URL via dart-define for release builds; release signing not done; documented.
13. Docs: PROJECT_PROGRESS, SECURITY (production section), SYSTEM_ARCHITECTURE (deployment view), ADR 0013, this prompt.

## Acceptance
Images build and run locally; production refuses unsafe config (tests); Resend sender tested with fakes and degrades safely without a key; no secrets anywhere (leak scan + gitleaks); all existing suites pass and the real-api script is green; actionlint clean; PR CI green. Be honest about what only the real host can verify.
Report: what was built, env vars and which are secrets, the cookie/CORS decision, what the human must do and in what order, what is unverified, test counts.
