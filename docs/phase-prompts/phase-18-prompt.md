# EventFlow AI — Phase 18: Testing, Security and Performance Hardening

## Git (do this first)
git switch main && git pull && git switch -c phase/18-hardening
All commits go to phase/18-hardening. Follow CLAUDE.md. Never commit to main. Never connect to Neon; never read or print secrets (Gemini key, user-secrets, .env, tokens). Never ask me to paste secrets into chat. Do not run set-gemini-key.ps1, set-dev-secrets.ps1, run-ai-service.ps1 or neon-setup.ps1; I run those. Never kill processes you did not start. Complete the WHOLE scope below, including every verification, before the final report; stop early only if blocked by something that needs me. Check free space on C: before heavy work and stop if under 5 GB; delete only your own scratch files and containers.

## Objective
Make the whole platform trustworthy before deployment: a systematic test and security review with findings FIXED (not just listed), performance baselines with evidence, CI that actually runs everything that matters, and honest reports. No new product features. No live Gemini calls by you (I run live checks).

## Part A — Deferred items from earlier phases (separate commits)
1. Real-API Playwright specs run in CI (Postgres service container, migrations/seed, API with Fake AI provider, AI service with Fake model, web; all real-api-*.spec.ts; caching, time budget, artifacts, no secrets). Fix repeatability (fresh database per run, login rate-limit handling); run three times in a row locally.
2. Phase 17 follow-up: write the AI-provenance audit row of "Apply fix" in the SAME transaction as the budget change; test that a failure after the budget change cannot lose provenance (fault injection).
3. Timing-based tests hunt (sleeps, wall clock, shared static state, order dependence); make deterministic; run the full backend integration suite 5 times in a row.
4. Settings concurrency: If-Match/ETag (xmin) on PUT /settings with 412 flow and UI handling; tests.
5. Mobile follow-ups: integration tests for the live-notification path where feasible; text-scale 2.0 and TalkBack-semantics assertions; docs/QA_MANUAL_CHECKLIST.md. Do not claim device checks you did not do.
6. docker compose up: run the full local stack on a throwaway setup, fix, document. Verify mobile CI from the latest run logs if accessible.
7. Seed fragility: demo seed demand independent of absolute dates where feasible, or document and test the coupling.

## Part B — Security review (find, fix, prove)
1. Authorization matrix generated from openapi/v1.json: every endpoint x every role (Guest, Attendee, EventOrganizer, VenueManager, ResourceManager, EventApprover, SystemAdministrator, service identity); fail CI when a new endpoint has no declared expectation; object-level (IDOR) checks.
2. Authentication: refresh rotation/reuse, lockout, security stamp, expiry, tampered/alg-none/wrong-audience JWTs, service vs human tokens, cookie flags/CSRF, mobile X-Client, password policy, reset-token single use/expiry, enumeration resistance.
3. Input/output: SQL injection probes, mass assignment, oversized payloads, XSS in user-controlled fields (web and e-mail), CSV formula injection, open redirect, path traversal, SSRF.
4. Web hardening: CSP, HSTS, X-Content-Type-Options, frame-ancestors, Referrer-Policy, Permissions-Policy, CORS exactness, cookie attributes; table of results; fix gaps.
5. AI red team against all four agents with hostile text in every untrusted field; closed-set ids only, no model numbers, no URLs/HTML in stored text, no authority change, no secret/prompt leakage, no extra notifications, budgets and per-event cap hold; provider errors never expose key or prompts.
6. Supply chain: npm audit, dotnet list package --vulnerable, pip-audit, pub advisory, secret scanning over full history and per PR, license check, SBOM artifact, Dependabot/renovate; every finding fixed or documented.
7. Logging and privacy: scan logs of a real-stack run for tokens, keys, passwords, e-mail addresses, prompts, raw model output; fix leaks.
8. Rate limits and abuse: login, register, forgot-password, QR check-in, exports, AI endpoints; 429 carries Retry-After and the UI handles it.
Deliver docs/SECURITY_REVIEW.md: each check, method, result, severity, fix commit, residual risk. Nothing "secure" without evidence.

## Part C — Performance
1. Backend hot queries on a larger throwaway dataset with EXPLAIN (ANALYZE, BUFFERS); indexes/N+1 fixes with before/after; any schema change in migration 9+ safe for Neon (CONCURRENTLY outside a transaction), called out; pool settings and pooled vs direct assumptions.
2. API load test (lightest tool) against the real stack with Fake AI: p50/p95/p99, errors, throughput at several concurrency levels; first bottleneck; double-booking stress test (venue holds, equipment) and registration capacity/waitlist race.
3. SignalR connection and fan-out test, reconnect, backplane assumptions (backplane is Phase 19).
4. Web Lighthouse (performance, accessibility, best practices, SEO), bundle budget < 500 kB, code splitting, TanStack Query settings.
5. Mobile startup/jank sanity on the emulator, with limits stated.
6. AI service concurrency/timeouts/memory/graceful shutdown with the Fake model.
7. Neon cold start, pool settings, background-job polling cost.
Deliver docs/PERFORMANCE_REPORT.md; state what was measured locally vs hosting-dependent.

## Part D — Test suite quality
1. Coverage reports (coverlet, vitest, pytest-cov); tests for untested critical paths; sensible CI thresholds.
2. Mutation-style spot checks on key classes.
3. Property/boundary tests (state machine, overlap, budget rounding numeric(14,2), time zones/DST).
4. Accessibility: axe on every route for all roles in CI, keyboard-only critical journeys, contrast light/dark.
5. Cross-browser smoke (Chromium, Firefox, WebKit) if disk allows.
6. Contract tests: openapi/v1.json vs real responses; AI proposal contract v1 frozen.
7. Final flake budget: run the CI-equivalent twice locally.

## Documentation
docs/TEST_REPORT.md, docs/SECURITY_REVIEW.md, docs/PERFORMANCE_REPORT.md, docs/QA_MANUAL_CHECKLIST.md (device and live Gemini items, live-checks for all four agents and the guided workflow), update SECURITY.md, SYSTEM_ARCHITECTURE.md, ADRs for significant decisions, PROJECT_PROGRESS (Phase 17 Done, Phase 18 In review, what is left for 19–20). Save this prompt as docs/phase-prompts/phase-18-prompt.md.

## Acceptance criteria
- Release build 0 warnings; ALL suites pass with counts: backend unit + integration, web unit + Playwright (mock and real-API), mobile, ai-service; scripts/check.ps1 passes; check:api current.
- Real-API specs run in CI and passed three consecutive times; integration suite passed five consecutive times.
- Authorization matrix covers every endpoint and role with object-level tests; gaps fixed.
- Dependency audits, secret scan, license check and SBOM in CI; every finding has a decision.
- Log-leak scan clean; AI red-team suite passes.
- Performance report with before/after; double-booking stress test clean.
- Findings fixed or explicitly deferred with severity and reason.
- Any migration minimal, safe, tested, called out (I then run neon-setup.ps1).

## Git
Commit in logical steps grouped by part. Push: git push -u origin phase/18-hardening

## Completion report
1. Summary 2. Packages/tools added 3. Files (grouped) 4. Commands, results, test counts, repetition results 5. Acceptance checklist with evidence 6. Security findings table 7. Performance numbers 8. What the human must do 9. Not completed/not verified, deviations 10. Risks for Phase 19
