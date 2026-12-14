"""Settings from environment variables (names are listed in README.md and .env.example)."""

from functools import lru_cache
from typing import Literal

from pydantic import Field, SecretStr
from pydantic_settings import BaseSettings, SettingsConfigDict

MIN_SECRET_BYTES = 32


class Settings(BaseSettings):
    """Secrets are ``SecretStr``, so they are masked in ``repr`` and logs.

    This service never receives database credentials: it reaches data only through the EventFlow API.
    """

    model_config = SettingsConfigDict(env_file=".env", env_file_encoding="utf-8", extra="ignore", env_ignore_empty=True)

    backend_base_url: str | None = None
    service_shared_secret: SecretStr | None = None
    service_shared_secret_previous: SecretStr | None = None

    ai_provider: Literal["fake", "gemini"] = "fake"
    # Gemini (used from Phase 14). No model name is defaulted: it must be chosen in configuration.
    gemini_api_key: SecretStr | None = None
    gemini_model: str | None = None
    gemini_timeout_seconds: float = Field(default=60, gt=0)
    gemini_max_output_tokens: int = Field(default=4096, gt=0)

    run_timeout_seconds: float = Field(default=120, gt=0)
    run_step_budget: int = Field(default=20, ge=1)
    run_call_budget: int = Field(default=8, ge=1)
    output_retries: int = Field(default=2, ge=0, le=5)
    max_concurrent_runs: int = Field(default=4, ge=1)
    log_level: str = "INFO"

    def accepted_secrets(self) -> list[str]:
        """The secrets incoming tokens may be signed with: the current one, and the previous one during rotation."""
        secrets = (self.service_shared_secret, self.service_shared_secret_previous)
        return [s.get_secret_value() for s in secrets if s and len(s.get_secret_value().encode()) >= MIN_SECRET_BYTES]

    @property
    def is_ready(self) -> bool:
        current = self.service_shared_secret
        return bool(self.backend_base_url and current and len(current.get_secret_value().encode()) >= MIN_SECRET_BYTES)


@lru_cache
def get_settings() -> Settings:
    return Settings()
