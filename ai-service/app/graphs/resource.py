"""The resource workflow: collect, baseline, suggest, validate, submit.

The needs and their candidate catalog arrive in the run request (the API computed them); nothing here reads a
database or adds an item. ``baseline`` fixes what each need would get without any model (the greedy fill of the
platform's own rules), so a run without candidates, or a need the model leaves out, is still described. The
model's answer is checked against the candidate lists twice: while it answers (so it can correct itself) and again
before it is submitted. The API validates the proposal once more, clamps quantities into the band and rebuilds
every fact itself.
"""

from collections.abc import Awaitable, Callable
from typing import TypedDict

from langgraph.graph import END, START, StateGraph

from app.agents.resource import asked_needs, check_answer, choose_equipment
from app.graphs.planning import RunScope
from app.schemas.proposal import CostEstimate, ProposalSubmission, RequirementsSummary
from app.schemas.resource import (
    ResourceAnswer,
    ResourceProposalSubmission,
    ResourceRunInput,
    SubmittedChoice,
    SubmittedLine,
)

RESOURCE_STEPS: dict[str, int] = {
    "collect_needs": 15,
    "baseline_quantities": 30,
    "suggest_equipment": 65,
    "validate_choices": 85,
    "submit_resources": 95,
}


class ResourceState(TypedDict, total=False):
    run: ResourceRunInput
    baseline: dict[str, list[tuple[str, int]]]
    answer: ResourceAnswer


ResourceNode = Callable[[ResourceState], Awaitable[ResourceState]]


def greedy_baseline(run: ResourceRunInput) -> dict[str, list[tuple[str, int]]]:
    """Per need, the candidates in order, each as far as it is free, up to the baseline (the API's own rule)."""
    result: dict[str, list[tuple[str, int]]] = {}
    for need in asked_needs(run):
        remaining = need.baseline_quantity
        picks: list[tuple[str, int]] = []
        for candidate in need.candidates:
            take = min(remaining, max(candidate.available, 0))
            if take > 0 and len(picks) < 3:
                picks.append((str(candidate.equipment_id), take))
                remaining -= take
            if remaining == 0:
                break
        if remaining > 0:
            if picks:
                last_id, last_quantity = picks[-1]
                picks[-1] = (last_id, last_quantity + remaining)
            else:
                picks.append((str(need.candidates[0].equipment_id), remaining))
        result[need.key] = picks
    return result


def build_resource_graph(scope: RunScope):  # type: ignore[no-untyped-def]
    """The compiled graph for one resource run."""

    async def collect_needs(state: ResourceState) -> ResourceState:
        run = scope.request.resource
        if run is None:
            raise ValueError("a resource run needs its needs")
        return {"run": run}

    async def baseline(state: ResourceState) -> ResourceState:
        return {"baseline": greedy_baseline(state["run"])}

    async def suggest(state: ResourceState) -> ResourceState:
        if not asked_needs(state["run"]):
            return {"answer": ResourceAnswer()}
        return {"answer": await choose_equipment(scope.model, state["run"], scope.budget)}

    async def validate(state: ResourceState) -> ResourceState:
        if asked_needs(state["run"]):
            check_answer(state["answer"], state["run"])
        return {}

    async def submit(state: ResourceState) -> ResourceState:
        run, answer = state["run"], state["answer"]
        proposal = ProposalSubmission(
            run_id=scope.request.run_id,
            dispatch_id=scope.request.dispatch_id,
            requirements=RequirementsSummary(
                expected_attendance=run.event.expected_attendance,
                preferred_window=run.window,
                format="InPerson",
                currency=run.event.currency,
                summary="Equipment choices among the catalog items the platform matched to each need.",
            ),
            cost_estimate=CostEstimate(total="0.00", currency=run.event.currency),
            resource_proposal=ResourceProposalSubmission(
                lines=[
                    SubmittedLine(
                        need_key=line.need_key,
                        choices=[
                            SubmittedChoice(
                                equipment_id=c.equipment_id,
                                quantity=c.quantity,
                                reason=c.reason,
                                caveats=list(c.caveats),
                                substitution_note=c.substitution_note,
                            )
                            for c in line.choices
                        ],
                        note=line.note,
                    )
                    for line in answer.lines
                ],
                note=answer.note,
            ),
        )
        await scope.client.submit_proposal(proposal, scope.request_id)
        return {}

    nodes: dict[str, ResourceNode] = {
        "collect_needs": collect_needs,
        "baseline_quantities": baseline,
        "suggest_equipment": suggest,
        "validate_choices": validate,
        "submit_resources": submit,
    }
    graph = StateGraph(ResourceState)
    previous = START
    for name, node in nodes.items():
        graph.add_node(name, _reporting(scope, name, node))  # type: ignore[call-overload]
        graph.add_edge(previous, name)
        previous = name
    graph.add_edge(previous, END)
    return graph.compile()


def _reporting(scope: RunScope, name: str, node: ResourceNode) -> ResourceNode:
    async def run(state: ResourceState) -> ResourceState:
        scope.current_step = name
        await scope.progress(name, "Running", scope.percent)
        result = await node(state)
        # The last step ends with the proposal, which closes the run: nothing is reported after it.
        if name != "submit_resources":
            await scope.progress(name, "Succeeded", RESOURCE_STEPS[name])
        return result

    return run
