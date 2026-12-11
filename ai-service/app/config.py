"""Service configuration loaded from environment variables."""

from functools import lru_cache

from pydantic import SecretStr
from pydantic_settings import BaseSettings, SettingsConfigDict


class Settings(BaseSettings):
    """All settings are optional in Phase 01.

    Secrets use ``SecretStr`` so they are masked in ``repr``/logs. This service never
    receives database credentials: it reaches data only through the EventFlow API.
    """

    model_config = SettingsConfigDict(env_file=".env", env_file_encoding="utf-8", extra="ignore")

    backend_base_url: str | None = None
    service_shared_secret: SecretStr | None = None
    llm_provider: str | None = None
    llm_api_key: SecretStr | None = None
    llm_model: str | None = None


@lru_cache
def get_settings() -> Settings:
    return Settings()
