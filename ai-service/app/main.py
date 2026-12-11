"""FastAPI application entry point."""

from fastapi import FastAPI

from app.schemas.health import HealthResponse


def create_app() -> FastAPI:
    application = FastAPI(
        title="EventFlow AI Service",
        version="0.1.0",
        description="Internal agent service. Only the EventFlow API calls it; it never accesses the database.",
    )

    @application.get("/health", response_model=HealthResponse, tags=["system"])
    async def health() -> HealthResponse:
        return HealthResponse(status="ok")

    return application


app = create_app()
