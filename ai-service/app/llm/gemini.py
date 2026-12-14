"""Google Gemini. A stub until Phase 14: it checks configuration and makes no network call."""

from pydantic import BaseModel

from app.core.config import Settings
from app.llm.base import CallBudget, LanguageModel, ModelNotConfigured


class GeminiModel(LanguageModel):
    """Phase 14 builds a Pydantic AI Google model here, with the configured model name, timeout and token limit."""

    def __init__(self, settings: Settings) -> None:
        if not settings.gemini_api_key or not settings.gemini_api_key.get_secret_value().strip():
            raise ModelNotConfigured("Gemini is not configured: AI_PROVIDER=gemini needs GEMINI_API_KEY.")
        if not settings.gemini_model:
            raise ModelNotConfigured("Gemini is not configured: AI_PROVIDER=gemini needs GEMINI_MODEL.")
        self.name = settings.gemini_model

    async def generate[T: BaseModel](self, instructions: str, data: str, output_type: type[T], budget: CallBudget) -> T:
        raise ModelNotConfigured("The Gemini provider is not implemented yet (Phase 14). Use AI_PROVIDER=fake.")
