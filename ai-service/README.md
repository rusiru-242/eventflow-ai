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
| `GEMINI_API_KEY` | — | Gemini key (Phase 14). Set it in your own environment; never commit or share it |
| `GEMINI_MODEL` | — | Model name. There is deliberately no default |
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

## Plugging in Gemini (Phase 14)

`app/llm/gemini.py` is a stub: with `AI_PROVIDER=gemini` the service refuses to start without `GEMINI_API_KEY` and
`GEMINI_MODEL`, and makes no network call. Phase 14 builds a Pydantic AI Google model there
(`pydantic-ai-slim[google]`), passing the timeout and output-token limit, and reuses the output validation, retries and
call budget of `app/llm/pydantic_ai_model.py`.
