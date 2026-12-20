"""The resource run: what the API sends (need lines with a closed catalog) and what the resource agent may answer.

The candidates are catalog facts the API computed (availability at the exact peak included). The model only chooses
among them, suggests quantities inside the band the API set, and writes a short reason, caveats and a substitution
note. It cannot add an item, a price, an availability or a cost.
"""

from uuid import UUID

from pydantic import Field

from app.schemas.base import ApiModel, CurrencyCode, Money, TimeZoneName
from app.schemas.context import TimeWindow
from app.schemas.plan import Sentence, StrictModel
from app.schemas.venue import Caveat

MAX_QUANTITY = 10_000
MAX_ITEMS_PER_LINE = 10


class ResourceEvent(ApiModel):
    title: str
    description: str | None = None
    expected_attendance: int
    time_zone: TimeZoneName
    currency: CurrencyCode


class ResourceBand(ApiModel):
    min: int
    max: int


class ResourceCandidate(ApiModel):
    equipment_id: UUID
    name: str
    category: str
    description: str | None = None  # written by staff: untrusted text
    is_serialized: bool = False
    capacity: int = 0
    available: int = 0
    daily_rate: Money = "0.00"
    currency: CurrencyCode = "LKR"


class ResourceNeed(ApiModel):
    key: str
    label: str  # as an organizer or a planner wrote it: untrusted text
    notes: str | None = None
    baseline_quantity: int
    band: ResourceBand
    candidates: list[ResourceCandidate] = Field(default_factory=list, max_length=20)


class ResourceRunInput(ApiModel):
    """Inside the run request. The AI service never queries a database: this is all it knows."""

    event: ResourceEvent
    window: TimeWindow
    needs: list[ResourceNeed] = Field(default_factory=list, max_length=50)


class ResourceChoice(StrictModel):
    equipment_id: UUID
    quantity: int = Field(ge=1, le=MAX_QUANTITY)
    reason: Sentence
    caveats: list[Caveat] = Field(default_factory=list, max_length=5)
    substitution_note: Caveat | None = None


class ResourceLineAnswer(StrictModel):
    need_key: str = Field(min_length=1, max_length=200)
    choices: list[ResourceChoice] = Field(min_length=1, max_length=MAX_ITEMS_PER_LINE)
    note: Sentence | None = None


class ResourceAnswer(StrictModel):
    """What the model is asked for: one batched answer for all needs that have candidates."""

    lines: list[ResourceLineAnswer] = Field(default_factory=list, max_length=50)
    note: Sentence | None = None


class SubmittedChoice(ApiModel):
    equipment_id: UUID
    quantity: int
    reason: str
    caveats: list[str] = Field(default_factory=list)
    substitution_note: str | None = None


class SubmittedLine(ApiModel):
    need_key: str
    choices: list[SubmittedChoice] = Field(default_factory=list)
    note: str | None = None


class ResourceProposalSubmission(ApiModel):
    """The ``resourceProposal`` section of the proposal (additive and optional in schema 1.0)."""

    lines: list[SubmittedLine] = Field(default_factory=list, max_length=50)
    note: str | None = None
