"""Each agent has its own share of the daily quota, and all of them share one concurrency limit."""

import asyncio
from datetime import UTC, datetime

import pytest
from pydantic import BaseModel, SecretStr
from pydantic_ai.messages import ModelMessage, ModelResponse, TextPart
from pydantic_ai.models.function import AgentInfo, FunctionModel

from app.core.config import Settings
from app.llm.base import CallBudget, QuotaReached
from app.llm.gemini import provider_problem
from app.llm.guards import DailyRequestCap
from app.llm.pydantic_ai_model import PydanticAiModel

AGENTS = ["planning", "venue", "resource", "budget"]


class Answer(BaseModel):
    ok: bool


@pytest.mark.parametrize("exhausted", AGENTS)
def test_an_exhausted_agent_does_not_starve_the_others(exhausted: str) -> None:
    settings = Settings(_env_file=None)
    cap = DailyRequestCap(settings.ai_daily_request_cap, budgets=settings.agent_daily_budgets)
    for _ in range(settings.agent_daily_budgets[exhausted]):
        cap.reserve(agent=exhausted)
    with pytest.raises(QuotaReached):
        cap.reserve(agent=exhausted)
    for other in AGENTS:
        if other != exhausted:
            cap.reserve(settings.agent_daily_budgets[other], agent=other)


def test_the_total_cap_still_binds() -> None:
    cap = DailyRequestCap(3, budgets={"planning": 3, "venue": 3})
    cap.reserve(2, agent="planning")
    with pytest.raises(QuotaReached):
        cap.reserve(2, agent="venue")


def test_a_refused_reservation_counts_for_nothing() -> None:
    cap = DailyRequestCap(10, budgets={"venue": 1})
    with pytest.raises(QuotaReached):
        cap.reserve(2, agent="venue")
    assert cap.used == 0
    cap.reserve(1, agent="venue")


def test_the_budgets_reset_with_the_quota_day() -> None:
    now = [datetime(2026, 12, 17, 12, tzinfo=UTC)]
    cap = DailyRequestCap(10, clock=lambda: now[0], budgets={"venue": 1})
    cap.reserve(agent="venue")
    now[0] = datetime(2026, 12, 18, 12, tzinfo=UTC)
    cap.reserve(agent="venue")


def test_the_defaults_add_up_to_less_than_the_daily_cap() -> None:
    settings = Settings(_env_file=None)
    assert sum(settings.agent_daily_budgets.values()) < settings.ai_daily_request_cap


def test_shares_above_the_cap_stop_the_provider_from_starting() -> None:
    settings = Settings(
        _env_file=None,
        environment="Development",
        ai_allow_unpaid_tier_data=True,
        google_api_key=SecretStr("not-a-real-key"),
        gemini_model="configured-in-a-test",
        ai_daily_request_cap=50,
    )
    problem = provider_problem(settings)
    assert problem is not None
    assert "AI_AGENT_DAILY_BUDGET_" in problem
    assert "not-a-real-key" not in problem


def _model(cap: DailyRequestCap, handler: FunctionModel, concurrent: int = 4) -> PydanticAiModel:
    return PydanticAiModel(handler, "test", output_retries=0, cap=cap, max_concurrent_calls=concurrent)


async def test_calls_count_against_the_agent_of_their_run() -> None:
    def answer(_: list[ModelMessage], __: AgentInfo) -> ModelResponse:
        return ModelResponse(parts=[TextPart('{"ok": true}')])

    cap = DailyRequestCap(10, budgets={"venue": 1})
    model = _model(cap, FunctionModel(answer))
    await model.generate("i", "d", Answer, CallBudget(3, agent="venue"))
    with pytest.raises(QuotaReached):
        await model.generate("i", "d", Answer, CallBudget(3, agent="venue"))
    await model.generate("i", "d", Answer, CallBudget(3, agent="planning"))
    assert cap.used_by == {"venue": 1, "planning": 1}


async def test_the_concurrency_limit_is_shared_by_all_agents() -> None:
    running, most = 0, 0

    async def answer(_: list[ModelMessage], __: AgentInfo) -> ModelResponse:
        nonlocal running, most
        running += 1
        most = max(most, running)
        await asyncio.sleep(0.02)
        running -= 1
        return ModelResponse(parts=[TextPart('{"ok": true}')])

    model = _model(DailyRequestCap(100), FunctionModel(answer), concurrent=1)
    await asyncio.gather(*(model.generate("i", "d", Answer, CallBudget(2, agent=a)) for a in AGENTS))
    assert most == 1
