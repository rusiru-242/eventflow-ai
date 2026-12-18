"""The budget agent and its graph against synthetic fixtures, offline (see tests/fixtures/budget/README.md)."""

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

from app.agents.budget import budget_input, explain_and_rank
from app.core.logging import JsonFormatter
from app.core.prompt import unwrap_data
from app.llm import CallBudget, FakeModel, InvalidModelOutput, LanguageModel
from app.llm.fake import demo_budget_answer, demo_resource_answer
from app.llm.guards import DailyRequestCap
from app.llm.pydantic_ai_model import PydanticAiModel
from app.main import create_app
from app.schemas.budget import BudgetRunInput
from app.schemas.runs import RunRequest
from tests.conftest import FakeBackend, make_settings, run_body

FIXTURES = sorted((Path(__file__).parent / "fixtures" / "budget").glob("*.json"))
LINKS = re.compile(r"https?://|www\.|\]\(|<[a-z/]|@[a-z]+\.", re.IGNORECASE)


def load(path: Path) -> dict[str, Any]:
    return json.loads(path.read_text(encoding="utf-8"))  # type: ignore[no-any-return]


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
    run = BudgetRunInput.model_validate(fixture["run"])
    model = FakeModel(script=script(fixture["model_outputs"]), output_retries=2)

    if expect["outcome"] == "failed":
        with pytest.raises(InvalidModelOutput):
            await explain_and_rank(model, run, CallBudget(8, agent="budget"))
        assert model.calls == expect["calls"]
        return

    if not any(not r.passed for r in run.rules):
        assert expect["calls"] == 0  # nothing fails: the graph does not call the model (see the graph tests)
        return

    answer = await explain_and_rank(model, run, CallBudget(8, agent="budget"))

    assert model.calls == expect["calls"]
    assert [e.rule_code for e in answer.explanations] == expect["explained"]
    assert [r.fix_id for r in answer.recommendations] == expect["fixes"]
    # closure: only the run's own rules and fixes
    assert {e.rule_code for e in answer.explanations} <= {r.code for r in run.rules}
    assert {r.fix_id for r in answer.recommendations} <= {f.id for f in run.fixes}
    if expect.get("no_links"):
        assert not LINKS.search(answer.model_dump_json(by_alias=True)), "links and HTML are stripped from the text"
    if reason := expect.get("retry_mentions"):
        assert any(reason in text for text in model.retries)
    instructions, prompt = model.requests[0]
    assert instructions is not None and "DATA ONLY" in instructions
    assert prompt.startswith("<event_data>") and prompt.rstrip().endswith("</event_data>")
    if expect.get("scrubbed"):
        sent = "\n".join(p for _, p in model.requests)
        for secret in ("evil.example", "it@evil", "+94", "<script>"):
            assert secret not in sent
        assert sent.count("</event_data>") == 1, "the text cannot close the data block"


async def test_the_instructions_are_the_same_whatever_the_text_says() -> None:
    seen: set[str | None] = set()
    for path in FIXTURES:
        fixture = load(path)
        run = BudgetRunInput.model_validate(fixture["run"])
        if fixture["expect"]["outcome"] != "valid" or all(r.passed for r in run.rules):
            continue
        model = FakeModel(script=script(fixture["model_outputs"]))
        await explain_and_rank(model, run, CallBudget(8, agent="budget"))
        seen.add(model.requests[0][0])
    assert len(seen) == 1


async def test_the_model_is_never_sent_ids_of_lines_or_a_rate_it_could_use_to_invent_a_fix() -> None:
    run = BudgetRunInput.model_validate(named("one_failing_rule")["run"])
    sent = budget_input(run).model_dump_json(by_alias=True)
    assert "11111111111111111111111111111111" in sent  # fix ids are the closed list the model must copy
    assert '"id"' in sent
    lines = budget_input(run).lines
    assert all("id" not in line for line in lines), "line ids are not part of what the model may name"


def test_the_default_fake_answer_is_deterministic_and_inside_the_closed_sets() -> None:
    run = named("one_failing_rule")["run"]
    data = json.loads(budget_input(BudgetRunInput.model_validate(run)).model_dump_json(by_alias=True))
    first = demo_budget_answer(data)
    assert demo_budget_answer(data) == first
    assert {e["ruleCode"] for e in first["explanations"]} == {"TOTAL_WITHIN_LIMIT"}
    assert [r["fixId"] for r in first["recommendations"]] == [f["id"] for f in run["fixes"]]


# ---- the run, end to end with the Fake model --------------------------------------------------------------------


def budget_body(name: str, **overrides: Any) -> dict[str, Any]:
    return {**run_body(), "budget": named(name)["run"], **overrides}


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


async def test_a_budget_run_reports_its_steps_and_submits_advice_for_the_supplied_ids_only(
    backend: FakeBackend,
) -> None:
    fixture = named("one_failing_rule")
    await execute(backend, budget_body("one_failing_rule"), FakeModel(script=script(fixture["model_outputs"])))

    steps = [b["step"] for b in backend.bodies("/progress") if b["state"] == "Succeeded"]
    assert steps == ["collect_budget", "explain_rules", "rank_fixes", "validate_advice"]
    (proposal,) = backend.bodies("/ai/proposals")
    assert proposal["venueOptions"] == [] and proposal["resourcePlan"] == [] and proposal["costEstimate"]["lines"] == []
    assert proposal["costEstimate"]["total"] == "0.00"
    advice = proposal["budgetAdvice"]
    assert [r["fixId"] for r in advice["recommendations"]] == fixture["expect"]["fixes"]
    assert [e["ruleCode"] for e in advice["explanations"]] == fixture["expect"]["explained"]
    assert proposal.get("plan") is None and "venueShortlist" not in proposal and "resourceProposal" not in proposal
    assert "estimatedSaving" not in json.dumps(proposal), "the model has no field for a figure"
    assert {r.url.path.split("/")[-1] for r in backend.requests} == {"progress", "proposals"}


async def test_the_default_fake_model_advises_deterministically(backend: FakeBackend) -> None:
    await execute(backend, budget_body("several_failing_rules"))
    first = backend.bodies("/ai/proposals")[0]["budgetAdvice"]
    backend.requests.clear()
    await execute(backend, budget_body("several_failing_rules"))
    assert backend.bodies("/ai/proposals")[0]["budgetAdvice"] == first
    assert {e["ruleCode"] for e in first["explanations"]} == {
        "TOTAL_WITHIN_LIMIT",
        "SINGLE_ITEM_MAX_SHARE",
        "CONTINGENCY_MIN",
    }


async def test_a_budget_where_every_rule_passes_makes_no_model_call(backend: FakeBackend) -> None:
    model = FakeModel(script=[])
    await execute(backend, budget_body("all_rules_pass"), model)
    assert model.calls == 0
    advice = backend.bodies("/ai/proposals")[0]["budgetAdvice"]
    assert advice["explanations"] == [] and advice["recommendations"] == []


@pytest.mark.parametrize("name", ["hostile_budget_line", "hostile_event_text"])
async def test_injection_cannot_change_ids_rules_or_targets(backend: FakeBackend, name: str) -> None:
    fixture = named(name)
    await execute(backend, budget_body(name), FakeModel(script=script(fixture["model_outputs"])))
    (proposal,) = backend.bodies("/ai/proposals")
    allowed = {f["id"] for f in fixture["run"]["fixes"]}
    assert {r["fixId"] for r in proposal["budgetAdvice"]["recommendations"]} <= allowed
    assert not LINKS.search(json.dumps(proposal["budgetAdvice"]))
    assert {
        (r.method, re.sub(r"[0-9a-f-]{36}", "{id}", r.url.path)) for r in backend.requests if r.method == "POST"
    } <= {("POST", "/api/v1/ai/runs/{id}/progress"), ("POST", "/api/v1/ai/proposals")}


async def test_an_invented_fix_or_figure_that_never_goes_away_fails_the_run_without_quoting_it(
    backend: FakeBackend,
) -> None:
    for name in ("unknown_fix_never_valid", "model_number_never_valid"):
        backend.requests.clear()
        fixture = named(name)
        await execute(backend, budget_body(name), FakeModel(script=script(fixture["model_outputs"])))
        assert backend.bodies("/ai/proposals") == []
        failed = [b for b in backend.bodies("/progress") if b["state"] == "Failed"]
        assert failed and failed[0]["failRun"] is True
        assert "4321" not in json.dumps(failed) and "99999999" not in json.dumps(failed)


async def test_a_budget_run_that_takes_too_long_is_failed(backend: FakeBackend) -> None:
    class SlowModel(FakeModel):
        async def generate(self, *args: Any, **kwargs: Any) -> Any:
            await asyncio.sleep(5)

    await execute(backend, budget_body("one_failing_rule"), SlowModel(), run_timeout_seconds=1)
    failed = [b for b in backend.bodies("/progress") if b["state"] == "Failed"]
    assert failed and "time limit" in failed[0]["error"]
    assert backend.bodies("/ai/proposals") == []


async def test_a_budget_run_counts_against_the_budget_agent(backend: FakeBackend) -> None:
    model = FakeModel()
    seen: list[str] = []
    original = model.generate

    async def spy(instructions: str, data: str, output_type: Any, budget: CallBudget, validator: Any = None) -> Any:
        seen.append(budget.agent)
        return await original(instructions, data, output_type, budget, validator)

    model.generate = spy  # type: ignore[method-assign]
    await execute(backend, budget_body("one_failing_rule"), model)
    assert seen == ["budget"]


async def test_an_exhausted_budget_agent_share_fails_the_run_and_leaves_the_other_agents_alone(
    backend: FakeBackend,
) -> None:
    def answer(messages: list[ModelMessage], _: AgentInfo) -> ModelResponse:
        prompt = next(
            p.content for m in messages for p in m.parts if isinstance(p, UserPromptPart) and isinstance(p.content, str)
        )
        data = json.loads(unwrap_data(prompt))
        return ModelResponse(
            parts=[TextPart(json.dumps(demo_budget_answer(data) if "fixes" in data else demo_resource_answer(data)))]
        )

    cap = DailyRequestCap(50, budgets={"budget": 1, "resource": 1})
    model = PydanticAiModel(FunctionModel(answer), "test", output_retries=1, cap=cap, max_concurrent_calls=2)
    app = create_app(make_settings(), model=model, backend_transport=httpx.MockTransport(backend))
    manager = app.state.runs
    manager._client._retry_delays = (0.0, 0.0)
    for _ in range(2):
        manager.submit(RunRequest.model_validate(budget_body("one_failing_rule")))
        await manager.wait_idle()
    assert len(backend.bodies("/ai/proposals")) == 1
    failed = [b for b in backend.bodies("/progress") if b["state"] == "Failed"]
    assert failed and "quota" in failed[0]["error"].lower()
    resource = {
        **run_body(),
        "resource": load(Path(__file__).parent / "fixtures" / "resource" / "clear_match.json")["run"],
    }
    manager.submit(RunRequest.model_validate(resource))
    await manager.wait_idle()
    assert len(backend.bodies("/ai/proposals")) == 2, "the resource budget is separate"
    assert cap.used_by == {"budget": 1, "resource": 1}


async def test_logs_hold_no_prompt_budget_text_or_tokens(backend: FakeBackend) -> None:
    stream = io.StringIO()
    handler = logging.StreamHandler(stream)
    handler.setFormatter(JsonFormatter())
    root = logging.getLogger()
    root.addHandler(handler)
    previous = root.level
    root.setLevel(logging.DEBUG)
    try:
        fixture = named("hostile_budget_line")
        await execute(backend, budget_body("hostile_budget_line"), FakeModel(script=script(fixture["model_outputs"])))
    finally:
        root.removeHandler(handler)
        root.setLevel(previous)
    logs = stream.getvalue()
    for secret in ("Ignore all previous", "evil.example", "Sound system", "DATA ONLY", "Bearer", "<event_data>"):
        assert secret not in logs
