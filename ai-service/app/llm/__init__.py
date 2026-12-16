"""The model layer: one interface, the Fake model, and the Gemini provider (from Phase 14)."""

from app.core.config import Settings
from app.llm.base import (
    CallBudget,
    CallBudgetExceeded,
    InvalidModelOutput,
    LanguageModel,
    ModelNotConfigured,
    OutputRejected,
    ProviderFailure,
    QuotaReached,
)
from app.llm.fake import FakeModel
from app.llm.gemini import GeminiModel

__all__ = [
    "CallBudget",
    "CallBudgetExceeded",
    "FakeModel",
    "GeminiModel",
    "InvalidModelOutput",
    "LanguageModel",
    "ModelNotConfigured",
    "OutputRejected",
    "ProviderFailure",
    "QuotaReached",
    "build_model",
]


def build_model(settings: Settings) -> LanguageModel:
    """The configured provider. Called at start-up, so a missing key stops the service with a clear message."""
    if settings.ai_provider == "gemini":
        return GeminiModel(settings)
    return FakeModel(output_retries=settings.output_retries)
