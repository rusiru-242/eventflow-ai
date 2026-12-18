"""Proposal schema 1.0, as POST /api/v1/ai/proposals accepts it (mirrors ProposalV1 of the API contract)."""

from typing import Literal
from uuid import UUID

from pydantic import Field

from app.schemas.base import ApiModel
from app.schemas.budget import BudgetAdviceSubmission
from app.schemas.common import MONEY, Category, Severity
from app.schemas.context import TimeWindow
from app.schemas.plan import PlanningSection
from app.schemas.resource import ResourceProposalSubmission
from app.schemas.venue import VenueShortlistSubmission

Text = Field(min_length=1, max_length=500)


class RequirementsSummary(ApiModel):
    expected_attendance: int = Field(ge=0)
    preferred_window: TimeWindow | None = None
    duration_hours: float | None = None
    format: str
    required_venue_features: list[str] = Field(default_factory=list, max_length=20)
    budget_limit: str | None = None
    currency: str | None = None
    summary: str = Text


class VenueOption(ApiModel):
    venue_id: UUID
    rank: int = Field(ge=1, le=100)
    window: TimeWindow
    fit_reasons: list[str] = Field(default_factory=list, max_length=20)
    conflicts: list[str] = Field(default_factory=list, max_length=20)
    price_estimate: str | None = Field(default=None, pattern=MONEY)
    currency: str


class ResourcePlanLine(ApiModel):
    equipment_id: UUID
    quantity: int = Field(ge=1, le=100_000)
    window: TimeWindow
    alternatives: list[UUID] = Field(default_factory=list, max_length=10)
    shortage: int = Field(ge=0)


class CostLine(ApiModel):
    category: Category
    description: str = Text
    amount: str = Field(pattern=MONEY)


class CostEstimate(ApiModel):
    lines: list[CostLine] = Field(default_factory=list, max_length=50)
    total: str = Field(pattern=MONEY)
    currency: str


class Risk(ApiModel):
    code: str = Text
    severity: Severity
    message: str = Text


class RequiredApproval(ApiModel):
    role: str = Text
    min_approvals: int = Field(ge=1, le=20)
    reason: str = Text


class ProposalSubmission(ApiModel):
    run_id: UUID
    dispatch_id: UUID
    schema_version: Literal["1.0"] = "1.0"
    requirements: RequirementsSummary
    venue_options: list[VenueOption] = Field(default_factory=list, max_length=10)
    resource_plan: list[ResourcePlanLine] = Field(default_factory=list, max_length=50)
    cost_estimate: CostEstimate
    risks: list[Risk] = Field(default_factory=list, max_length=20)
    required_approvals: list[RequiredApproval] = Field(default_factory=list, max_length=10)
    compliance_flags: list[Risk] = Field(default_factory=list, max_length=20)
    # Added in Phase 14 (optional, so schema 1.0 stays valid): the planning agent's sections.
    plan: PlanningSection | None = None
    # Added in Phase 15 (optional): the venue agent's soft-fit scores for the run's candidates.
    venue_shortlist: VenueShortlistSubmission | None = None
    # Added in Phase 16 (optional): the resource agent's choices among the run's candidate items.
    resource_proposal: ResourceProposalSubmission | None = None
    # Added in Phase 17 (optional): the budget agent's explanations and ranking of the run's candidate fixes.
    budget_advice: BudgetAdviceSubmission | None = None
