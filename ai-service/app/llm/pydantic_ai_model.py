"""Common code for providers built on Pydantic AI: limits, retries with backoff, usage logging."""

import asyncio
import logging
import time
from collections.abc import Callable

from pydantic import BaseModel
from pydantic_ai import Agent, ModelRetry, PromptedOutput, UsageLimits
from pydantic_ai.exceptions import UnexpectedModelBehavior, UsageLimitExceeded
from pydantic_ai.models import Model
from pydantic_ai.settings import ModelSettings

from app.llm.base import CallBudget, CallBudgetExceeded, InvalidModelOutput, LanguageModel, OutputRejected
from app.llm.guards import DailyRequestCap, with_backoff

logger = logging.getLogger(__name__)


class PydanticAiModel(LanguageModel):
    def __init__(
        self,
        model: Model,
        name: str,
        output_retries: int,
        *,
        model_settings: ModelSettings | None = None,
        cap: DailyRequestCap | None = None,
        max_concurrent_calls: int = 4,
        retries: int = 0,
        backoff_base: float = 1.0,
        backoff_max: float = 30.0,
    ) -> None:
        self._model = model
        self.name = name
        self._output_retries = output_retries
        self._settings = model_settings
        self._cap = cap
        self._calls = asyncio.Semaphore(max_concurrent_calls)
        self._retries = retries
        self._backoff_base = backoff_base
        self._backoff_max = backoff_max

    async def generate[T: BaseModel](
        self,
        instructions: str,
        data: str,
        output_type: type[T],
        budget: CallBudget,
        validator: Callable[[T], None] | None = None,
    ) -> T:
        if budget.remaining < 1:
            raise CallBudgetExceeded
        agent: Agent[None, T] = Agent(
            self._model,
            output_type=PromptedOutput(output_type),
            instructions=instructions,
            retries=self._output_retries,
            model_settings=self._settings,
        )
        if validator is not None:

            @agent.output_validator
            def check(output: T) -> T:
                try:
                    validator(output)
                except OutputRejected as rejected:
                    # Our own wording, sent back as data so the model can correct itself.
                    raise ModelRetry("Fix these problems: " + "; ".join(rejected.reasons)) from None
                return output

        async def once() -> T:
            if budget.remaining < 1:
                raise CallBudgetExceeded
            if self._cap is not None:
                self._cap.reserve(1, budget.agent)
            budget.used += 1
            allowed = min(budget.remaining + 1, self._output_retries + 1)
            started = time.monotonic()
            try:
                async with self._calls:
                    result = await agent.run(data, usage_limits=UsageLimits(request_limit=allowed))
            except UsageLimitExceeded as error:
                if allowed <= self._output_retries:
                    raise CallBudgetExceeded from error
                raise InvalidModelOutput from error
            except UnexpectedModelBehavior as error:
                # The original message can quote the model's text: it stays out of logs and reports.
                raise InvalidModelOutput from error
            usage = result.usage
            extra_requests = max(0, usage.requests - 1)
            budget.used += extra_requests
            if self._cap is not None and extra_requests:
                self._cap.reserve(extra_requests, budget.agent)
            latency = round((time.monotonic() - started) * 1000)
            budget.input_tokens += usage.input_tokens
            budget.output_tokens += usage.output_tokens
            budget.latency_ms += latency
            logger.info(
                "Model call",
                extra={
                    "event": "model_call",
                    "model": self.name,
                    "input_tokens": usage.input_tokens,
                    "output_tokens": usage.output_tokens,
                    "latency_ms": latency,
                },
            )
            return result.output

        return await with_backoff(once, retries=self._retries, base=self._backoff_base, maximum=self._backoff_max)
