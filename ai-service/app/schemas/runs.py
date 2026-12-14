"""What the API sends to start a run, and the answer."""

from uuid import UUID

from pydantic import Field

from app.schemas.base import ApiModel


class RunRequest(ApiModel):
    run_id: UUID
    dispatch_id: UUID
    event_id: UUID
    correlation_id: str = Field(min_length=1, max_length=64, pattern=r"^[A-Za-z0-9:_.-]+$")


class RunAccepted(ApiModel):
    run_id: UUID
    duplicate: bool
