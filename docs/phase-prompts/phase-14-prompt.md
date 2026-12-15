# EventFlow AI — Phase 14: Planning Agent (first real LLM: Google Gemini)

## Git (do this first)
git switch main && git pull && git switch -c phase/14-planning-agent
All commits go to phase/14-planning-agent. Follow CLAUDE.md. Never commit to main. Never connect to Neon; never read or print secrets (including the Gemini API key and any user-secrets). Never ask me to paste an API key into chat.

## Context
Read CLAUDE.md, docs/PROJECT_PROGRESS.md, docs/SYSTEM_ARCHITECTURE.md, docs/SECURITY.md, docs/API_DOCUMENTATION.md, ADR 0003/0004/0005, the Phase 13 ai-service (app/llm provider interface, FakeModel, Gemini stub, LangGraph skeleton, backend client, schemas) and the backend AI endpoints (run lifecycle, context API, proposal intake, immutable ai_proposals). Agents only PROPOSE; the backend validates deterministically; a human approver is required before any execution (unchanged).

## Facts about the provider (verified from Google's docs; re-verify when writing docs)
- Free (unpaid) tier: Google may use submitted content to improve its products and human reviewers may read it; terms say not to submit sensitive, confidential or personal information. Paid tier does not use content to improve products. Free tier has low rate limits that apply per project (not per key), daily quota resets at midnight Pacific time, preview models are stricter.
- Pydantic AI reads the key from GOOGLE_API_KEY (GEMINI_API_KEY is accepted for compatibility). Needs the google extra (pydantic-ai-slim[google]); provider prefix 'google:'.
- Model names change often. NEVER hardcode a model name or invent one. The model name comes only from configuration; there is no default that ships. In docs, tell the human to pick a current Flash-class model from their AI Studio model list. If you have web access, you may look at Google's current model list to write accurate docs, but the code reads the name from config.

## Housekeeping (separate commits)
1. Verify tags phase-01 … phase-13 exist and PROJECT_PROGRESS shows Phase 13 Done, Phase 14 In review.
2. Run monitor: seeded demo workflows that show "Not started" must be labelled clearly as sample/seed definitions, not runs.
3. Add a regression test that GET endpoints and the run monitor never return prompt text or provider raw responses.

## Phase objective
Replace the FakeModel with real Gemini output for the PLANNING agent only: given an organizer's planning request, produce a structured, validated planning proposal (agenda/session outline, task checklist with relative timing, venue criteria for Phase 15, equipment needs as categories and rough quantities for Phase 16, a budget outline in LKR for Phase 17, risks and assumptions). Venue, Resource and Budget agents stay Fake/skeleton nodes until Phases 15–17. FakeModel remains the default for tests and CI; CI never calls Google and never needs a key.

## Part A — Safety and cost guardrails (build these FIRST, with tests)
1. Provider tier guard: new config AI_PROVIDER_TIER=free|paid (default free). With tier free: the service refuses to run unless ENVIRONMENT is Development AND AI_ALLOW_UNPAID_TIER_DATA=true is set explicitly; refuse in any other environment with a clear sanitised error. Document that free tier must only ever see demo/seed data.
2. Outbound data minimisation: build the model input ONLY from an allow-listed set of fields (event type, title, description, dates, expected attendees, budget limit, currency, preferences, venue/resource category names). Never include user ids, names, e-mail addresses, phone numbers, tokens, or internal ids that are not needed. Add a scrubber for free-text fields that redacts e-mail addresses, phone numbers and long digit strings, with unit tests.
3. Cost and quota controls (config, all names documented): max output tokens, per-run call budget (already exists; enforce), per-run timeout, a process-wide daily request cap (AI_DAILY_REQUEST_CAP), a simple in-process concurrency limit, and backoff with jitter on 429 / 5xx, honouring Retry-After if present, with a hard maximum of retries. When the cap or quota is exhausted the run fails with a clear user-facing reason ("AI quota reached, try later"), never a retry storm. Log token counts and latency per call; never log prompts, responses or the key.
4. Prompt-injection posture (implement and test, not just document): the system prompt is fixed in code; all event/organizer text is passed as clearly delimited DATA and the prompt says it must never be treated as instructions; the model gets NO tools and cannot choose URLs, endpoints, recipients or targets — the graph fetches context deterministically from the backend context API; output is only structured data validated by Pydantic; free-text fields in the output are length-limited and stripped of URLs, HTML and markdown links before storage; any field that fails validation fails the run (after limited retries).
5. Key handling: key comes only from environment (GOOGLE_API_KEY) populated by the run script from user-secrets; never in the repo, images, compose files, logs, error messages or exception traces. Add a test that provokes a provider error and asserts the key value never appears in logs or in the stored error.

## Part B — Planning agent (ai-service)
- Pydantic AI agent with a typed output model = proposal schema v1 (versioned; reuse and extend app/schemas; additive changes only). Use structured output; low temperature from config.
- Real Gemini provider class replaces the stub behind the existing interface: constructed from config (model name, timeout, max tokens, temperature); selecting AI_PROVIDER=gemini without a key or without a model name fails fast at startup with a clear message; AI_PROVIDER=fake stays default.
- LangGraph: the "plan" node uses the Planning agent; other nodes remain as they are. Add node-level progress updates (percent + step name) to the backend as already designed.
- Output post-validation in the service (schema, ranges, dates inside the requested window, currency LKR, budget outline not exceeding the stated limit by more than a configured tolerance, quantities non-negative and bounded) with up to N repair retries that feed the validation error back as data, then fail cleanly.
- Deterministic evaluation set: at least 10 recorded request/response fixtures (synthetic events: conference, wedding, workshop, concert, corporate dinner, tiny meetup, large festival, invalid/hostile inputs, injection attempts, empty description). Tests replay recorded model outputs through a fake transport so CI is offline; include injection fixtures proving hostile text in a title/description does not change the schema, targets or behaviour.
- Opt-in live smoke test: a pytest marker `live_gemini` that is skipped unless the human sets the key and an env flag; it runs ONE small request, asserts the output validates and prints only token counts. It must never run in CI and must refuse to run if AI_PROVIDER_TIER=free and the data is not marked as demo.
- Provide scripts: scripts/dev/set-gemini-key.ps1 — reads the key with Read-Host -AsSecureString (never echoes, never writes it to disk except into the existing user-secrets store used by run-ai-service.ps1, never prints it, supports -Remove to delete it); extend scripts/dev/run-ai-service.ps1 to export GOOGLE_API_KEY, AI_PROVIDER, model name, tier flags for the process only. Claude Code must NOT run these scripts or read the secret store; the human does.

## Part C — Backend
- Proposal schema v1 validation on POST /ai/proposals (service identity only) already exists: extend with the planning sections. Deterministic business validation in the backend before storing as "valid for review": dates inside the event window, quantities and amounts within bounds, currency equals the event currency (LKR), budget outline total ≤ configured tolerance, text length limits, no URLs. Store validation results (per-rule outcome) with the proposal; invalid proposals are stored as Rejected-by-validation and shown to the organizer with reasons, never applied.
- Organizer review actions (events.update on own event + ai.review permission or existing equivalent): Accept (applies ONLY validated, deterministic parts through existing domain services to the DRAFT event — e.g. agenda/session outline and draft budget lines — status unchanged, fully audited with before/after) or Reject (with reason). If an apply target does not exist yet in the schema (e.g. no agenda table), keep that section proposal-only (read-only) and report it in the completion report instead of inventing tables or adding a migration without asking.
- Nothing is executed or published by AI: approval flow, venue reservations and equipment allocations are untouched in this phase. Accepting a plan does not bypass the human approver for the event itself.
- Notifications: organizer notified when a proposal is ready or rejected-by-validation (catalog entries; consistency test green). Approvers are notified only when the event is submitted through the normal path.
- Tests: validation rules (each rule pass/fail), accept applies exactly the allowed parts and is audited, reject, permission sweep (organizer own vs other event, approver, attendee, service identity cannot accept), immutability of ai_proposals, no prompt text in API responses.
- Regenerate openapi/v1.json (additive), keep check:api green. If a migration is truly required, stop and tell me why before adding it.

## Part D — Web
- Organizer event page: the AI run panel (Phase 13) now shows the real proposal: sections (outline, tasks, venue criteria, equipment needs, budget outline, risks, assumptions), validation results with clear pass/fail per rule, Accept / Reject with confirmation and reason, clear label "AI-generated suggestion — review before accepting", provider tier banner in non-production ("Demo data only"), honest states for quota reached / failed / validation failed, retry.
- Admin run monitor: show token counts, latency, attempts, and sanitised errors; never prompts or raw responses.
- Update e2e/mock-api.ts; axe clean; Lighthouse accessibility ≥ 90 on changed pages; chunks < 500 kB.

## Verification
- Everything in CI runs with FakeModel/recorded fixtures: all suites green, no network calls to Google (add a test/guard that fails if the Google client is constructed under CI).
- Cross-service real-API check with FakeModel (as Phase 13) plus the new accept/reject and validation paths.
- Live Gemini check is done BY ME, not by you: in the completion report give exact steps (set key script, tier flags, run script, which demo event to use, what to look for). Do not attempt it.

## Documentation
- ADR 0006: LLM provider strategy (Gemini first, provider-agnostic interface, tier guard, data minimisation, cost controls, why no tools for the model).
- docs/SECURITY.md (provider data handling, free-tier restriction, key handling, prompt-injection controls), docs/SYSTEM_ARCHITECTURE.md (planning graph), docs/API_DOCUMENTATION.md, ai-service README (config names with descriptions; how to choose a model name from AI Studio; how to get and set the key safely; quotas), docs/PROJECT_PROGRESS.md (Phase 14 In review).
- Save this prompt as docs/phase-prompts/phase-14-prompt.md.

## Acceptance criteria
- .NET Release build 0 warnings; all backend, web, mobile and AI tests pass (report counts); scripts/check.ps1 passes; check:api current.
- CI needs no key and makes no Google calls; the live test is opt-in and skipped by default.
- Tier guard, scrubber, cost controls, injection fixtures and key-leak tests all exist and pass.
- No API key, prompt text or raw model output in the repo, logs, API responses, screenshots or error messages.
- No hardcoded model name; startup fails fast on a missing key/model when AI_PROVIDER=gemini.
- If a migration is added, say so clearly.

## Git
Commit in logical steps, e.g.:
chore: verify tags and label seed workflows
feat(ai): add tier guard, data minimisation and cost controls
feat(ai): add gemini provider and planning agent with recorded fixtures
feat(api): add planning proposal validation and accept/reject
feat(web): show planning proposals with review actions
chore(scripts): add set-gemini-key script
test: add injection, leak and live smoke (opt-in) tests
docs: add ADR 0006 and document planning agent
Push: git push -u origin phase/14-planning-agent

## Disk space note
Check free space on C: before building images; stop and tell me if under 5 GB. Stop only processes you started. Do not delete anything outside this repository.

## Completion report
1. Summary (screenshots in docs/screenshots/phase-14/ using FakeModel/fixtures)
2. Packages added
3. Files created/changed (grouped)
4. Commands and results; test counts
5. Acceptance checklist with evidence
6. What the human must do — exact commands: set the key with the script, choose a model name, set tier flags, run the live smoke test, any migration steps
7. Not completed / not verified (the real Gemini call will be unverified until I run it)
8. Deviations with reasons
9. Risks for Phase 15 (Venue agent)
