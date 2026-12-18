"""The budget workflow: collect, explain, rank, validate, submit.

The rule results and the closed list of candidate fixes arrive in the run request (the API's rule engine computed them,
fix effects included); nothing here reads a database, evaluates a rule or adds a fix. One model call explains the
failing rules and ranks the supplied fixes. The answer is checked against the run's rules, fixes and figures twice:
while the model answers (so it can correct itself) and again before it is submitted. The API validates it once more.
"""

from collections.abc import Awaitable, Callable
from typing import TypedDict

from langgraph.graph import END, START, StateGraph

from app.agents.budget import check_answer, explain_and_rank, failing_rules
from app.graphs.planning import RunScope
from app.schemas.budget import (
    BudgetAdviceSubmission,
    BudgetAnswer,
    BudgetRunInput,
    SubmittedExplanation,
    SubmittedRecommendation,
)
from app.schemas.proposal import CostEstimate, ProposalSubmission, RequirementsSummary

BUDGET_STEPS: dict[str, int] = {
    "collect_budget": 15,
    "explain_rules": 60,
    "rank_fixes": 75,
    "validate_advice": 88,
    "submit_advice": 95,
}


class BudgetState(TypedDict, total=False):
    run: BudgetRunInput
    answer: BudgetAnswer


BudgetNode = Callable[[BudgetState], Awaitable[BudgetState]]


def build_budget_graph(scope: RunScope):  # type: ignore[no-untyped-def]
    """The compiled graph for one budget run."""

    async def collect_budget(state: BudgetState) -> BudgetState:
        run = scope.request.budget
        if run is None:
            raise ValueError("a budget run needs its rules and fixes")
        return {"run": run}

    async def explain(state: BudgetState) -> BudgetState:
        run = state["run"]
        if not failing_rules(run):
            return {"answer": BudgetAnswer()}
        return {"answer": await explain_and_rank(scope.model, run, scope.budget)}

    async def rank(state: BudgetState) -> BudgetState:
        # The model's order is its ranking; nothing is re-ordered or added here. Duplicates cannot reach this step.
        return {}

    async def validate(state: BudgetState) -> BudgetState:
        if failing_rules(state["run"]):
            check_answer(state["answer"], state["run"])
        return {}

    async def submit(state: BudgetState) -> BudgetState:
        run, answer = state["run"], state["answer"]
        proposal = ProposalSubmission(
            run_id=scope.request.run_id,
            dispatch_id=scope.request.dispatch_id,
            requirements=RequirementsSummary(
                expected_attendance=run.event.expected_attendance,
                format="InPerson",
                currency=run.event.currency,
                summary="Explanations of the budget rules and an order for the platform's candidate fixes.",
            ),
            cost_estimate=CostEstimate(total="0.00", currency=run.event.currency),
            budget_advice=BudgetAdviceSubmission(
                explanations=[SubmittedExplanation(rule_code=e.rule_code, text=e.text) for e in answer.explanations],
                recommendations=[
                    SubmittedRecommendation(fix_id=r.fix_id, reason=r.reason, trade_off=r.trade_off)
                    for r in answer.recommendations
                ],
                risks=list(answer.risks),
                note=answer.note,
            ),
        )
        await scope.client.submit_proposal(proposal, scope.request_id)
        return {}

    nodes: dict[str, BudgetNode] = {
        "collect_budget": collect_budget,
        "explain_rules": explain,
        "rank_fixes": rank,
        "validate_advice": validate,
        "submit_advice": submit,
    }
    graph = StateGraph(BudgetState)
    previous = START
    for name, node in nodes.items():
        graph.add_node(name, _reporting(scope, name, node))  # type: ignore[call-overload]
        graph.add_edge(previous, name)
        previous = name
    graph.add_edge(previous, END)
    return graph.compile()


def _reporting(scope: RunScope, name: str, node: BudgetNode) -> BudgetNode:
    async def run(state: BudgetState) -> BudgetState:
        scope.current_step = name
        await scope.progress(name, "Running", scope.percent)
        result = await node(state)
        # The last step ends with the proposal, which closes the run: nothing is reported after it.
        if name != "submit_advice":
            await scope.progress(name, "Succeeded", BUDGET_STEPS[name])
        return result

    return run
