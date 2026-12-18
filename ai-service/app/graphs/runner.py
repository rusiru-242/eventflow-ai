"""Accepts runs (idempotently) and executes them in the background, within time, step and call limits."""

import asyncio
import logging
import time
from collections import OrderedDict
from uuid import UUID

from langgraph.errors import GraphRecursionError

from app.clients.backend import BackendClient, BackendError, RunNotActive
from app.core.config import Settings
from app.core.logging import request_id_var, run_id_var
from app.graphs.budget import build_budget_graph
from app.graphs.planning import RunScope, build_graph
from app.graphs.resource import build_resource_graph
from app.graphs.venue import build_venue_graph
from app.llm.base import (
    CallBudget,
    CallBudgetExceeded,
    InvalidModelOutput,
    LanguageModel,
    ModelNotConfigured,
    ProviderFailure,
    QuotaReached,
)
from app.schemas.runs import RunRequest

logger = logging.getLogger(__name__)

REMEMBERED_DISPATCHES = 1000


def _agent(request: RunRequest) -> str:
    """The per-agent daily budget a run counts against."""
    return "venue" if request.venue else "resource" if request.resource else "budget" if request.budget else "planning"


class Busy(Exception):
    """As many runs as allowed are already executing."""


class KeyReused(Exception):
    """The idempotency key belongs to another run."""


class RunManager:
    """Accepted dispatches are remembered in memory. After a restart the API notices silent runs and fails them."""

    def __init__(self, client: BackendClient, model: LanguageModel, settings: Settings) -> None:
        self._client = client
        self._model = model
        self._settings = settings
        self._accepted: OrderedDict[UUID, UUID] = OrderedDict()  # dispatch id -> run id
        self._tasks: set[asyncio.Task[None]] = set()

    def submit(self, request: RunRequest) -> bool:
        """Starts the run unless this dispatch was accepted before. Returns True for a duplicate."""
        if (known := self._accepted.get(request.dispatch_id)) is not None:
            if known != request.run_id:
                raise KeyReused
            return True
        if len(self._tasks) >= self._settings.max_concurrent_runs:
            raise Busy
        self._accepted[request.dispatch_id] = request.run_id
        while len(self._accepted) > REMEMBERED_DISPATCHES:
            self._accepted.popitem(last=False)
        task = asyncio.create_task(self.execute(request))
        self._tasks.add(task)
        task.add_done_callback(self._tasks.discard)
        return False

    async def wait_idle(self) -> None:
        while self._tasks:
            await asyncio.gather(*self._tasks, return_exceptions=True)

    async def close(self) -> None:
        for task in self._tasks:
            task.cancel()
        await asyncio.gather(*self._tasks, return_exceptions=True)

    async def execute(self, request: RunRequest) -> None:
        run_id_var.set(str(request.run_id))
        request_id_var.set(request.correlation_id)
        budget = CallBudget(self._settings.run_call_budget, agent=_agent(request))
        scope = RunScope(
            request,
            self._client,
            self._model,
            budget,
            budget_tolerance_percent=self._settings.ai_budget_tolerance_percent,
        )
        started = time.monotonic()
        outcome, failure = "succeeded", None
        try:
            async with asyncio.timeout(self._settings.run_timeout_seconds):
                graph = (
                    build_venue_graph(scope)
                    if request.venue
                    else build_resource_graph(scope)
                    if request.resource
                    else build_budget_graph(scope)
                    if request.budget
                    else build_graph(scope)
                )
                await graph.ainvoke({}, config={"recursion_limit": self._settings.run_step_budget})
        except RunNotActive:
            outcome = "cancelled"
        except TimeoutError:
            failure = "The run exceeded its time limit."
        except GraphRecursionError:
            failure = "The run exceeded its step budget."
        except CallBudgetExceeded:
            failure = "The run used all of its model calls."
        except InvalidModelOutput:
            failure = "The model did not return valid output."
        except QuotaReached:
            failure = "AI quota reached, try later."
        except (BackendError, ModelNotConfigured, ProviderFailure) as error:
            failure = str(error)  # our own messages: no data in them
        except Exception as error:
            logger.exception("Run failed unexpectedly")  # the formatter logs the type only, never the message
            failure = f"The run failed unexpectedly ({type(error).__name__})."

        if failure:
            outcome = "failed"
            await self._report_failure(scope, failure)
        logger.info(
            "Run finished",
            extra={
                "event": "run_finished",
                "outcome": outcome,
                "step": scope.current_step,
                "duration_ms": round((time.monotonic() - started) * 1000),
                "llm_calls": budget.used,
                "input_tokens": budget.input_tokens,
                "output_tokens": budget.output_tokens,
                "latency_ms": budget.latency_ms,
            },
        )

    async def _report_failure(self, scope: RunScope, failure: str) -> None:
        try:
            await self._client.report_progress(
                scope.request.run_id,
                scope.request.dispatch_id,
                scope.request_id,
                step=scope.current_step,
                percent=scope.percent,
                state="Failed",
                error=failure,
                fail_run=True,
            )
        except (BackendError, RunNotActive):
            # The API fails silent runs itself after its own time limit.
            logger.warning("Could not report the failure", extra={"event": "report_failed"})
