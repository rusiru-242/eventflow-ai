# EventFlow AI — Phase 13: AI Service Foundation (Python / FastAPI / LangGraph / Pydantic AI)

## Git (do this first)
git switch main && git pull && git switch -c phase/13-ai-foundation
All commits go to phase/13-ai-foundation. Follow CLAUDE.md. Never commit to main. Never connect to Neon; never read or print secrets. Never ask me to paste API keys into chat.

## Context
Read CLAUDE.md, docs/PROJECT_PROGRESS.md, docs/SYSTEM_ARCHITECTURE.md, docs/SECURITY.md, docs/API_DOCUMENTATION.md, ADR 0003 and ADR 0004 (AI API contract v1, frozen: planning requests saved, other AI endpoints return 501 ai-not-enabled until Phases 13–17), DATABASE_DESIGN (ai_* tables, ai_proposals immutability trigger EF004, outbox, idempotency keys), and the existing /ai-service skeleton from Phase 01.

## Housekeeping (separate commits)
1. Fix the flaky timing-based test SecurityStampTests.Role_change_rejects… (the 2-second cache window): make it deterministic (inject a clock / cache invalidation instead of sleeping). Do not weaken the assertion.
2. Verify tags phase-01 … phase-12 exist.
3. PROJECT_PROGRESS: Phase 12 → Done, Phase 13 → In review; assign "physical-device, TalkBack, 2.0 text scale on emulator, live approval notification watch" to Phase 18.

## Phase objective
Build the foundation every AI phase needs, WITHOUT calling a real LLM yet: the Python service skeleton, a provider-agnostic model layer with a deterministic Fake model, service-to-service authentication, the job/outbox pattern for long-running planning runs with progress and retries, and the backend side that creates runs and receives proposals. Agents (Planning, Venue, Resource, Budget&Compliance) arrive in Phases 14–17. Agents only PROPOSE; the backend validates deterministically; a human approver is required before execution (unchanged rule).

## Part A — Backend (ASP.NET Core)
- AI run lifecycle: ai_workflow_runs (or the existing equivalent tables from DATABASE_DESIGN — reuse, do not duplicate) with statuses Queued → Running → AwaitingReview / Failed / Cancelled, progress (step name, percent), attempt count, last error (sanitised), correlation id. State transitions live in Domain; endpoints thin; xmin concurrency.
- Dispatch: when a planning request is saved (contract v1), enqueue a run through the outbox; a background dispatcher calls the AI service over HTTP with retries and backoff, idempotency key per run, timeout, circuit-breaker-style failure counting. In Development the dispatcher respects the existing "background jobs disabled except outbox" rule.
- Service authentication (backend ↔ AI service): short-lived signed service tokens (HS256 or asymmetric — choose and record in a new ADR 0005), audience/issuer checked, key from configuration (user-secrets / env), never in the repo or logs; a dedicated machine identity with its OWN minimal permission set (e.g. ai.read_context, ai.submit_proposal) — it is NOT a human role and cannot approve or execute anything. Key rotation documented. Extend scripts/dev/set-dev-secrets.ps1 to generate the dev service key (never print it).
- Context API for the AI service (read-only, scoped, minimal PII — no attendee names or emails, only what planning needs): GET /ai/context/events/{id}, venues availability search, equipment availability, budget rules. The AI service reaches data ONLY through these endpoints, never the database.
- Proposal intake: POST /ai/proposals (service identity only): validates payload against a versioned schema, stores into ai_proposals (immutable after insert, EF004), links to the run, sets run → AwaitingReview, writes outbox notification to the organizer and the approver audience (add NotificationCatalog entries; the catalog/router consistency test must stay green).
- Run endpoints for humans: GET /ai/runs (own events for organizers, all with ai.monitor), GET /ai/runs/{id} (status, progress, proposals), POST /ai/runs/{id}/cancel, POST /ai/runs/{id}/retry (failed only). Permission-checked; audited.
- Endpoints that still belong to later phases keep returning 501 ai-not-enabled.
- Tests: state machine; dispatcher retry/backoff/idempotency; service token validation (wrong audience, expired, wrong key, human token rejected on service endpoints, service token rejected on human endpoints); proposal immutability; permission sweep × roles + service identity; outbox/catalog consistency; context API returns no attendee PII; no secrets or tokens in logs.
- Regenerate openapi/v1.json (additive changes only; keep contract v1 compatibility), keep check:api green.

## Part B — AI service (Python 3.12, FastAPI, LangGraph, Pydantic AI)
- Structure: app/api (routes, deps), app/core (config via pydantic-settings, logging, security), app/llm (provider interface), app/graphs (LangGraph workflows), app/agents (placeholders), app/clients (typed backend API client), app/schemas (Pydantic models mirroring the proposal schema, versioned).
- Provider-agnostic model layer: a single interface; implementations: FakeModel (deterministic, scripted outputs for tests and demos) and a Gemini provider stub.
- The first real provider will be Google Gemini (via Pydantic AI's Google provider). In this phase add only the Gemini provider stub class and its config names (API key setting name, model name setting, timeout, max output tokens, per-run call budget), documented with names only. It must raise "not configured" when no key is present. Do NOT add a key, do NOT make any network call to Google, and do NOT hardcode a model name as a default that ships to production (model name comes from configuration).
- Add a config switch AI_PROVIDER=fake|gemini (default fake). Startup must fail fast with a clear message if gemini is selected but no key is configured.
- NO real LLM calls and NO API keys required anywhere in this phase.
- Service auth: verify the backend's service token on every request (issuer, audience, expiry, signature); reject everything else with 401/403; health endpoints (/health/live, /health/ready) unauthenticated and free of internal details.
- Run endpoint: POST /v1/runs accepts a run request (idempotent by key), starts a LangGraph workflow in the background, reports progress by calling back the backend (progress + final proposal through the typed client with the service token). The workflow for now is a skeleton graph with the planned node names (collect context → plan → check venue → check resources → check budget → assemble proposal) wired to the Fake model, so the whole pipeline is exercised end to end.
- Guardrails: structured output validated by Pydantic (reject and retry up to N times on invalid output, then fail the run with a sanitised error); per-run timeout, step budget and call budget; prompt-injection posture documented (event data is untrusted input: never treated as instructions, never allowed to select tools or change targets); no tool can write anywhere except POST /ai/proposals; logs never contain tokens, prompts with personal data or keys.
- Observability: structured JSON logs with correlation id, request id propagated from the backend, basic metrics endpoint or log counters (document the choice).
- Docker: Dockerfile (non-root, slim, pinned base), .dockerignore; compose service for local dev wired to the backend; no secrets baked into images.
- Tests (pytest): auth (valid/invalid/expired/wrong audience), idempotency, graph happy path with FakeModel, invalid-model-output retry then failure, timeout, callback error handling, AI_PROVIDER=gemini without a key fails fast, no secret leakage in logs; ruff + mypy/pyright clean; CI workflow for the AI service updated (lint, types, tests).

## Cross-service verification (real, throwaway Postgres + running API + running AI service, FakeModel)
Organizer submits a planning request in the web UI → run is queued → dispatcher calls the AI service → progress updates appear → a proposal is stored → organizer and approver receive the notification live → the proposal is visible read-only (no execution path exists yet). Also verify: wrong token rejected, retry after the AI service was down, cancel.

## Web / mobile
- Web: an AI run status panel on the organizer event page (status, progress, retry/cancel, link to proposal when ready, honest wording that proposals are demo output from the Fake model — label them clearly). Admin AI workflows page: replace ComingSoon with a run monitor (ai.monitor): list, filters, detail with progress and errors. Update e2e/mock-api.ts; axe clean; Lighthouse accessibility ≥ 90 on the new pages; chunks stay under 500 kB.
- Mobile: no screens this phase; make sure regenerated API types do not break the app (flutter analyze and tests pass).

## Documentation
- ADR 0005 (service authentication, machine identity, token format and rotation), docs/SYSTEM_ARCHITECTURE.md (run lifecycle sequence, dispatch, callbacks), docs/SECURITY.md (service identity, prompt-injection posture, no direct DB access, minimal PII to the AI provider), docs/API_DOCUMENTATION.md, docs/DATABASE_DESIGN.md if tables changed, an ai-service README (run locally with FakeModel, config names, how Gemini will be plugged in during Phase 14).
- Save this prompt as docs/phase-prompts/phase-13-prompt.md.

## Acceptance criteria
- .NET Release build 0 warnings; all backend, web, mobile and AI tests pass (report counts); scripts/check.ps1 passes; check:api current; the flaky test passes 20 runs in a row.
- The cross-service flow works end to end with FakeModel, including failure, retry and cancel paths.
- No real LLM call, no API key anywhere; no secrets, tokens or personal data in logs, images or the repo.
- The service identity cannot approve, execute or call human endpoints; human tokens cannot call service endpoints.
- If a migration was added, say so clearly (the human then runs neon-setup.ps1).

## Git
Commit in logical steps on phase/13-ai-foundation, each compiling on its own where possible, e.g.:
test: make security stamp test deterministic
feat(api): add ai run lifecycle and service authentication
feat(api): add ai context, proposal intake and run endpoints
feat(ai): add service skeleton, auth and provider-agnostic model layer
feat(ai): add run workflow skeleton with fake model and callbacks
feat(web): add ai run panel and admin run monitor
test: add cross-service end-to-end flow
docs: add ADR 0005 and document ai foundation
Push: git push -u origin phase/13-ai-foundation

## Disk space note
Check free space on C: before building Docker images; stop and tell me if under 5 GB. Stop only processes you started. Do not delete anything outside this repository.

## Completion report
1. Summary (screenshots in docs/screenshots/phase-13/)
2. Packages added (Python, .NET, web)
3. Files created/changed (grouped)
4. Commands and results; test counts; flaky test run results
5. Acceptance checklist with evidence
6. What the human must do — exact commands (including any Neon migration via neon-setup.ps1)
7. Not completed / not verified
8. Deviations with reasons
9. Risks for Phase 14 (Planning agent with Gemini)
