"""The typed client for the EventFlow API: the only data source and the only place this service writes."""

import asyncio
import logging
from collections.abc import Sequence
from datetime import datetime
from typing import Any
from uuid import UUID

import httpx
from pydantic import TypeAdapter

from app.core.config import Settings
from app.core.security import create_service_token
from app.schemas.context import BudgetRule, Equipment, EventContext, Venue
from app.schemas.proposal import ProposalSubmission

logger = logging.getLogger(__name__)

RETRY_DELAYS: Sequence[float] = (0.5, 2.0, 5.0)


class BackendError(Exception):
    """The API could not be used. The message carries no body, URL or token."""


class RunNotActive(Exception):
    """The API cancelled or replaced the run: stop working on it."""


class BackendClient:
    def __init__(
        self, http: httpx.AsyncClient, settings: Settings, retry_delays: Sequence[float] = RETRY_DELAYS
    ) -> None:
        self._http = http
        self._settings = settings
        self._retry_delays = retry_delays

    async def event_context(self, event_id: UUID, request_id: str) -> EventContext:
        response = await self._send("GET", f"/api/v1/ai/context/events/{event_id}", request_id)
        return EventContext.model_validate(response.json())

    async def venues(self, start: datetime, end: datetime, min_capacity: int, request_id: str) -> list[Venue]:
        params = {"from": _utc(start), "to": _utc(end), "minCapacity": max(min_capacity, 1)}
        response = await self._send("GET", "/api/v1/ai/context/venues", request_id, params=params)
        return TypeAdapter(list[Venue]).validate_python(response.json())

    async def equipment(self, start: datetime, end: datetime, request_id: str) -> list[Equipment]:
        params = {"from": _utc(start), "to": _utc(end)}
        response = await self._send("GET", "/api/v1/ai/context/equipment", request_id, params=params)
        return TypeAdapter(list[Equipment]).validate_python(response.json())

    async def budget_rules(self, request_id: str) -> list[BudgetRule]:
        response = await self._send("GET", "/api/v1/ai/context/budget-rules", request_id)
        return TypeAdapter(list[BudgetRule]).validate_python(response.json())

    async def report_progress(
        self,
        run_id: UUID,
        dispatch_id: UUID,
        request_id: str,
        *,
        step: str,
        percent: int,
        state: str,
        model: str | None = None,
        tokens_used: int | None = None,
        error: str | None = None,
        fail_run: bool = False,
    ) -> None:
        body = {
            "dispatchId": str(dispatch_id),
            "step": step,
            "percent": percent,
            "state": state,
            "model": model,
            "tokensUsed": tokens_used,
            "error": error,
            "failRun": fail_run,
        }
        await self._send("POST", f"/api/v1/ai/runs/{run_id}/progress", request_id, json=body)

    async def submit_proposal(self, proposal: ProposalSubmission, request_id: str) -> None:
        body = proposal.model_dump(mode="json", by_alias=True)
        if body.get("venueShortlist") is None:
            body.pop("venueShortlist", None)  # a planning proposal keeps exactly its Phase 14 shape
        if body.get("resourceProposal") is None:
            body.pop("resourceProposal", None)
        if body.get("budgetAdvice") is None:
            body.pop("budgetAdvice", None)
        await self._send("POST", "/api/v1/ai/proposals", request_id, json=body)

    async def _send(self, method: str, path: str, request_id: str, **kwargs: Any) -> httpx.Response:
        """One call, retried on transport errors and 5xx (every call here is safe to repeat)."""
        for attempt in range(len(self._retry_delays) + 1):
            headers = {"Authorization": f"Bearer {create_service_token(self._settings)}", "X-Request-ID": request_id}
            try:
                response = await self._http.request(method, path, headers=headers, **kwargs)
            except httpx.TransportError:
                failure = "The EventFlow API could not be reached."
            else:
                if response.is_success:
                    return response
                if response.status_code == 409 and "run-not-active" in response.text:
                    raise RunNotActive
                failure = f"The EventFlow API refused a request (HTTP {response.status_code})."
                if response.status_code < 500:
                    raise BackendError(failure)
            if attempt < len(self._retry_delays):
                logger.warning("API call failed; retrying", extra={"event": "api_retry"})
                await asyncio.sleep(self._retry_delays[attempt])
        raise BackendError(failure)


def _utc(value: datetime) -> str:
    return value.strftime("%Y-%m-%dT%H:%M:%SZ")
