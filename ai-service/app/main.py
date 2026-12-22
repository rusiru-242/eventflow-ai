"""FastAPI application entry point."""

from collections.abc import AsyncIterator, Awaitable, Callable
from contextlib import asynccontextmanager

import httpx
from fastapi import FastAPI, Request, Response

from app.api.routes import router
from app.clients.backend import BackendClient
from app.core.config import Settings, get_settings
from app.core.logging import configure_logging, register_secret, request_id_var, safe_request_id
from app.graphs.runner import RunManager
from app.llm import LanguageModel, build_model


def create_app(
    settings: Settings | None = None,
    model: LanguageModel | None = None,
    backend_transport: httpx.AsyncBaseTransport | None = None,
) -> FastAPI:
    """The application. A provider that cannot be used stops it here, with the reason."""
    settings = settings or get_settings()
    if settings.provider_api_key:
        register_secret(settings.provider_api_key.get_secret_value())  # never in a log line, wherever it turns up
    model = model or build_model(settings)
    configure_logging(settings.log_level)
    http = httpx.AsyncClient(base_url=settings.backend_base_url or "", timeout=10, transport=backend_transport)
    manager = RunManager(BackendClient(http, settings), model, settings)

    @asynccontextmanager
    async def lifespan(_: FastAPI) -> AsyncIterator[None]:
        if problems := settings.production_problems():
            # Fail the start with the reasons (names only), instead of an AI service that answers 401 to everything.
            raise RuntimeError("The AI service refuses to start in production: " + " ".join(problems))
        yield
        await manager.close()
        await http.aclose()

    application = FastAPI(
        title="EventFlow AI Service",
        version="0.2.0",
        description="Internal agent service. Only the EventFlow API calls it; it never accesses the database.",
        lifespan=lifespan,
        docs_url=None,
        redoc_url=None,
        openapi_url=None,
    )
    application.state.settings = settings
    application.state.runs = manager
    application.include_router(router)

    @application.middleware("http")
    async def request_id(request: Request, call_next: Callable[[Request], Awaitable[Response]]) -> Response:
        request_id_var.set(safe_request_id(request.headers.get("X-Request-ID")))
        return await call_next(request)

    return application


app = create_app()
