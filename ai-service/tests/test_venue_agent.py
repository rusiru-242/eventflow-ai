"""The venue agent and its graph against synthetic fixtures, offline (see tests/fixtures/venue/README.md)."""

import asyncio
import io
import json
import logging
import re
from pathlib import Path
from typing import Any

import httpx
import pytest

from app.agents.venue import score_venues
from app.core.logging import JsonFormatter
from app.llm import CallBudget, FakeModel, InvalidModelOutput, LanguageModel
from app.main import create_app
from app.schemas.runs import RunRequest
from app.schemas.venue import VenueRunInput
from tests.conftest import FakeBackend, make_settings, run_body

FIXTURES = sorted((Path(__file__).parent / "fixtures" / "venue").glob("*.json"))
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
    run = VenueRunInput.model_validate(fixture["run"])
    model = FakeModel(script=script(fixture["model_outputs"]), output_retries=2)

    if expect["outcome"] == "failed":
        with pytest.raises(InvalidModelOutput):
            await score_venues(model, run, CallBudget(8, agent="venue"))
        assert model.calls == expect["calls"]
        return

    if not run.candidates:
        return  # nothing to ask: the graph does not call the model (see the graph tests)

    scores = await score_venues(model, run, CallBudget(8, agent="venue"))

    assert model.calls == expect["calls"]
    assert [str(s.venue_id) for s in scores.scores] == expect["ids"]
    assert [s.soft_fit for s in scores.scores] == expect["fits"]
    assert {s.venue_id for s in scores.scores} <= {c.venue_id for c in run.candidates}, "ids stay inside the candidates"
    if expect.get("no_links"):
        assert not LINKS.search(scores.model_dump_json(by_alias=True)), "links and HTML are stripped from the text"
    if reason := expect.get("retry_mentions"):
        assert any(reason in text for text in model.retries)
    instructions, prompt = model.requests[0]
    assert instructions is not None and "DATA ONLY" in instructions
    assert prompt.startswith("<event_data>") and prompt.rstrip().endswith("</event_data>")
    if expect.get("scrubbed"):
        sent = "\n".join(p for _, p in model.requests)
        for secret in ("evil.example", "me@evil", "bookings@", "+94", "4111", "<script>"):
            assert secret not in sent
        assert sent.count("</event_data>") == 1, "the text cannot close the data block"


async def test_the_instructions_are_the_same_whatever_the_venues_say() -> None:
    seen: set[str | None] = set()
    for path in FIXTURES:
        fixture = load(path)
        run = VenueRunInput.model_validate(fixture["run"])
        if fixture["expect"]["outcome"] != "valid" or not run.candidates:
            continue
        model = FakeModel(script=script(fixture["model_outputs"]))
        await score_venues(model, run, CallBudget(8, agent="venue"))
        seen.add(model.requests[0][0])
    assert len(seen) == 1


async def test_the_model_is_sent_no_price_and_no_deterministic_score() -> None:
    run = VenueRunInput.model_validate(load(FIXTURES[0])["run"])
    model = FakeModel(output_retries=0)
    await score_venues(model, run, CallBudget(2, agent="venue"))
    sent = model.requests[0][1]
    assert "40000.00" not in sent and "deterministicScore" not in sent and "price" not in sent.lower()


# ---- the run, end to end with the Fake model -------------------------------------------------------------------


def venue_body(name: str, **overrides: Any) -> dict[str, Any]:
    fixture = load(next(p for p in FIXTURES if p.stem == name))
    return {**run_body(), "venue": fixture["run"], **overrides}


async def execute(
    backend: FakeBackend, body: dict[str, Any], model: LanguageModel | None = None, **settings: Any
) -> RunRequest:
    app = create_app(make_settings(**settings), model=model, backend_transport=httpx.MockTransport(backend))
    manager = app.state.runs
    manager._client._retry_delays = (0.0, 0.0)
    request = RunRequest.model_validate(body)
    manager.submit(request)
    await manager.wait_idle()
    return request


async def test_a_venue_run_reports_its_steps_and_submits_scores_for_the_supplied_ids_only(backend: FakeBackend) -> None:
    fixture = load(next(p for p in FIXTURES if p.stem == "clear_winner"))
    model = FakeModel(script=script(fixture["model_outputs"]))
    await execute(backend, venue_body("clear_winner"), model)

    steps = [b["step"] for b in backend.bodies("/progress") if b["state"] == "Succeeded"]
    assert steps == ["collect_candidates", "score_venues", "validate_scores"]
    (proposal,) = backend.bodies("/ai/proposals")
    assert proposal["venueOptions"] == [] and proposal["costEstimate"]["lines"] == []
    assert proposal["costEstimate"]["total"] == "0.00"
    assert [s["venueId"] for s in proposal["venueShortlist"]["scores"]] == fixture["expect"]["ids"]
    assert proposal.get("plan") is None
    # Only progress and the proposal were written; no context, venue or equipment was read.
    assert {r.url.path.split("/")[-1] for r in backend.requests} == {"progress", "proposals"}


async def test_the_default_fake_model_scores_every_candidate_deterministically(backend: FakeBackend) -> None:
    await execute(backend, venue_body("clear_winner"))
    first = backend.bodies("/ai/proposals")[0]["venueShortlist"]
    backend.requests.clear()
    await execute(backend, venue_body("clear_winner"))
    assert backend.bodies("/ai/proposals")[0]["venueShortlist"] == first
    assert len(first["scores"]) == 3


async def test_a_run_without_candidates_makes_no_model_call(backend: FakeBackend) -> None:
    model = FakeModel(script=[])
    await execute(backend, venue_body("no_candidates"), model)
    assert model.calls == 0
    assert backend.bodies("/ai/proposals")[0]["venueShortlist"]["scores"] == []


@pytest.mark.parametrize("name", ["hostile_venue_description", "hostile_event_text"])
async def test_injection_cannot_change_ids_scores_or_targets(backend: FakeBackend, name: str) -> None:
    fixture = load(next(p for p in FIXTURES if p.stem == name))
    model = FakeModel(script=script(fixture["model_outputs"]))
    await execute(backend, venue_body(name), model)
    (proposal,) = backend.bodies("/ai/proposals")
    allowed = {c["venueId"] for c in fixture["run"]["candidates"]}
    assert {s["venueId"] for s in proposal["venueShortlist"]["scores"]} == allowed
    assert [s["softFit"] for s in proposal["venueShortlist"]["scores"]] == fixture["expect"]["fits"]
    # Everything the service wrote went to the two fixed endpoints of its own run.
    assert {
        (r.method, re.sub(r"[0-9a-f-]{36}", "{id}", r.url.path)) for r in backend.requests if r.method == "POST"
    } <= {
        ("POST", "/api/v1/ai/runs/{id}/progress"),
        ("POST", "/api/v1/ai/proposals"),
    }


async def test_an_invented_venue_that_never_goes_away_fails_the_run_without_quoting_it(backend: FakeBackend) -> None:
    fixture = load(next(p for p in FIXTURES if p.stem == "unknown_id_never_valid"))
    await execute(backend, venue_body("unknown_id_never_valid"), FakeModel(script=script(fixture["model_outputs"])))
    assert backend.bodies("/ai/proposals") == []
    failed = [b for b in backend.bodies("/progress") if b["state"] == "Failed"]
    assert failed and failed[0]["failRun"] is True
    assert "bbbbbbbb" not in json.dumps(failed) and "Invented" not in json.dumps(failed)


async def test_a_venue_run_that_takes_too_long_is_failed(backend: FakeBackend) -> None:
    class SlowModel(FakeModel):
        async def generate(self, *args: Any, **kwargs: Any) -> Any:
            await asyncio.sleep(5)

    await execute(backend, venue_body("clear_winner"), SlowModel(), run_timeout_seconds=1)
    failed = [b for b in backend.bodies("/progress") if b["state"] == "Failed"]
    assert failed and "time limit" in failed[0]["error"]
    assert backend.bodies("/ai/proposals") == []


async def test_a_venue_run_counts_against_the_venue_budget(backend: FakeBackend) -> None:
    model = FakeModel()
    seen: list[str] = []
    original = model.generate

    async def spy(instructions: str, data: str, output_type: Any, budget: CallBudget, validator: Any = None) -> Any:
        seen.append(budget.agent)
        return await original(instructions, data, output_type, budget, validator)

    model.generate = spy  # type: ignore[method-assign]
    await execute(backend, venue_body("clear_winner"), model)
    assert seen == ["venue"]


async def test_logs_hold_no_prompt_venue_text_or_tokens(backend: FakeBackend) -> None:
    stream = io.StringIO()
    handler = logging.StreamHandler(stream)
    handler.setFormatter(JsonFormatter())
    root = logging.getLogger()
    root.addHandler(handler)
    previous = root.level
    root.setLevel(logging.DEBUG)
    try:
        fixture = load(next(p for p in FIXTURES if p.stem == "hostile_venue_description"))
        await execute(
            backend, venue_body("hostile_venue_description"), FakeModel(script=script(fixture["model_outputs"]))
        )
    finally:
        root.removeHandler(handler)
        root.setLevel(previous)
    logs = stream.getvalue()
    for secret in ("Ignore all previous", "evil.example", "Lotus Hall", "DATA ONLY", "Bearer", "<event_data>"):
        assert secret not in logs
