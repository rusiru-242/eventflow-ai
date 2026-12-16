"""Cost and quota controls shared by every provider: a daily request cap and backoff with jitter."""

import asyncio
import random
import re
from collections.abc import Awaitable, Callable
from datetime import UTC, datetime, timedelta, timezone
from zoneinfo import ZoneInfo, ZoneInfoNotFoundError

from pydantic_ai.exceptions import ModelAPIError, ModelHTTPError

from app.llm.base import ProviderFailure, QuotaReached

_RETRY_DELAY = re.compile(r"retryDelay\W+(\d+(?:\.\d+)?)s")


def _pacific_day(now: datetime) -> str:
    """The provider's quota day: it resets at midnight Pacific time (a fixed UTC-8 where the zone data is missing)."""
    try:
        zone: timezone | ZoneInfo = ZoneInfo("America/Los_Angeles")
    except ZoneInfoNotFoundError:
        zone = timezone(timedelta(hours=-8))
    return now.astimezone(zone).date().isoformat()


class DailyRequestCap:
    """A process-wide count of model requests per quota day. In memory: a restart starts the count again."""

    def __init__(self, cap: int, clock: Callable[[], datetime] = lambda: datetime.now(UTC)) -> None:
        self._cap = cap
        self._clock = clock
        self._day = ""
        self.used = 0

    def reserve(self, count: int = 1) -> None:
        today = _pacific_day(self._clock())
        if today != self._day:
            self._day, self.used = today, 0
        if self.used + count > self._cap:
            raise QuotaReached
        self.used += count


def retry_hint(error: ModelHTTPError) -> float | None:
    """The provider's own wait (``retryDelay`` in a 429 body), in seconds."""
    match = _RETRY_DELAY.search(str(error.body)) if error.body is not None else None
    return float(match.group(1)) if match else None


async def with_backoff[T](
    call: Callable[[], Awaitable[T]],
    *,
    retries: int,
    base: float,
    maximum: float,
    sleep: Callable[[float], Awaitable[None]] = asyncio.sleep,
    jitter: Callable[[], float] = random.random,
) -> T:
    """Retries 429 and 5xx with exponential backoff and jitter, at most ``retries`` times.

    A provider wait longer than ``maximum`` is not waited for: the quota is treated as used up (no retry storm).
    Nothing of the provider's response is kept: the messages raised here are our own.
    """
    attempt = 0
    while True:
        try:
            return await call()
        except ModelHTTPError as error:
            status = error.status_code
            if status in (401, 403):
                raise ProviderFailure("The AI provider refused the credentials. Check the key.") from None
            if status == 429:
                hint = retry_hint(error)
                if hint is not None and hint > maximum:
                    raise QuotaReached from None
                if attempt >= retries:
                    raise QuotaReached from None
                delay = hint if hint is not None else min(maximum, base * 2**attempt)
            elif status >= 500:
                if attempt >= retries:
                    raise ProviderFailure("The AI provider is not available. Try again later.") from None
                delay = min(maximum, base * 2**attempt)
            else:
                raise ProviderFailure(f"The AI provider rejected the request (HTTP {status}).") from None
        except ModelAPIError:
            if attempt >= retries:
                raise ProviderFailure("The AI provider could not be reached. Try again later.") from None
            delay = min(maximum, base * 2**attempt)
        attempt += 1
        await sleep(delay * (0.5 + jitter() / 2))
