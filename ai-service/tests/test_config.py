import pytest

from app.config import Settings


def test_secrets_are_masked_in_repr(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setenv("LLM_API_KEY", "not-a-real-key-123")
    monkeypatch.setenv("SERVICE_SHARED_SECRET", "not-a-real-secret-456")

    settings = Settings(_env_file=None)  # type: ignore[call-arg]

    assert "not-a-real-key-123" not in repr(settings)
    assert "not-a-real-secret-456" not in repr(settings)
    assert settings.llm_api_key is not None
    assert settings.llm_api_key.get_secret_value() == "not-a-real-key-123"
