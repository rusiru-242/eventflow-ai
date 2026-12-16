"""The workflow end to end with the Fake model, its limits and its failures."""

import asyncio
import io
import json
import logging
from typing import Any
from uuid import UUID

import httpx
import pytest

from app.core.logging import JsonFormatter
from app.graphs.runner import KeyReused
from app.llm import FakeModel, LanguageModel
from app.llm.fake import demo_plan
from app.main import create_app
from app.schemas.runs import RunRequest
from tests.conftest import EQUIPMENT_ID, SECRET, VENUE_ID, FakeBackend, api_token, make_settings, run_body

VALID = json.dumps(
    {
        **demo_plan(
            {"expectedAttendance": 80, "eventDurationMinutes": 240, "budgetLimit": "1000.00", "currency": "LKR"}
        ),
        "summary": "Scripted summary.",
    }
)


async def run(backend: FakeBackend, model: LanguageModel | None = None, **settings: Any) -> RunRequest:
    app = create_app(make_settings(**settings), model=model, backend_transport=httpx.MockTransport(backend))
    manager = app.state.runs
    manager._client._retry_delays = (0.0, 0.0)
    request = RunRequest.model_validate(run_body())
    manager.submit(request)
    await manager.wait_idle()
    return request


def progress(backend: FakeBackend) -> list[dict[str, Any]]:
    return backend.bodies("/progress")


async def test_happy_path_reports_every_step_and_submits_a_proposal_from_real_context(backend: FakeBackend) -> None:
    request = await run(backend)

    reported = [(p["step"], p["state"]) for p in progress(backend)]
    assert [step for step, state in reported if state == "Running"] == [
        "collect_context",
        "plan",
        "check_venue",
        "check_resources",
        "check_budget",
        "assemble_proposal",
    ]
    [proposal] = backend.bodies("/ai/proposals")
    assert proposal["dispatchId"] == str(request.dispatch_id)
    assert proposal["schemaVersion"] == "1.0"
    assert proposal["venueOptions"][0]["venueId"] == str(VENUE_ID)
    assert proposal["venueOptions"][0]["window"] == {"from": "2027-06-01T12:00:00Z", "to": "2027-06-01T16:00:00Z"}
    assert proposal["resourcePlan"][0] == {
        "equipmentId": str(EQUIPMENT_ID),
        "quantity": 6,
        "window": proposal["venueOptions"][0]["window"],
        "alternatives": [],
        "shortage": 2,
    }
    assert proposal["costEstimate"]["total"] == "1200.00"
    assert {f["code"] for f in proposal["complianceFlags"]} == {"OVER_BUDGET", "RULES_NOT_EVALUATED"}
    assert "Fake model" in proposal["requirements"]["summary"]
    assert all(r.headers["X-Request-ID"] == "req-123" for r in backend.requests)
    assert all(r.headers["Authorization"].startswith("Bearer ") for r in backend.requests)


async def test_the_only_writes_are_progress_and_the_proposal(backend: FakeBackend) -> None:
    """Event text asks to delete things: it is data, and there is nothing that could act on it."""
    await run(backend)

    writes = {r.url.path.split("/api/v1/ai/")[1].split("/")[0] for r in backend.requests if r.method != "GET"}
    assert writes == {"runs", "proposals"}
    assert all(r.method in ("GET", "POST") for r in backend.requests)


async def test_invalid_output_is_retried_and_then_accepted(backend: FakeBackend) -> None:
    model = FakeModel(script=["not json", VALID])

    await run(backend, model)

    assert model.calls == 2
    assert backend.bodies("/ai/proposals")[0]["requirements"]["summary"] == "Scripted summary."


async def test_output_that_stays_invalid_fails_the_run_without_quoting_it(backend: FakeBackend) -> None:
    model = FakeModel(script=["SENSITIVE-garbage"] * 5, output_retries=2)

    await run(backend, model)

    assert model.calls == 3
    failure = progress(backend)[-1]
    assert failure["failRun"] is True
    assert failure["step"] == "plan"
    assert failure["error"] == "The model did not return valid output."
    assert not backend.bodies("/ai/proposals")


async def test_the_call_budget_limits_retries(backend: FakeBackend) -> None:
    model = FakeModel(script=["bad"] * 5, output_retries=2)

    await run(backend, model, run_call_budget=1)

    assert model.calls == 1
    assert progress(backend)[-1]["error"] == "The run used all of its model calls."


async def test_the_step_budget_stops_the_graph(backend: FakeBackend) -> None:
    await run(backend, run_step_budget=2)

    assert progress(backend)[-1]["error"] == "The run exceeded its step budget."


async def test_a_run_that_takes_too_long_is_failed(backend: FakeBackend) -> None:
    class SlowModel(FakeModel):
        async def generate(self, *args: Any, **kwargs: Any) -> Any:
            await asyncio.sleep(5)

    await run(backend, SlowModel(), run_timeout_seconds=0.2)

    assert progress(backend)[-1]["error"] == "The run exceeded its time limit."


async def test_callbacks_are_retried_after_server_errors(backend: FakeBackend) -> None:
    backend.fail["/progress"] = [(500, ""), (503, "")]

    await run(backend)

    assert len(backend.bodies("/ai/proposals")) == 1


async def test_a_refused_callback_fails_the_run_with_a_safe_message(backend: FakeBackend) -> None:
    backend.fail["/ai/proposals"] = [(422, "details that stay private")]

    await run(backend)

    assert progress(backend)[-1]["error"] == "The EventFlow API refused a request (HTTP 422)."


async def test_an_unreachable_api_is_survived(backend: FakeBackend) -> None:
    backend.fail["/api/v1/ai"] = [(500, "")] * 50

    await run(backend)

    assert not backend.bodies("/ai/proposals")


async def test_a_cancelled_run_stops_quietly(backend: FakeBackend) -> None:
    backend.fail["/progress"] = [(409, '{"type":"urn:eventflow:problems:run-not-active"}')]

    await run(backend)

    assert len(backend.requests) == 1


async def test_a_dispatch_is_executed_once(backend: FakeBackend) -> None:
    app = create_app(make_settings(), backend_transport=httpx.MockTransport(backend))
    body = run_body()
    headers = {"Authorization": f"Bearer {api_token()}", "Idempotency-Key": UUID(body["dispatchId"]).hex}
    async with httpx.AsyncClient(transport=httpx.ASGITransport(app=app), base_url="http://ai.test") as client:
        first = await client.post("/v1/runs", json=body, headers=headers)
        second = await client.post("/v1/runs", json=body, headers=headers)
        wrong_key = await client.post("/v1/runs", json=body, headers={**headers, "Idempotency-Key": "x"})
    await app.state.runs.wait_idle()

    assert first.json()["duplicate"] is False
    assert second.json()["duplicate"] is True
    assert wrong_key.status_code == 400
    assert len(backend.bodies("/ai/proposals")) == 1
    with pytest.raises(KeyReused):
        app.state.runs.submit(RunRequest.model_validate({**body, "runId": str(UUID(int=1))}))


async def test_logs_hold_no_tokens_secrets_or_event_text(backend: FakeBackend) -> None:
    stream = io.StringIO()
    handler = logging.StreamHandler(stream)
    handler.setFormatter(JsonFormatter())
    app_logger = logging.getLogger()
    backend.fail["/progress"] = [(500, "")]
    app = create_app(make_settings(log_level="DEBUG"), backend_transport=httpx.MockTransport(backend))
    app_logger.addHandler(handler)
    try:
        app.state.runs._client._retry_delays = (0.0,)
        app.state.runs.submit(RunRequest.model_validate(run_body()))
        await app.state.runs.wait_idle()
    finally:
        app_logger.removeHandler(handler)

    text = stream.getvalue()
    assert "run_finished" in text
    assert '"request_id": "req-123"' in text
    for secret in [SECRET, "Bearer ", "eyJ", "Jazz night", "jazz evening"]:
        assert secret not in text
