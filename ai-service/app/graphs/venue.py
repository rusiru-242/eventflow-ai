"""The venue workflow: collect, score, validate, submit.

The candidates arrive in the run request (the API computed them); nothing here reads a database or adds a venue. The
model's answer is checked against the candidate list twice: while it answers (so it can correct itself) and again
before it is submitted. The API validates the proposal once more, then rebuilds every fact itself.
"""

from collections.abc import Awaitable, Callable
from typing import TypedDict

from langgraph.graph import END, START, StateGraph

from app.agents.venue import check_scores, score_venues
from app.graphs.planning import RunScope
from app.schemas.proposal import CostEstimate, ProposalSubmission, RequirementsSummary
from app.schemas.venue import ShortlistScore, VenueRunInput, VenueScores, VenueShortlistSubmission

VENUE_STEPS: dict[str, int] = {
    "collect_candidates": 20,
    "score_venues": 60,
    "validate_scores": 80,
    "submit_shortlist": 95,
}


class VenueState(TypedDict, total=False):
    run: VenueRunInput
    scores: VenueScores


VenueNode = Callable[[VenueState], Awaitable[VenueState]]


def build_venue_graph(scope: RunScope):  # type: ignore[no-untyped-def]
    """The compiled graph for one venue run."""

    async def collect_candidates(state: VenueState) -> VenueState:
        run = scope.request.venue
        if run is None:
            raise ValueError("a venue run needs its candidates")
        return {"run": run}

    async def score(state: VenueState) -> VenueState:
        if not state["run"].candidates:
            return {"scores": VenueScores()}
        return {"scores": await score_venues(scope.model, state["run"], scope.budget)}

    async def validate(state: VenueState) -> VenueState:
        if state["run"].candidates:
            check_scores(state["scores"], state["run"])
        return {}

    async def submit(state: VenueState) -> VenueState:
        run, scores = state["run"], state["scores"]
        proposal = ProposalSubmission(
            run_id=scope.request.run_id,
            dispatch_id=scope.request.dispatch_id,
            requirements=RequirementsSummary(
                expected_attendance=run.event.expected_attendance,
                preferred_window=run.window,
                format="InPerson",
                budget_limit=run.event.budget_ceiling,
                currency=run.event.currency,
                summary="Soft-fit opinions on the venues the platform shortlisted.",
            ),
            cost_estimate=CostEstimate(total="0.00", currency=run.event.currency),
            venue_shortlist=VenueShortlistSubmission(
                scores=[
                    ShortlistScore(venue_id=s.venue_id, soft_fit=s.soft_fit, reason=s.reason, caveats=list(s.caveats))
                    for s in scores.scores
                ],
                note=scores.note,
            ),
        )
        await scope.client.submit_proposal(proposal, scope.request_id)
        return {}

    nodes: dict[str, VenueNode] = {
        "collect_candidates": collect_candidates,
        "score_venues": score,
        "validate_scores": validate,
        "submit_shortlist": submit,
    }
    graph = StateGraph(VenueState)
    previous = START
    for name, node in nodes.items():
        graph.add_node(name, _reporting(scope, name, node))  # type: ignore[call-overload]
        graph.add_edge(previous, name)
        previous = name
    graph.add_edge(previous, END)
    return graph.compile()


def _reporting(scope: RunScope, name: str, node: VenueNode) -> VenueNode:
    async def run(state: VenueState) -> VenueState:
        scope.current_step = name
        await scope.progress(name, "Running", scope.percent)
        result = await node(state)
        # The last step ends with the proposal, which closes the run: nothing is reported after it.
        if name != "submit_shortlist":
            await scope.progress(name, "Succeeded", VENUE_STEPS[name])
        return result

    return run
