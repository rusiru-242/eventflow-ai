# ADR 0006: LLM provider strategy (Gemini first, behind a boundary)

- **Status:** Accepted
- **Date:** 2026-12-16
- **Phase:** 14

## Context
Phase 14 puts the first real model behind the planning agent. The project has no budget, so the first provider is
Google Gemini on the free tier of Google AI Studio. The free tier may use prompts and responses to improve Google's
products, has small daily quotas, and its limits and model names change without notice. Event text is written by
users, so it is also untrusted input. The agent may only propose; the backend validates and a person approves.

## Decision
1. **One boundary.** The agent talks to a `LanguageModel` interface (`app/llm/base.py`). Implementations: the Fake
   model (tests, CI, default) and `GeminiModel` built on Pydantic AI's Google model. A second provider means a second
   implementation, not changes to agents.
2. **Nothing about the model is hardcoded.** The model name comes only from `GEMINI_MODEL`; there is no default, and a
   test fails if a model-name literal appears in the source. The service refuses to start without a key and a name.
3. **Tier guard.** `AI_PROVIDER_TIER` is `free` by default. The free tier starts only with `ENVIRONMENT=Development`
   **and** `AI_ALLOW_UNPAID_TIER_DATA=true`, so production can never send user data to a tier that may train on it. A
   paid tier has no such restriction.
4. **Data minimisation.** The model sees an allow-listed projection of the event (type, title, description,
   objectives, notes, times, attendance, budget limit, requested features and equipment). No ids of people, names or
   contact data. A scrubber removes e-mail addresses, links, phone-like and long digit runs before the text is sent.
5. **Cost and quota controls.** Output-token cap, per-run call budget and timeout, a daily request cap (reset at
   midnight Pacific, like Google's quotas), a concurrency limit, and a hard maximum of retries with exponential backoff
   and jitter on 429/5xx that honours `Retry-After`. When the quota is the reason, the run fails with
   "AI quota reached, try later."; a person retries later.
6. **Prompt-injection posture.** A fixed system prompt; event data delimited as data; no tools; typed, structured
   output only; links, HTML and markdown links are stripped from the output; a limited number of repair retries, then
   the run fails. Output is validated again by the backend (`ProposalValidator`) with deterministic rules. A
   proposal that fails a blocking rule is stored as invalid, with reasons, and cannot be accepted.
7. **Keys.** `GOOGLE_API_KEY` reaches the process through the environment, set by `scripts/dev/run-ai-service.ps1`
   from the user-secrets store (`scripts/dev/set-gemini-key.ps1`). It is registered as a log secret, never written to
   stored errors, and the Google client refuses to be built when `CI` is set.
8. **Nothing executes.** Accepting a proposal applies only what can be applied deterministically through existing
   services (the budget outline as lines of an existing budget) to a Draft event, with an audit entry before and
   after. Agenda, tasks, venue criteria, equipment needs and assumptions stay on the proposal because no table holds
   them. No migration was needed: `Approved` on a proposal means "accepted by the organizer".

## Consequences
- CI never calls Google and needs no key; the real call is checked by a person with the opt-in `live_gemini` test.
- Fixtures are hand-written and synthetic; they test our code, not Gemini's behaviour.
- Quotas, model names and free-tier terms must be re-checked in AI Studio before each demo.
- A paid tier, a second provider or a different default is a configuration change plus, at most, one new adapter.
