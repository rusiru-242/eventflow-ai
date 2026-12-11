# EventFlow AI — AI Service

Internal FastAPI + LangGraph service. Only the EventFlow API calls it, and it never gets database credentials.

```bash
py -3.12 -m venv .venv            # Windows (macOS/Linux: python3.12 -m venv .venv)
.venv/Scripts/activate            # macOS/Linux: source .venv/bin/activate
pip install -e ".[dev]"
uvicorn app.main:app --reload --port 8000

ruff check . && mypy app && pytest
```

Configuration (all optional in Phase 01): `BACKEND_BASE_URL`, `SERVICE_SHARED_SECRET`, `LLM_PROVIDER`, `LLM_API_KEY`, `LLM_MODEL`.
