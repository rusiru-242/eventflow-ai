"""Google Gemini through Pydantic AI. The model name and the key come only from configuration."""

import os

from pydantic_ai.models.google import GoogleModel, GoogleModelSettings
from pydantic_ai.providers.google import GoogleProvider

from app.core.config import Settings
from app.core.logging import register_secret
from app.llm.base import ModelNotConfigured
from app.llm.guards import DailyRequestCap
from app.llm.pydantic_ai_model import PydanticAiModel


def provider_problem(settings: Settings) -> str | None:
    """Why Gemini may not be used with these settings (names only, never values), or None."""
    key = settings.provider_api_key
    if not key or not key.get_secret_value().strip():
        return "Gemini is not configured: AI_PROVIDER=gemini needs GOOGLE_API_KEY (scripts/dev/set-gemini-key.ps1)."
    if not (settings.gemini_model and settings.gemini_model.strip()):
        return "Gemini is not configured: AI_PROVIDER=gemini needs GEMINI_MODEL (pick one in Google AI Studio)."
    if settings.ai_provider_tier == "free":
        if settings.environment != "Development":
            return "AI_PROVIDER_TIER=free is only allowed when ENVIRONMENT=Development (free tier: input may be used)."
        if not settings.ai_allow_unpaid_tier_data:
            return (
                "AI_PROVIDER_TIER=free needs AI_ALLOW_UNPAID_TIER_DATA=true, a promise that only demo data is sent: "
                "the provider may use free-tier content to improve its products."
            )
    shares = sum(settings.agent_daily_budgets.values())
    if shares > settings.ai_daily_request_cap:
        return (
            f"The AI_AGENT_DAILY_BUDGET_* values add up to {shares}, more than AI_DAILY_REQUEST_CAP "
            f"({settings.ai_daily_request_cap}). Lower them or raise the cap."
        )
    return None


class GeminiModel(PydanticAiModel):
    def __init__(self, settings: Settings, cap: DailyRequestCap | None = None) -> None:
        if problem := provider_problem(settings):
            raise ModelNotConfigured(problem)
        if os.environ.get("CI"):
            # The tests never need Google. A client built under CI would be a mistake, so it is refused.
            raise ModelNotConfigured("The Gemini client is never created under CI.")
        key = settings.provider_api_key
        assert key is not None  # noqa: S101 - checked by provider_problem
        register_secret(key.get_secret_value())
        name = (settings.gemini_model or "").strip()
        model = GoogleModel(name, provider=GoogleProvider(api_key=key.get_secret_value()))
        super().__init__(
            model,
            name,
            settings.output_retries,
            model_settings=GoogleModelSettings(
                temperature=settings.gemini_temperature,
                max_tokens=settings.gemini_max_output_tokens,
                timeout=settings.gemini_timeout_seconds,
            ),
            cap=cap or DailyRequestCap(settings.ai_daily_request_cap, budgets=settings.agent_daily_budgets),
            max_concurrent_calls=settings.ai_max_concurrent_calls,
            retries=settings.ai_max_retries,
            backoff_base=settings.ai_backoff_base_seconds,
            backoff_max=settings.ai_backoff_max_seconds,
        )
