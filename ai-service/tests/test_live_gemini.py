"""Opt-in smoke test against the real Gemini API. Skipped unless a person turns it on; never run in CI.

    set AI_LIVE_TEST=1, GOOGLE_API_KEY, GEMINI_MODEL (and AI_PROVIDER_TIER=paid, or AI_LIVE_DATA_IS_DEMO=true plus
    ENVIRONMENT=Development and AI_ALLOW_UNPAID_TIER_DATA=true), then:
    pytest -m live_gemini tests/test_live_gemini.py -s

It sends ONE small request built from invented demo data and prints only token counts.
"""

import os

import pytest

from app.agents.planning import plan_event
from app.core.config import Settings
from app.graphs.planning import planning_window
from app.llm import CallBudget, build_model
from app.schemas.context import EventContext

pytestmark = pytest.mark.live_gemini

DEMO = {
    "eventId": "33333333-3333-3333-3333-333333333333",
    "title": "Demo meetup",
    "description": "An invented event for a smoke test.",
    "category": "Meetup",
    "timeZone": "Asia/Colombo",
    "startsAt": "2027-06-12T04:00:00Z",
    "endsAt": "2027-06-12T08:00:00Z",
    "objectives": "Try the planning agent.",
    "requirements": {
        "expectedAttendance": 30,
        "preferredWindow": {"from": "2027-06-12T04:00:00Z", "to": "2027-06-12T08:00:00Z"},
        "durationHours": 4,
        "format": "InPerson",
        "requiredVenueFeatures": ["Projector"],
        "equipmentWishes": [{"categoryOrItem": "Microphones", "quantity": 2}],
        "budgetLimit": "300000.00",
        "currency": "LKR",
        "notes": None,
    },
    "platformCurrency": "LKR",
}


@pytest.fixture
def settings() -> Settings:
    if os.environ.get("CI"):
        pytest.skip("The live test never runs in CI.")
    if os.environ.get("AI_LIVE_TEST") != "1":
        pytest.skip("Set AI_LIVE_TEST=1 to call the real API.")
    loaded = Settings(_env_file=None)
    if not loaded.provider_api_key or not loaded.gemini_model:
        pytest.skip("Set GOOGLE_API_KEY and GEMINI_MODEL.")
    if loaded.ai_provider_tier == "free" and os.environ.get("AI_LIVE_DATA_IS_DEMO") != "true":
        pytest.fail("AI_PROVIDER_TIER=free: set AI_LIVE_DATA_IS_DEMO=true to confirm only demo data is sent.")
    return loaded.model_copy(update={"ai_provider": "gemini"})


async def test_one_real_planning_request_validates(settings: Settings) -> None:
    context = EventContext.model_validate(DEMO)
    budget = CallBudget(settings.run_call_budget)

    draft = await plan_event(
        build_model(settings), context, planning_window(context), budget, settings.ai_budget_tolerance_percent
    )

    assert draft.plan.agenda
    print(f"live smoke: input_tokens={budget.input_tokens} output_tokens={budget.output_tokens}")
