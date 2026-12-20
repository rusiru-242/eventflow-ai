"""The budget run: what the API sends (rule results, a closed list of candidate fixes) and what the agent may answer.

Every figure here is the API's: the rule engine decided which rules fail, and every fix's effect was recomputed by the
engine on a copy of the budget. The model only explains the rules in plain words and puts the supplied fixes in an order
with a reason and a trade-off each. It cannot add a fix, change a rule's result, state a verdict or write a number.
"""

from pydantic import Field

from app.schemas.base import ApiModel, CurrencyCode, Money
from app.schemas.plan import Sentence, StrictModel
from app.schemas.venue import Caveat

MAX_RULES = 30
MAX_FIXES = 50
MAX_RISKS = 5


class BudgetEvent(ApiModel):
    title: str
    description: str | None = None
    expected_attendance: int
    currency: CurrencyCode


class BudgetLine(ApiModel):
    id: str
    category: str
    description: str  # written by an organizer: untrusted text
    quantity: Money
    unit_cost: Money
    amount: Money


class BudgetRule(ApiModel):
    code: str
    name: str  # written by an administrator: untrusted text
    rule_type: str
    severity: str
    passed: bool
    message: str
    details: dict[str, str] = Field(default_factory=dict)


class RuleChange(ApiModel):
    rule_code: str
    passed_before: bool
    passed_after: bool


class FixEffect(ApiModel):
    total_before: Money
    total_after: Money
    delta: Money
    failing_before: int
    failing_after: int
    rule_changes: list[RuleChange] = Field(default_factory=list)


class BudgetFix(ApiModel):
    id: str
    kind: str
    title: str  # holds the organizer's line text: untrusted
    category: str
    new_quantity: Money
    new_amount: Money
    effect: FixEffect


class BudgetContext(ApiModel):
    plan_total: Money | None = None
    venue_holds: Money | None = None
    equipment_holds: Money | None = None
    line_count: int = 0


class BudgetApproval(ApiModel):
    policy_found: bool = False
    policy_name: str | None = None
    min_approvals: int = 0
    required_role: str | None = None
    note: str = ""


class BudgetRunInput(ApiModel):
    """Inside the run request. The AI service never queries a database: this is all it knows."""

    event: BudgetEvent
    total: Money
    limit: Money
    lines: list[BudgetLine] = Field(default_factory=list, max_length=200)
    rules: list[BudgetRule] = Field(default_factory=list, max_length=MAX_RULES)
    fixes: list[BudgetFix] = Field(default_factory=list, max_length=MAX_FIXES)
    context: BudgetContext = Field(default_factory=BudgetContext)
    approval: BudgetApproval = Field(default_factory=BudgetApproval)


class RuleExplanation(StrictModel):
    rule_code: str = Field(min_length=1, max_length=100)
    text: Sentence


class FixRecommendation(StrictModel):
    fix_id: str = Field(min_length=1, max_length=100)
    reason: Sentence
    trade_off: Caveat | None = None


class BudgetAnswer(StrictModel):
    """What the model is asked for: one batched answer. The order of ``recommendations`` is its ranking (best first)."""

    explanations: list[RuleExplanation] = Field(default_factory=list, max_length=MAX_RULES)
    recommendations: list[FixRecommendation] = Field(default_factory=list, max_length=MAX_FIXES)
    risks: list[Caveat] = Field(default_factory=list, max_length=MAX_RISKS)
    note: Sentence | None = None


class SubmittedExplanation(ApiModel):
    rule_code: str
    text: str


class SubmittedRecommendation(ApiModel):
    fix_id: str
    reason: str
    trade_off: str | None = None


class BudgetAdviceSubmission(ApiModel):
    """The ``budgetAdvice`` section of the proposal (additive and optional in schema 1.0)."""

    explanations: list[SubmittedExplanation] = Field(default_factory=list)
    recommendations: list[SubmittedRecommendation] = Field(default_factory=list)
    risks: list[str] = Field(default_factory=list)
    note: str | None = None
