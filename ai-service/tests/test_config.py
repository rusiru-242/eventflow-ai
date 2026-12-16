import pytest

from app.llm import FakeModel, ModelNotConfigured, build_model
from app.main import create_app
from tests.conftest import make_settings


def test_secrets_are_masked_in_repr() -> None:
    settings = make_settings(gemini_api_key="not-a-real-key-123")

    assert "not-a-real-key-123" not in repr(settings)
    assert "test-only-secret" not in repr(settings)


def test_the_fake_model_is_the_default() -> None:
    assert isinstance(build_model(make_settings()), FakeModel)


def test_settings_come_from_the_environment(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setenv("AI_PROVIDER", "gemini")

    assert make_settings().ai_provider == "gemini"


def test_gemini_without_a_key_stops_the_start() -> None:
    with pytest.raises(ModelNotConfigured, match="GOOGLE_API_KEY"):
        create_app(make_settings(ai_provider="gemini", gemini_model="some-model"))


def test_gemini_without_a_model_name_stops_the_start() -> None:
    with pytest.raises(ModelNotConfigured, match="GEMINI_MODEL"):
        create_app(make_settings(ai_provider="gemini", gemini_api_key="not-a-real-key"))
