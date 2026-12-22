"""Production start-up validation: the AI service refuses to start on an unsafe configuration."""

import pytest
from fastapi.testclient import TestClient

from app.main import create_app
from tests.conftest import SECRET, make_settings


def test_development_is_never_refused() -> None:
    assert (
        make_settings(
            environment="Development", service_shared_secret=None, backend_base_url=None
        ).production_problems()
        == []
    )


def test_a_complete_production_configuration_is_accepted() -> None:
    assert make_settings(environment="Production").production_problems() == []


@pytest.mark.parametrize(
    ("overrides", "expected"),
    [
        ({"backend_base_url": None}, "BACKEND_BASE_URL"),
        ({"service_shared_secret": None}, "SERVICE_SHARED_SECRET"),
        ({"service_shared_secret": "too-short"}, "SERVICE_SHARED_SECRET"),
        ({"service_shared_secret_previous": "too-short"}, "SERVICE_SHARED_SECRET_PREVIOUS"),
        ({"ai_provider": "gemini", "ai_provider_tier": "free"}, "AI_PROVIDER_TIER"),
    ],
)
def test_unsafe_production_settings_are_named(overrides: dict[str, object], expected: str) -> None:
    problems = make_settings(environment="Production", **overrides).production_problems()
    assert any(expected in p for p in problems)
    assert SECRET not in " ".join(problems)


def test_a_paid_gemini_tier_needs_only_configuration() -> None:
    settings = make_settings(environment="Production", ai_provider="gemini", ai_provider_tier="paid")
    assert settings.production_problems() == []


def test_the_service_does_not_start_on_an_unsafe_production_configuration() -> None:
    weak = make_settings(environment="Production", service_shared_secret="short")  # noqa: S106
    app = create_app(weak)
    with pytest.raises(RuntimeError, match="refuses to start"), TestClient(app):
        pass


def test_the_service_starts_on_a_safe_production_configuration() -> None:
    with TestClient(create_app(make_settings(environment="Production"))) as client:
        assert client.get("/health/live").status_code == 200
