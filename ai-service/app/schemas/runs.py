"""What the API sends to start a run, and the answer."""

from uuid import UUID

from pydantic import Field

from app.schemas.base import ApiModel
from app.schemas.budget import BudgetRunInput
from app.schemas.resource import ResourceRunInput
from app.schemas.venue import VenueRunInput


class RunRequest(ApiModel):
    run_id: UUID
    dispatch_id: UUID
    event_id: UUID
    correlation_id: str = Field(min_length=1, max_length=64, pattern=r"^[A-Za-z0-9:_.-]+$")
    # Present for a venue run: the closed candidate list (the planning run has none).
    venue: VenueRunInput | None = None
    # Present for a resource run: the need lines with their closed candidate catalog.
    resource: ResourceRunInput | None = None
    # Present for a budget run: the rule results and the closed list of candidate fixes (effects computed by the API).
    budget: BudgetRunInput | None = None


class RunAccepted(ApiModel):
    run_id: UUID
    duplicate: bool
