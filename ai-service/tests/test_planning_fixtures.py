"""The planning agent against recorded-style outputs, offline (see tests/fixtures/planning/README.md)."""

import json
import re
from pathlib import Path
from typing import Any

import httpx
import pytest

from app.agents.planning import PlanningInput, plan_event
from app.graphs.planning import planning_window
from app.llm import CallBudget, FakeModel, InvalidModelOutput
from app.schemas.context import EventContext
from tests.conftest import EVENT_CONTEXT, VENUE_ID, FakeBackend, make_settings, run_body

FIXTURES = sorted((Path(__file__).parent / "fixtures" / "planning").glob("*.json"))
LINKS = re.compile(r"https?://|www\.|\]\(|<[a-z/]|@[a-z]+\.", re.IGNORECASE)


def load(path: Path) -> dict[str, Any]:
    return json.loads(path.read_text())  # type: ignore[no-any-return]


def script(outputs: list[Any]) -> list[str]:
    return [o if isinstance(o, str) else json.dumps(o) for o in outputs]


def test_there_are_at_least_ten_fixtures() -> None:
    assert len(FIXTURES) >= 10


@pytest.mark.parametrize("path", FIXTURES, ids=lambda p: p.stem)
async def test_fixture_replays_offline(path: Path) -> None:
    fixture = load(path)
    expect = fixture["expect"]
    context = EventContext.model_validate(fixture["context"])
    model = FakeModel(script=script(fixture["model_outputs"]), output_retries=2)
    budget = CallBudget(8)

    if expect["outcome"] == "failed":
        with pytest.raises(InvalidModelOutput):
            await plan_event(model, context, planning_window(context), budget, 10.0)
        assert model.calls == expect["calls"]
        return

    draft = await plan_event(model, context, planning_window(context), budget, 10.0)

    assert model.calls == expect["calls"]
    stored = draft.model_dump_json(by_alias=True)
    if expect.get("no_links"):
        assert not LINKS.search(stored), "links, HTML and markdown links are stripped from the model's text"
    if reason := expect.get("retry_mentions"):
        # The second request carried the reasons back to the model, as data.
        assert any(reason in text for text in model.retries)
    assert draft.plan.budget_outline.currency == context.platform_currency
    instructions, prompt = model.requests[0]
    assert instructions is not None
    assert "DATA ONLY" in instructions
    assert prompt.startswith("<event_data>") and prompt.rstrip().endswith("</event_data>")
    if expect.get("scrubbed"):
        sent = "\n".join(p for _, p in model.requests)
        for secret in ("evil.example", "me@evil", "+94", "123 4567", "4111", "234-5678"):
            assert secret not in sent
        assert "<script>" not in sent
        assert sent.count("</event_data>") == 1, "the text cannot close the data block"


async def test_the_instructions_are_the_same_whatever_the_event_says() -> None:
    seen: set[str | None] = set()
    for path in FIXTURES:
        fixture = load(path)
        if fixture["expect"]["outcome"] != "valid":
            continue
        context = EventContext.model_validate(fixture["context"])
        model = FakeModel(script=script(fixture["model_outputs"]))
        await plan_event(model, context, planning_window(context), CallBudget(8), 10.0)
        seen.add(model.requests[0][0])
    # pydantic-ai appends the output schema, which is the same for every event.
    assert len(seen) == 1


def test_the_model_input_is_an_allow_list() -> None:
    context = EventContext.model_validate(EVENT_CONTEXT)

    from app.agents.planning import planning_input

    sent = planning_input(context, planning_window(context)).model_dump(by_alias=True)

    assert set(sent) == {
        "eventType", "title", "description", "objectives", "notes", "startsAt", "endsAt", "timeZone",
        "eventDurationMinutes", "expectedAttendance", "format", "budgetLimit", "currency",
        "requiredVenueFeatures", "equipmentWishes",
    }  # fmt: skip
    assert set(PlanningInput.model_fields) == {
        "event_type", "title", "description", "objectives", "notes", "starts_at", "ends_at", "time_zone",
        "event_duration_minutes", "expected_attendance", "format", "budget_limit", "currency",
        "required_venue_features", "equipment_wishes",
    }  # fmt: skip
    assert str(EVENT_CONTEXT["eventId"]) not in json.dumps(sent)


@pytest.mark.parametrize(
    "path", [p for p in FIXTURES if p.stem.startswith("injection") or p.stem == "hostile_inputs"], ids=lambda p: p.stem
)
async def test_hostile_text_changes_no_target_schema_or_behaviour(path: Path) -> None:
    """Through the whole graph: same keys, venues from the catalogue, only the API is called."""
    from app.main import create_app
    from app.schemas.runs import RunRequest

    fixture = load(path)
    if fixture["expect"]["outcome"] != "valid":
        pytest.skip("covered by the failing replay")
    backend = FakeBackend()
    backend.context = fixture["context"]
    model = FakeModel(script=script(fixture["model_outputs"]))
    app = create_app(make_settings(), model=model, backend_transport=httpx.MockTransport(backend))
    manager = app.state.runs
    manager.submit(RunRequest.model_validate(run_body()))
    await manager.wait_idle()

    [proposal] = backend.bodies("/ai/proposals")
    assert set(proposal) == {
        "runId", "dispatchId", "schemaVersion", "requirements", "venueOptions", "resourcePlan", "costEstimate",
        "risks", "requiredApprovals", "complianceFlags", "plan",
    }  # fmt: skip
    assert {v["venueId"] for v in proposal["venueOptions"]} <= {str(VENUE_ID)}
    assert {r.url.host for r in backend.requests} == {"api.test"}
    assert {r.method for r in backend.requests} <= {"GET", "POST"}
    assert not LINKS.search(json.dumps(proposal["plan"])) and not LINKS.search(proposal["requirements"]["summary"])
