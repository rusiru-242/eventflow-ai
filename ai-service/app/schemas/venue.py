"""The venue run: what the API sends (a closed candidate list) and what the venue agent may answer.

The candidates are facts the API computed. The model adds only a soft-fit score from 0 to 5, a short reason and caveats
for venues that are in that list; it cannot add a venue, a price, an availability or a cost.
"""

from typing import Annotated
from uuid import UUID

from pydantic import Field

from app.schemas.base import ApiModel, CurrencyCode, Money, TimeZoneName
from app.schemas.context import TimeWindow
from app.schemas.plan import Sentence, StrictModel


class VenueEvent(ApiModel):
    title: str
    description: str | None = None
    category: str | None = None
    expected_attendance: int
    time_zone: TimeZoneName
    currency: CurrencyCode
    budget_ceiling: Money | None = None


class VenueFilters(ApiModel):
    attendees: int | None = None
    budget_share_percent: int | None = None
    required_features: list[str] = Field(default_factory=list)
    setup_minutes: int = 0
    teardown_minutes: int = 0


class VenueCandidate(ApiModel):
    venue_id: UUID
    name: str
    city: str
    capacity: int
    features: list[str] = Field(default_factory=list)
    description: str | None = None  # written by the venue's manager: untrusted text
    price: Money
    currency: CurrencyCode
    deterministic_score: int
    missing_features: list[str] = Field(default_factory=list)


class VenueRunInput(ApiModel):
    """Inside the run request. The AI service never queries a database: this is all it knows."""

    event: VenueEvent
    window: TimeWindow
    filters: VenueFilters = Field(default_factory=VenueFilters)
    candidates: list[VenueCandidate] = Field(default_factory=list, max_length=50)


Caveat = Annotated[str, Sentence.__metadata__[0], Sentence.__metadata__[1], Field(max_length=200)]


class VenueScore(StrictModel):
    venue_id: UUID
    soft_fit: float = Field(ge=0, le=5)
    reason: Sentence
    caveats: list[Caveat] = Field(default_factory=list, max_length=5)


class VenueScores(StrictModel):
    """What the model is asked for: one batched answer for all candidates."""

    scores: list[VenueScore] = Field(default_factory=list, max_length=50)
    note: Sentence | None = None


class ShortlistScore(ApiModel):
    venue_id: UUID
    soft_fit: float
    reason: str
    caveats: list[str] = Field(default_factory=list)


class VenueShortlistSubmission(ApiModel):
    """The ``venueShortlist`` section of the proposal (additive and optional in schema 1.0)."""

    scores: list[ShortlistScore] = Field(default_factory=list, max_length=50)
    note: str | None = None
