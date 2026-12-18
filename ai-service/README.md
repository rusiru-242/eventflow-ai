# EventFlow AI — AI Service

Internal FastAPI + LangGraph + Pydantic AI service. Only the EventFlow API calls it; it reads only the API's
`/api/v1/ai/context` endpoints and writes only run progress and proposals. It never gets database credentials.

In Phase 13 the only model is the **Fake model**: no LLM is called and no API key is needed. Its proposals are demo output.

## Set up and check

```bash
py -3.12 -m venv .venv            # Windows (macOS/Linux: python3.12 -m venv .venv)
.venv/Scripts/activate            # macOS/Linux: source .venv/bin/activate
pip install -e ".[dev]"
ruff check . && ruff format --check . && mypy app && pytest
```

## Run locally with the Fake model

From the repository root (Windows PowerShell):

```powershell
powershell -ExecutionPolicy Bypass -File scripts/dev/set-dev-secrets.ps1     # once: creates the service secret
dotnet run --project backend/src/EventFlow.Api --launch-profile http
powershell -ExecutionPolicy Bypass -File scripts/dev/run-ai-service.ps1      # second terminal
```

`run-ai-service.ps1` hands the secret from the API's user-secrets to the service process without printing or storing
it. In Development the API already points at `http://localhost:8000`. Then save a planning request on an event's
**AI planning** tab.

## Endpoints

| Endpoint | Auth | Purpose |
|---|---|---|
| `GET /health/live` | none | The process is up |
| `GET /health/ready` | none | 200 when the backend URL and secret are set, else 503 (no details) |
| `POST /v1/runs` | API's service token, `Idempotency-Key` = dispatch id | Accept a run (202) and execute it in the background |

## Configuration (environment variables)

| Name | Default | Meaning |
|---|---|---|
| `BACKEND_BASE_URL` | — | The EventFlow API |
| `SERVICE_SHARED_SECRET` | — | Signs and verifies service tokens (≥ 32 bytes); the API's `AiService:SharedSecret` |
| `SERVICE_SHARED_SECRET_PREVIOUS` | — | Also accepted during rotation |
| `AI_PROVIDER` | `fake` | `fake` or `gemini` |
| `GOOGLE_API_KEY` | — | Gemini key. Set by `scripts/dev/run-ai-service.ps1` for its process only; never commit, log or paste it |
| `GEMINI_MODEL` | — | Model name from AI Studio. There is deliberately no default |
| `AI_PROVIDER_TIER` | `free` | `free` or `paid`. The free tier may use prompts to improve the provider's products |
| `AI_ALLOW_UNPAID_TIER_DATA` | `false` | The free tier starts only with `ENVIRONMENT=Development` and this set to `true` (demo data only) |
| `ENVIRONMENT` | `Production` | `Development` is needed for the free tier |
| `AI_DAILY_REQUEST_CAP` | 100 | Model requests per day (resets at midnight Pacific, like Google's quotas); then runs fail with "AI quota reached, try later." |
| `AI_AGENT_DAILY_BUDGET_PLANNING` | 40 | The planning agent's share of the daily cap |
| `AI_AGENT_DAILY_BUDGET_VENUE` | 30 | The venue agent's share (Phase 15) |
| `AI_AGENT_DAILY_BUDGET_RESOURCE` | 15 | The resource agent's share (Phase 16) |
| `AI_AGENT_DAILY_BUDGET_BUDGET` | 10 | The budget agent's share (Phase 17). The four shares may not add up to more than `AI_DAILY_REQUEST_CAP` |
| `AI_MAX_CONCURRENT_CALLS` | 2 | Simultaneous model calls, shared by all agents |
| `AI_MAX_RETRIES` | 3 | Retries on 429/5xx, with exponential backoff and jitter (Retry-After is honoured) |
| `AI_BUDGET_TOLERANCE_PERCENT` | 10 | A planned total may exceed the event's budget limit by this much |
| `GEMINI_TIMEOUT_SECONDS` | 60 | Per model call |
| `GEMINI_MAX_OUTPUT_TOKENS` | 4096 | Per model call |
| `RUN_TIMEOUT_SECONDS` | 120 | Whole run |
| `RUN_STEP_BUDGET` | 20 | Graph steps per run |
| `RUN_CALL_BUDGET` | 8 | Model calls per run, retries included |
| `OUTPUT_RETRIES` | 2 | Retries after output that fails validation |
| `MAX_CONCURRENT_RUNS` | 4 | More are answered 503; the API retries |
| `LOG_LEVEL` | `INFO` | |

## How it works

`app/graphs/planning.py` is a LangGraph workflow: collect context → plan → check venue → check resources → check
budget → assemble proposal. Each step reports progress. Facts (venues, prices, stock) come from the API; the model
writes only the summary and risk notes, gets no tools and chooses no identifiers. Event text is untrusted: it is sent
as data, never as instructions.

Logs are JSON lines with `request_id` (from the API) and `run_id`. There is no metrics endpoint; each run ends with a
`run_finished` line carrying `outcome`, `duration_ms` and `llm_calls`, to be counted by the log platform. Prompts,
tokens and keys are not logged.

Accepted dispatches are kept in memory. If the service restarts during a run, the API fails the silent run after its
time limit and a person can retry it. Run one instance until that changes.

## Gemini and the planning agent (Phase 14)

`AI_PROVIDER=gemini` builds a Pydantic AI Google model (`pydantic-ai-slim[google]`) in `app/llm/gemini.py`. The
service refuses to start without `GOOGLE_API_KEY` and `GEMINI_MODEL`, and the free tier needs the two guard settings
above. The model gets a fixed system prompt, the event as delimited, scrubbed data (allow-listed fields; e-mail
addresses, phone numbers, long digit runs and links removed), no tools, and must answer in the typed plan schema.
Output is cleaned (links, HTML, markdown links stripped), validated and repaired with a few retries, then checked again
by the backend.

CI never calls Google and needs no key: tests use the Fake model and hand-written fixtures in
`tests/fixtures/planning` (synthetic, not recorded from Gemini). Under `CI=true` the Google client refuses to be built.

### Choose a model name

Open Google AI Studio, pick a model that supports structured output and shows a free-tier allowance, and copy its
model id exactly. Nothing in this repository names a model; you pass it with `-Model`. Limits change, so read the
current quotas in AI Studio (Rate limits) before a demo.

### Set the key safely and start the service

```powershell
powershell -ExecutionPolicy Bypass -File scripts/dev/set-gemini-key.ps1        # hidden prompt; -Remove deletes it
powershell -ExecutionPolicy Bypass -File scripts/dev/run-ai-service.ps1 -Provider gemini -Model <model id> -AllowUnpaidTierData
```

Free-tier traffic may be used by Google, so only demo data may be planned while it is on. Use `-Tier paid` once a paid
key is in place.

### Live smoke test (opt-in, by a person)

`pytest -m live_gemini tests/test_live_gemini.py -s` with `AI_LIVE_TEST=1`, `GOOGLE_API_KEY`, `GEMINI_MODEL` and, on the
free tier, `AI_LIVE_DATA_IS_DEMO=true`, `ENVIRONMENT=Development` and `AI_ALLOW_UNPAID_TIER_DATA=true` set in your shell.
It sends one request built from invented data, prints only token counts and is never run in CI.

## Venue agent (Phase 15)

A venue run is a normal run whose request carries `venue`: the event summary, the window, the filters and the API's
closed candidate list. The service never queries a database. Its graph (`app/graphs/venue.py`) is collect candidates,
score venues (one batched model call, `app/agents/venue.py`), validate scores, submit the shortlist. The model returns
a soft fit from 0 to 5, a short reason and caveats for ids in the list only; unknown, duplicate or missing ids are fed
back for a repair retry, and the API checks them again. There is no venue-specific model setting: it uses the same
provider choice as planning, counts against `AI_AGENT_DAILY_BUDGET_VENUE`, and shares `AI_MAX_CONCURRENT_CALLS`. The
Fake model gives scripted scores, so tests and CI need no key. Fixtures: `tests/fixtures/venue` (synthetic).

The API-side settings are `AiService:MaxVenueCandidates` (10), `AiService:MaxCapacityFactor` (10) and
`AiService:DefaultBudgetSharePercent` (50). Design: [ADR 0007](../docs/adr/0007-venue-agent-and-shortlist.md).

## Resource agent (Phase 16)
Chooses catalog items for each need from the candidates the backend supplies, inside a quantity band. Graph:
`collect_needs → baseline_quantities → suggest_equipment → validate_choices → submit_resources`. Budget variable:
`AI_AGENT_DAILY_BUDGET_RESOURCE` (default 15). The Fake model is scripted (`demo_resource_answer`); fixtures live in
`tests/fixtures/resource` (synthetic). No prices are sent to the model.

## Budget agent (Phase 17)
Explains, in plain words, the budget rules that fail and ranks the closed list of candidate fixes the backend supplies. The
backend's rule engine decides compliance and recomputed every fix's effect on a copy of the budget; the model cannot add a fix,
change a rule result, say a budget is compliant or write a figure that is not in the data (the agent rejects such an answer and
the backend rejects it again). Graph: `collect_budget → explain_rules → rank_fixes → validate_advice → submit_advice`; one
batched model call, no tools, and no call at all when every rule passes. Budget variable: `AI_AGENT_DAILY_BUDGET_BUDGET`
(default 10). The Fake model is scripted (`demo_budget_answer`); fixtures live in `tests/fixtures/budget` (14, synthetic).
Budget line texts and rule names are untrusted: they are scrubbed and sent as data only.

