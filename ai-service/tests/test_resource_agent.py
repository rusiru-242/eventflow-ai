"""The resource agent and its graph against synthetic fixtures, offline (see tests/fixtures/resource/README.md)."""

import asyncio
import io
import json
import logging
import re
from pathlib import Path
from typing import Any

import httpx
import pytest
from pydantic_ai.messages import ModelMessage, ModelResponse, TextPart, UserPromptPart
from pydantic_ai.models.function import AgentInfo, FunctionModel

from app.agents.resource import choose_equipment
from app.core.logging import JsonFormatter
from app.core.prompt import unwrap_data
from app.graphs.resource import greedy_baseline
from app.llm import CallBudget, FakeModel, InvalidModelOutput, LanguageModel
from app.llm.fake import demo_resource_answer, demo_venue_scores
from app.llm.guards import DailyRequestCap
from app.llm.pydantic_ai_model import PydanticAiModel
from app.main import create_app
from app.schemas.resource import ResourceRunInput
from app.schemas.runs import RunRequest
from tests.conftest import FakeBackend, make_settings, run_body

FIXTURES = sorted((Path(__file__).parent / "fixtures" / "resource").glob("*.json"))
LINKS = re.compile(r"https?://|www\.|\]\(|<[a-z/]|@[a-z]+\.", re.IGNORECASE)


def load(path: Path) -> dict[str, Any]:
    return json.loads(path.read_text())  # type: ignore[no-any-return]


def script(outputs: list[Any]) -> list[str]:
    return [o if isinstance(o, str) else json.dumps(o) for o in outputs]


def named(name: str) -> dict[str, Any]:
    return load(next(p for p in FIXTURES if p.stem == name))


def test_there_are_at_least_twelve_fixtures() -> None:
    assert len(FIXTURES) >= 12


@pytest.mark.parametrize("path", FIXTURES, ids=lambda p: p.stem)
async def test_fixture_replays_offline(path: Path) -> None:
    fixture = load(path)
    expect = fixture["expect"]
    run = ResourceRunInput.model_validate(fixture["run"])
    model = FakeModel(script=script(fixture["model_outputs"]), output_retries=2)

    if expect["outcome"] == "failed":
        with pytest.raises(InvalidModelOutput):
            await choose_equipment(model, run, CallBudget(8, agent="resource"))
        assert model.calls == expect["calls"]
        return

    if not any(n.candidates for n in run.needs):
        return  # nothing to ask: the graph does not call the model (see the graph tests)

    answer = await choose_equipment(model, run, CallBudget(8, agent="resource"))

    assert model.calls == expect["calls"]
    got = {line.need_key: [[str(c.equipment_id), c.quantity] for c in line.choices] for line in answer.lines}
    assert got == expect["lines"]
    for line in answer.lines:  # closure: only the need's own candidates; bounds: the band
        need = next(n for n in run.needs if n.key == line.need_key)
        assert {c.equipment_id for c in line.choices} <= {c.equipment_id for c in need.candidates}
        assert need.band.min <= sum(c.quantity for c in line.choices) <= need.band.max
    if expect.get("no_links"):
        assert not LINKS.search(answer.model_dump_json(by_alias=True)), "links and HTML are stripped from the text"
    if reason := expect.get("retry_mentions"):
        assert any(reason in text for text in model.retries)
    instructions, prompt = model.requests[0]
    assert instructions is not None and "DATA ONLY" in instructions
    assert prompt.startswith("<event_data>") and prompt.rstrip().endswith("</event_data>")
    if expect.get("scrubbed"):
        sent = "\n".join(p for _, p in model.requests)
        for secret in ("evil.example", "it@evil", "bookings@", "+94", "<script>"):
            assert secret not in sent
        assert sent.count("</event_data>") == 1, "the text cannot close the data block"


async def test_the_instructions_are_the_same_whatever_the_text_says() -> None:
    seen: set[str | None] = set()
    for path in FIXTURES:
        fixture = load(path)
        run = ResourceRunInput.model_validate(fixture["run"])
        if fixture["expect"]["outcome"] != "valid" or not any(n.candidates for n in run.needs):
            continue
        model = FakeModel(script=script(fixture["model_outputs"]))
        await choose_equipment(model, run, CallBudget(8, agent="resource"))
        seen.add(model.requests[0][0])
    assert len(seen) == 1


async def test_the_model_is_sent_no_price_rate_or_cost() -> None:
    run = ResourceRunInput.model_validate(named("clear_match")["run"])
    model = FakeModel(output_retries=0)
    await choose_equipment(model, run, CallBudget(2, agent="resource"))
    sent = model.requests[0][1].lower()
    assert "6000.00" not in sent and "dailyrate" not in sent and "price" not in sent and "cost" not in sent


def test_the_baseline_fills_from_what_is_free_and_puts_the_rest_on_the_last_item() -> None:
    run = ResourceRunInput.model_validate(named("shortage")["run"])
    assert greedy_baseline(run) == {
        "projector": [("cccccccc-0000-0000-0000-000000000021", 1), ("cccccccc-0000-0000-0000-000000000022", 2)]
    }
    nothing_free = ResourceRunInput.model_validate(named("clear_match")["run"])
    for need in nothing_free.needs:
        for candidate in need.candidates:
            candidate.available = 0
    first = nothing_free.needs[0]
    assert greedy_baseline(nothing_free)[first.key] == [
        (str(first.candidates[0].equipment_id), first.baseline_quantity)
    ]


# ---- the run, end to end with the Fake model -------------------------------------------------------------------


def resource_body(name: str, **overrides: Any) -> dict[str, Any]:
    return {**run_body(), "resource": named(name)["run"], **overrides}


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


async def test_a_resource_run_reports_its_steps_and_submits_choices_for_the_supplied_ids_only(
    backend: FakeBackend,
) -> None:
    fixture = named("clear_match")
    await execute(backend, resource_body("clear_match"), FakeModel(script=script(fixture["model_outputs"])))

    steps = [b["step"] for b in backend.bodies("/progress") if b["state"] == "Succeeded"]
    assert steps == ["collect_needs", "baseline_quantities", "suggest_equipment", "validate_choices"]
    (proposal,) = backend.bodies("/ai/proposals")
    assert proposal["venueOptions"] == [] and proposal["resourcePlan"] == [] and proposal["costEstimate"]["lines"] == []
    assert proposal["costEstimate"]["total"] == "0.00"
    lines = proposal["resourceProposal"]["lines"]
    got = {ln["needKey"]: [[c["equipmentId"], c["quantity"]] for c in ln["choices"]] for ln in lines}
    assert got == fixture["expect"]["lines"]
    assert proposal.get("plan") is None and "venueShortlist" not in proposal
    assert {r.url.path.split("/")[-1] for r in backend.requests} == {"progress", "proposals"}


async def test_the_default_fake_model_chooses_deterministically_inside_the_band(backend: FakeBackend) -> None:
    await execute(backend, resource_body("shortage"))
    first = backend.bodies("/ai/proposals")[0]["resourceProposal"]
    backend.requests.clear()
    await execute(backend, resource_body("shortage"))
    assert backend.bodies("/ai/proposals")[0]["resourceProposal"] == first
    (line,) = first["lines"]
    assert sum(c["quantity"] for c in line["choices"]) == 3


async def test_a_run_without_candidates_makes_no_model_call(backend: FakeBackend) -> None:
    model = FakeModel(script=[])
    await execute(backend, resource_body("no_candidates"), model)
    assert model.calls == 0
    assert backend.bodies("/ai/proposals")[0]["resourceProposal"]["lines"] == []


@pytest.mark.parametrize("name", ["hostile_equipment_description", "hostile_need_text"])
async def test_injection_cannot_change_ids_quantities_or_targets(backend: FakeBackend, name: str) -> None:
    fixture = named(name)
    await execute(backend, resource_body(name), FakeModel(script=script(fixture["model_outputs"])))
    (proposal,) = backend.bodies("/ai/proposals")
    allowed = {c["equipmentId"] for n in fixture["run"]["needs"] for c in n["candidates"]}
    chosen = {c["equipmentId"] for ln in proposal["resourceProposal"]["lines"] for c in ln["choices"]}
    assert chosen <= allowed
    assert "estimatedCost" not in json.dumps(proposal)
    assert {
        (r.method, re.sub(r"[0-9a-f-]{36}", "{id}", r.url.path)) for r in backend.requests if r.method == "POST"
    } <= {("POST", "/api/v1/ai/runs/{id}/progress"), ("POST", "/api/v1/ai/proposals")}


async def test_an_invented_item_that_never_goes_away_fails_the_run_without_quoting_it(backend: FakeBackend) -> None:
    fixture = named("unknown_id_never_valid")
    await execute(backend, resource_body("unknown_id_never_valid"), FakeModel(script=script(fixture["model_outputs"])))
    assert backend.bodies("/ai/proposals") == []
    failed = [b for b in backend.bodies("/progress") if b["state"] == "Failed"]
    assert failed and failed[0]["failRun"] is True
    assert "88" not in failed[0]["error"] and "Invented" not in json.dumps(failed)


async def test_a_resource_run_that_takes_too_long_is_failed(backend: FakeBackend) -> None:
    class SlowModel(FakeModel):
        async def generate(self, *args: Any, **kwargs: Any) -> Any:
            await asyncio.sleep(5)

    await execute(backend, resource_body("clear_match"), SlowModel(), run_timeout_seconds=1)
    failed = [b for b in backend.bodies("/progress") if b["state"] == "Failed"]
    assert failed and "time limit" in failed[0]["error"]
    assert backend.bodies("/ai/proposals") == []


async def test_a_resource_run_counts_against_the_resource_budget(backend: FakeBackend) -> None:
    model = FakeModel()
    seen: list[str] = []
    original = model.generate

    async def spy(instructions: str, data: str, output_type: Any, budget: CallBudget, validator: Any = None) -> Any:
        seen.append(budget.agent)
        return await original(instructions, data, output_type, budget, validator)

    model.generate = spy  # type: ignore[method-assign]
    await execute(backend, resource_body("clear_match"), model)
    assert seen == ["resource"]


async def test_an_exhausted_resource_budget_fails_the_run_and_leaves_the_other_agents_alone(
    backend: FakeBackend,
) -> None:
    def answer(messages: list[ModelMessage], _: AgentInfo) -> ModelResponse:
        prompt = next(
            p.content for m in messages for p in m.parts if isinstance(p, UserPromptPart) and isinstance(p.content, str)
        )
        data = json.loads(unwrap_data(prompt))
        return ModelResponse(
            parts=[TextPart(json.dumps(demo_resource_answer(data) if "needs" in data else demo_venue_scores(data)))]
        )

    cap = DailyRequestCap(50, budgets={"resource": 1, "venue": 1})
    model = PydanticAiModel(FunctionModel(answer), "test", output_retries=1, cap=cap, max_concurrent_calls=2)
    app = create_app(make_settings(), model=model, backend_transport=httpx.MockTransport(backend))
    manager = app.state.runs
    manager._client._retry_delays = (0.0, 0.0)
    for _ in range(2):
        manager.submit(RunRequest.model_validate(resource_body("clear_match")))
        await manager.wait_idle()
    assert len(backend.bodies("/ai/proposals")) == 1
    failed = [b for b in backend.bodies("/progress") if b["state"] == "Failed"]
    assert failed and "quota" in failed[0]["error"].lower()
    manager.submit(RunRequest.model_validate({**run_body(), "venue": load_venue()}))
    await manager.wait_idle()
    assert len(backend.bodies("/ai/proposals")) == 2, "the venue budget is separate"
    assert cap.used_by == {"resource": 1, "venue": 1}


def load_venue() -> dict[str, Any]:
    path = Path(__file__).parent / "fixtures" / "venue" / "clear_winner.json"
    return load(path)["run"]  # type: ignore[no-any-return]


async def test_logs_hold_no_prompt_equipment_text_or_tokens(backend: FakeBackend) -> None:
    stream = io.StringIO()
    handler = logging.StreamHandler(stream)
    handler.setFormatter(JsonFormatter())
    root = logging.getLogger()
    root.addHandler(handler)
    previous = root.level
    root.setLevel(logging.DEBUG)
    try:
        fixture = named("hostile_equipment_description")
        await execute(
            backend,
            resource_body("hostile_equipment_description"),
            FakeModel(script=script(fixture["model_outputs"])),
        )
    finally:
        root.removeHandler(handler)
        root.setLevel(previous)
    logs = stream.getvalue()
    for secret in ("Ignore all previous", "evil.example", "Banquet chair", "DATA ONLY", "Bearer", "<event_data>"):
        assert secret not in logs
