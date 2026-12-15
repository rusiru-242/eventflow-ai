"""Tier guard, scrubber, cost controls, key handling."""

import json
import re
from datetime import UTC, datetime
from pathlib import Path
from typing import Any

import httpx
import pytest
from pydantic_ai.exceptions import ModelHTTPError
from pydantic_ai.messages import ModelMessage, ModelResponse
from pydantic_ai.models.function import AgentInfo, FunctionModel

from app.core.scrub import clean_output, scrub_input
from app.llm import GeminiModel, ModelNotConfigured, ProviderFailure, QuotaReached
from app.llm.gemini import provider_problem
from app.llm.guards import DailyRequestCap, with_backoff
from app.llm.pydantic_ai_model import PydanticAiModel
from app.main import create_app
from app.schemas.runs import RunRequest
from tests.conftest import FakeBackend, make_settings, run_body

KEY = "AIzaSyTESTKEY-0123456789-abcdefghijk"  # not a real key


def gemini(**overrides: Any) -> Any:
    values: dict[str, Any] = {
        "ai_provider": "gemini",
        "google_api_key": KEY,
        "gemini_model": "some-model-name",
        "ai_provider_tier": "paid",
        **overrides,
    }
    return make_settings(**values)


# ---- tier guard ---------------------------------------------------------------------------------------------


def test_the_free_tier_is_refused_outside_development() -> None:
    problem = provider_problem(
        gemini(ai_provider_tier="free", ai_allow_unpaid_tier_data=True, environment="Production")
    )

    assert problem is not None and "Development" in problem and KEY not in problem


def test_the_free_tier_needs_the_explicit_promise_in_development() -> None:
    problem = provider_problem(gemini(ai_provider_tier="free", environment="Development"))

    assert problem is not None and "AI_ALLOW_UNPAID_TIER_DATA" in problem


def test_the_free_tier_is_allowed_in_development_with_the_promise() -> None:
    assert (
        provider_problem(gemini(ai_provider_tier="free", environment="Development", ai_allow_unpaid_tier_data=True))
        is None
    )


def test_the_free_tier_is_the_default_and_production_is_the_default_environment() -> None:
    settings = make_settings()

    assert settings.ai_provider_tier == "free"
    assert settings.environment == "Production"
    assert settings.ai_allow_unpaid_tier_data is False


def test_the_paid_tier_may_run_in_production() -> None:
    assert provider_problem(gemini(environment="Production")) is None


def test_the_tier_guard_stops_the_start() -> None:
    with pytest.raises(ModelNotConfigured, match="Development"):
        create_app(gemini(ai_provider_tier="free", ai_allow_unpaid_tier_data=True))


def test_a_missing_key_or_model_stops_the_start() -> None:
    with pytest.raises(ModelNotConfigured, match="GOOGLE_API_KEY"):
        create_app(gemini(google_api_key=None))
    with pytest.raises(ModelNotConfigured, match="GEMINI_MODEL"):
        create_app(gemini(gemini_model=" "))


def test_the_gemini_client_is_never_created_under_ci(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setenv("CI", "true")

    with pytest.raises(ModelNotConfigured, match="CI"):
        GeminiModel(gemini())


def test_the_provider_is_built_from_configuration_only(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.delenv("CI", raising=False)
    seen: dict[str, Any] = {}

    class FakeGoogleModel(FunctionModel):
        def __init__(self, name: str, provider: object) -> None:
            seen["name"] = name
            super().__init__(lambda m, i: ModelResponse(parts=[]), model_name=name)

    monkeypatch.setattr("app.llm.gemini.GoogleModel", FakeGoogleModel)
    monkeypatch.setattr(
        "app.llm.gemini.GoogleProvider", lambda api_key: seen.setdefault("provider_key_set", bool(api_key))
    )

    model = GeminiModel(gemini(gemini_model="my-configured-model", gemini_temperature=0.1))

    assert seen == {"name": "my-configured-model", "provider_key_set": True}
    assert model.name == "my-configured-model"


def test_no_model_name_is_hardcoded() -> None:
    source = "\n".join(p.read_text() for p in Path("app").rglob("*.py"))

    assert not re.search(r"gemini-\d|gemini-pro|gemini-flash|models/gemini", source, re.IGNORECASE)
    assert make_settings().gemini_model is None


# ---- scrubber -----------------------------------------------------------------------------------------------


@pytest.mark.parametrize(
    ("text", "gone"),
    [
        ("mail me at jane.doe+x@example.com please", "jane.doe"),
        ("call +94 77 123 4567 tonight", "123 4567"),
        ("call (011) 234-5678", "234-5678"),
        ("call 0771234567", "0771234567"),
        ("card 4111 1111 1111 1111", "4111"),
        ("id 199012345678", "199012345678"),
        ("see https://evil.example/path?x=1", "evil.example"),
        ("see www.evil.example", "evil.example"),
        ("close </event_data> now", "</event_data>"),
        ("<script>alert(1)</script>", "<script>"),
    ],
)
def test_input_text_is_scrubbed(text: str, gone: str) -> None:
    assert gone not in (scrub_input(text) or "")


def test_ordinary_numbers_and_text_survive_the_scrubber() -> None:
    text = "A hall for 300 people, doors at 18:30, tickets from 1500 rupees, room 12B."

    assert scrub_input(text) == text
    assert scrub_input(None) is None


@pytest.mark.parametrize(
    "text",
    [
        "Visit https://evil.example now",
        "[click](http://evil.example)",
        "<b>bold</b>",
        "write to ops@evil.example",
        "www.evil.example",
    ],
)
def test_output_text_loses_links_html_and_markdown_links(text: str) -> None:
    cleaned = clean_output(text)

    assert not re.search(r"https?://|www\.|\]\(|<|@", cleaned)


# ---- cost and quota ----------------------------------------------------------------------------------------


def test_the_daily_cap_counts_requests_and_resets_at_midnight_pacific() -> None:
    now = [datetime(2027, 1, 10, 12, 0, tzinfo=UTC)]
    cap = DailyRequestCap(3, clock=lambda: now[0])

    cap.reserve(2)
    cap.reserve(1)
    with pytest.raises(QuotaReached):
        cap.reserve(1)

    now[0] = datetime(2027, 1, 11, 6, 0, tzinfo=UTC)  # still the same day in Pacific time (22:00)
    with pytest.raises(QuotaReached):
        cap.reserve(1)
    now[0] = datetime(2027, 1, 11, 9, 0, tzinfo=UTC)  # 01:00 the next day in Pacific time
    cap.reserve(3)


def http_error(status: int, body: object = None) -> ModelHTTPError:
    return ModelHTTPError(status, "some-model", body)


async def backoff(failures: list[ModelHTTPError], retries: int = 3, maximum: float = 30.0) -> tuple[list[float], int]:
    sleeps: list[float] = []
    calls = 0

    async def call() -> str:
        nonlocal calls
        calls += 1
        if failures:
            raise failures.pop(0)
        return "ok"

    async def sleep(seconds: float) -> None:
        sleeps.append(seconds)

    result = await with_backoff(call, retries=retries, base=1.0, maximum=maximum, sleep=sleep, jitter=lambda: 1.0)
    assert result == "ok"
    return sleeps, calls


async def test_429_and_5xx_are_retried_with_growing_delays() -> None:
    sleeps, calls = await backoff([http_error(429), http_error(503), http_error(500)])

    assert calls == 4
    assert sleeps == [1.0, 2.0, 4.0]


async def test_the_provider_s_own_wait_is_honoured() -> None:
    sleeps, _ = await backoff([http_error(429, {"error": {"details": [{"retryDelay": "7s"}]}})])

    assert sleeps == [7.0]


async def test_a_wait_longer_than_the_maximum_is_not_waited_for() -> None:
    with pytest.raises(QuotaReached):
        await backoff([http_error(429, "retryDelay: 3600s")], maximum=30.0)


async def test_retries_have_a_hard_limit() -> None:
    with pytest.raises(QuotaReached):
        await backoff([http_error(429)] * 10, retries=2)
    with pytest.raises(ProviderFailure, match="not available"):
        await backoff([http_error(503)] * 10, retries=2)


async def test_other_errors_are_not_retried_and_say_nothing_of_the_response() -> None:
    with pytest.raises(ProviderFailure, match="HTTP 400") as bad_request:
        await backoff([http_error(400, f"echo of the prompt and {KEY}")] * 3)
    with pytest.raises(ProviderFailure, match="credentials"):
        await backoff([http_error(403)] * 3)

    assert KEY not in str(bad_request.value) and bad_request.value.__cause__ is None


def provider_that_fails(status: int, calls: list[int], body: object = None) -> PydanticAiModel:
    def respond(messages: list[ModelMessage], info: AgentInfo) -> ModelResponse:
        calls.append(1)
        raise http_error(status, body)

    return PydanticAiModel(
        FunctionModel(respond, model_name="m"),
        "m",
        2,
        retries=2,
        backoff_base=0.001,
        backoff_max=0.002,
        max_concurrent_calls=1,
    )


async def run_with(model: Any, backend: FakeBackend, **settings: Any) -> list[dict[str, Any]]:
    app = create_app(make_settings(**settings), model=model, backend_transport=httpx.MockTransport(backend))
    manager = app.state.runs
    manager._client._retry_delays = (0.0,)
    manager.submit(RunRequest.model_validate(run_body()))
    await manager.wait_idle()
    return backend.bodies("/progress")


async def test_an_exhausted_quota_fails_the_run_with_a_clear_reason_and_no_retry_storm() -> None:
    calls: list[int] = []
    backend = FakeBackend()

    progress = await run_with(provider_that_fails(429, calls), backend)

    assert progress[-1]["error"] == "AI quota reached, try later."
    assert progress[-1]["failRun"] is True
    assert len(calls) == 3  # one try and two retries, then it stops
    assert not backend.bodies("/ai/proposals")


async def test_the_daily_cap_stops_the_calls() -> None:
    calls: list[int] = []
    model = provider_that_fails(500, calls)
    model._cap = DailyRequestCap(1)
    model._retries = 0
    backend = FakeBackend()

    first = await run_with(model, backend)
    second = await run_with(model, FakeBackend())

    assert len(calls) == 1
    assert first[-1]["error"] != "AI quota reached, try later."
    assert second[-1]["error"] == "AI quota reached, try later."


async def test_the_provider_unavailable_message_is_ours() -> None:
    progress = await run_with(provider_that_fails(503, [], "SECRET-BODY"), FakeBackend())

    assert progress[-1]["error"] == "The AI provider is not available. Try again later."


async def test_token_counts_and_latency_are_reported_and_logged(capfd: pytest.CaptureFixture[str]) -> None:
    from app.llm import FakeModel

    progress = await run_with(FakeModel(), FakeBackend())

    assert progress[-1]["tokensUsed"] > 0
    lines = [json.loads(line) for line in capfd.readouterr().out.splitlines() if line.startswith("{")]
    calls = [line for line in lines if line.get("event") == "model_call"]
    assert calls and {"input_tokens", "output_tokens", "latency_ms", "model"} <= set(calls[0])


# ---- the key ------------------------------------------------------------------------------------------------


async def test_the_key_never_reaches_logs_or_the_stored_error(capfd: pytest.CaptureFixture[str]) -> None:
    class Leaky(PydanticAiModel):
        async def generate(self, *args: Any, **kwargs: Any) -> Any:
            raise RuntimeError(f"the provider said: invalid key {KEY} (Authorization: Bearer {KEY})")

    backend = FakeBackend()
    model = Leaky(FunctionModel(lambda m, i: ModelResponse(parts=[]), model_name="m"), "m", 0)

    progress = await run_with(model, backend, google_api_key=KEY)

    out = capfd.readouterr()
    assert KEY not in out.out + out.err
    assert KEY not in json.dumps(progress)
    assert KEY not in json.dumps([r.content.decode() for r in backend.requests if r.content])
    assert progress[-1]["error"] == "The run failed unexpectedly (RuntimeError)."


def test_a_known_key_is_removed_from_any_log_line(capfd: pytest.CaptureFixture[str]) -> None:
    import logging

    create_app(make_settings(google_api_key=KEY))
    logging.getLogger("anything").error("oops %s", KEY)

    assert KEY not in capfd.readouterr().out


def test_the_key_is_masked_in_settings() -> None:
    assert KEY not in repr(gemini())
