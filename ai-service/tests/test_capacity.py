"""Capacity and shutdown: the concurrency cap, graceful close with runs in flight, and no growth across many runs."""

import asyncio
import gc
import time
import tracemalloc
from typing import Any

import httpx
import pytest

from app.graphs.runner import Busy
from app.llm import FakeModel
from app.main import create_app
from app.schemas.runs import RunRequest
from tests.conftest import FakeBackend, make_settings
from tests.test_venue_agent import venue_body


class SlowModel(FakeModel):
    async def generate(self, *args: Any, **kwargs: Any) -> Any:
        await asyncio.sleep(30)


def make_manager(model: FakeModel, **settings: Any) -> Any:
    backend = FakeBackend()
    app = create_app(make_settings(**settings), model=model, backend_transport=httpx.MockTransport(backend))
    manager = app.state.runs
    manager._client._retry_delays = (0.0, 0.0)
    return manager


async def test_runs_beyond_the_cap_are_refused_not_queued() -> None:
    manager = make_manager(SlowModel(), max_concurrent_runs=2)
    manager.submit(RunRequest.model_validate(venue_body("clear_winner")))
    manager.submit(RunRequest.model_validate(venue_body("clear_winner")))
    with pytest.raises(Busy):
        manager.submit(RunRequest.model_validate(venue_body("clear_winner")))
    await manager.close()


async def test_closing_with_runs_in_flight_cancels_them_promptly() -> None:
    manager = make_manager(SlowModel(), max_concurrent_runs=4)
    for _ in range(4):
        manager.submit(RunRequest.model_validate(venue_body("clear_winner")))
    await asyncio.sleep(0.2)
    started = time.monotonic()
    await manager.close()
    assert time.monotonic() - started < 2
    assert not manager._tasks


async def test_memory_does_not_grow_across_many_runs() -> None:
    backend = FakeBackend()
    app = create_app(
        make_settings(max_concurrent_runs=4), model=FakeModel(), backend_transport=httpx.MockTransport(backend)
    )
    manager = app.state.runs
    manager._client._retry_delays = (0.0, 0.0)

    async def wave(count: int) -> None:
        for _ in range(count):
            for _ in range(4):
                manager.submit(RunRequest.model_validate(venue_body("clear_winner")))
            await manager.wait_idle()
            backend.requests.clear()

    await wave(20)  # warm-up: imports, caches
    gc.collect()
    tracemalloc.start()
    before = tracemalloc.take_snapshot()
    await wave(100)  # 400 more runs
    gc.collect()
    after = tracemalloc.take_snapshot()
    tracemalloc.stop()
    grown = sum(stat.size_diff for stat in after.compare_to(before, "filename"))
    # Remembered dispatch ids are bounded (REMEMBERED_DISPATCHES); everything else must be released.
    assert grown < 3 * 1024 * 1024, f"{grown / 1024:.0f} KiB retained after 400 runs"
