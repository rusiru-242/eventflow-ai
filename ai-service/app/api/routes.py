"""Health (open, and saying nothing about the inside) and runs (service token only)."""

from typing import Annotated

from fastapi import APIRouter, Depends, Header, HTTPException, status
from fastapi.responses import JSONResponse

from app.api.deps import require_api, run_manager, settings_of
from app.core.config import Settings
from app.graphs.runner import Busy, KeyReused, RunManager
from app.schemas.health import HealthResponse
from app.schemas.runs import RunAccepted, RunRequest

router = APIRouter()


@router.get("/health/live", response_model=HealthResponse, tags=["system"])
async def live() -> HealthResponse:
    return HealthResponse(status="ok")


@router.get("/health/ready", response_model=HealthResponse, tags=["system"])
async def ready(settings: Annotated[Settings, Depends(settings_of)]) -> HealthResponse | JSONResponse:
    if settings.is_ready:
        return HealthResponse(status="ok")
    return JSONResponse({"status": "unavailable"}, status.HTTP_503_SERVICE_UNAVAILABLE)


@router.post(
    "/v1/runs",
    status_code=status.HTTP_202_ACCEPTED,
    response_model=RunAccepted,
    dependencies=[Depends(require_api)],
    tags=["runs"],
)
async def start_run(
    body: RunRequest,
    manager: Annotated[RunManager, Depends(run_manager)],
    idempotency_key: Annotated[str, Header(alias="Idempotency-Key")],
) -> RunAccepted:
    if idempotency_key.replace("-", "").lower() != body.dispatch_id.hex:
        raise HTTPException(status.HTTP_400_BAD_REQUEST, "Idempotency-Key must be the dispatch id.")
    try:
        duplicate = manager.submit(body)
    except KeyReused as error:
        raise HTTPException(status.HTTP_409_CONFLICT, "The key was used for another run.") from error
    except Busy as error:
        raise HTTPException(status.HTTP_503_SERVICE_UNAVAILABLE, "The service is busy.") from error
    return RunAccepted(run_id=body.run_id, duplicate=duplicate)
