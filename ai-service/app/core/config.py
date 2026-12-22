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

    # Where the service runs. Anything but "Development" is treated as production.
    environment: str = "Production"

    ai_provider: Literal["fake", "gemini"] = "fake"
    # The provider's plan. The free tier may use what it receives to improve its products, so it may only see demo data.
    ai_provider_tier: Literal["free", "paid"] = "free"
    ai_allow_unpaid_tier_data: bool = False
    # Gemini. The key is read from GOOGLE_API_KEY (GEMINI_API_KEY is accepted too). No model name is defaulted:
    # it must be chosen in configuration (see README.md).
    google_api_key: SecretStr | None = None
    gemini_api_key: SecretStr | None = None
    gemini_model: str | None = None
    gemini_timeout_seconds: float = Field(default=60, gt=0)
    gemini_max_output_tokens: int = Field(default=4096, gt=0)
    gemini_temperature: float = Field(default=0.2, ge=0, le=1)

    # Cost and quota controls.
    ai_daily_request_cap: int = Field(default=100, ge=1)
    ai_max_concurrent_calls: int = Field(default=2, ge=1)
    # Each agent's share of the day, so that one agent cannot use up what the others need. The defaults add up to less
    # than the daily cap; the Gemini provider refuses to start when the configured shares add up to more than the cap.
    ai_agent_daily_budget_planning: int = Field(default=40, ge=0)
    ai_agent_daily_budget_venue: int = Field(default=30, ge=0)
    ai_agent_daily_budget_resource: int = Field(default=15, ge=0)
    ai_agent_daily_budget_budget: int = Field(default=10, ge=0)
    ai_max_retries: int = Field(default=3, ge=0, le=6)
    ai_backoff_base_seconds: float = Field(default=1.0, gt=0)
    ai_backoff_max_seconds: float = Field(default=30.0, gt=0)
    # How far a budget outline may exceed the stated limit before the plan is sent back (percent).
    ai_budget_tolerance_percent: float = Field(default=10.0, ge=0, le=100)

    run_timeout_seconds: float = Field(default=120, gt=0)
    run_step_budget: int = Field(default=20, ge=1)
    run_call_budget: int = Field(default=8, ge=1)
    output_retries: int = Field(default=2, ge=0, le=5)
    max_concurrent_runs: int = Field(default=4, ge=1)
    log_level: str = "INFO"

    @property
    def agent_daily_budgets(self) -> dict[str, int]:
        return {
            "planning": self.ai_agent_daily_budget_planning,
            "venue": self.ai_agent_daily_budget_venue,
            "resource": self.ai_agent_daily_budget_resource,
            "budget": self.ai_agent_daily_budget_budget,
        }

    @property
    def provider_api_key(self) -> SecretStr | None:
        return self.google_api_key or self.gemini_api_key

    def accepted_secrets(self) -> list[str]:
        """The secrets incoming tokens may be signed with: the current one, and the previous one during rotation."""
        secrets = (self.service_shared_secret, self.service_shared_secret_previous)
        return [s.get_secret_value() for s in secrets if s and len(s.get_secret_value().encode()) >= MIN_SECRET_BYTES]

    @property
    def is_production(self) -> bool:
        return self.environment != "Development"

    def production_problems(self) -> list[str]:
        """Why this service must not start as production with these settings (setting names only, never values)."""
        if not self.is_production:
            return []
        problems: list[str] = []
        if not (self.backend_base_url and self.backend_base_url.strip()):
            problems.append("BACKEND_BASE_URL is missing (the API's private address).")
        secret = self.service_shared_secret
        if not secret or len(secret.get_secret_value().encode()) < MIN_SECRET_BYTES:
            problems.append("SERVICE_SHARED_SECRET is missing or shorter than 32 bytes.")
        previous = self.service_shared_secret_previous
        if previous and 0 < len(previous.get_secret_value().encode()) < MIN_SECRET_BYTES:
            problems.append("SERVICE_SHARED_SECRET_PREVIOUS is set but shorter than 32 bytes.")
        if self.ai_provider == "gemini" and self.ai_provider_tier == "free":
            problems.append(
                "AI_PROVIDER_TIER=free is not allowed in production (free-tier input may be used by the provider)."
            )
        return problems

    @property
    def is_ready(self) -> bool:
        current = self.service_shared_secret
        return bool(self.backend_base_url and current and len(current.get_secret_value().encode()) >= MIN_SECRET_BYTES)


@lru_cache
def get_settings() -> Settings:
    return Settings()
