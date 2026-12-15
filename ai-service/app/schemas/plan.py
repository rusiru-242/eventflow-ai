"""The planning section of proposal schema 1.0 (an optional, additive part) and what the model is asked to write.

Every text the model writes is cleaned (no links, HTML or markdown links) before its length is checked, so a field that
is still too long, or empty after cleaning, fails validation and the model is asked again.
"""

from typing import Annotated, Literal

from pydantic import AfterValidator, BeforeValidator, ConfigDict, Field

from app.core.scrub import clean_output
from app.schemas.base import ApiModel
from app.schemas.common import MONEY, Category


def _clean(value: object) -> object:
    return clean_output(value) if isinstance(value, str) else value


def _not_blank(value: str) -> str:
    if not value.strip():
        raise ValueError("must not be empty")
    return value


Title = Annotated[str, BeforeValidator(_clean), AfterValidator(_not_blank), Field(max_length=120)]
Sentence = Annotated[str, BeforeValidator(_clean), AfterValidator(_not_blank), Field(max_length=300)]
Short = Annotated[str, BeforeValidator(_clean), AfterValidator(_not_blank), Field(max_length=80)]
Summary = Annotated[str, BeforeValidator(_clean), AfterValidator(_not_blank), Field(max_length=500)]


class StrictModel(ApiModel):
    """The model's own answer: a field we did not ask for is an error, not something to carry along."""

    model_config = ConfigDict(extra="forbid")


class AgendaItem(StrictModel):
    title: Title
    start_offset_minutes: int = Field(ge=0, le=60 * 24 * 14)
    duration_minutes: int = Field(ge=5, le=60 * 24)
    description: Sentence | None = None


class PlanTask(StrictModel):
    title: Title
    due_days_before_event: int = Field(ge=0, le=365)
    priority: Literal["Low", "Medium", "High"] = "Medium"


class VenueCriteria(StrictModel):
    min_capacity: int = Field(ge=0, le=1_000_000)
    required_features: list[Short] = Field(default_factory=list, max_length=20)
    preferred_features: list[Short] = Field(default_factory=list, max_length=20)
    notes: Sentence | None = None


class EquipmentNeed(StrictModel):
    category: Short
    quantity: int = Field(ge=0, le=10_000)
    notes: Sentence | None = None


class BudgetOutlineLine(StrictModel):
    category: Category
    description: Title
    amount: str = Field(pattern=MONEY)


class BudgetOutline(StrictModel):
    lines: list[BudgetOutlineLine] = Field(default_factory=list, max_length=20)
    total: str = Field(pattern=MONEY)
    currency: str = Field(min_length=3, max_length=3)


class PlanRisk(StrictModel):
    message: Sentence
    severity: Literal["Info", "Warning", "Blocking"] = "Info"


class PlanningSection(StrictModel):
    """Agenda and tasks are relative to the event start; nothing here is a date the model chose."""

    agenda: list[AgendaItem] = Field(default_factory=list, max_length=40)
    tasks: list[PlanTask] = Field(default_factory=list, max_length=40)
    venue_criteria: VenueCriteria
    equipment_needs: list[EquipmentNeed] = Field(default_factory=list, max_length=30)
    budget_outline: BudgetOutline
    assumptions: list[Sentence] = Field(default_factory=list, max_length=10)


class PlanDraft(StrictModel):
    """What the model is asked for."""

    summary: Summary
    plan: PlanningSection
    risks: list[PlanRisk] = Field(default_factory=list, max_length=8)
