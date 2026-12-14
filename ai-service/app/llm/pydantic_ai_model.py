"""Common code for providers built on Pydantic AI."""

from pydantic import BaseModel
from pydantic_ai import Agent, PromptedOutput, UsageLimits
from pydantic_ai.exceptions import UnexpectedModelBehavior, UsageLimitExceeded
from pydantic_ai.models import Model

from app.llm.base import CallBudget, CallBudgetExceeded, InvalidModelOutput, LanguageModel


class PydanticAiModel(LanguageModel):
    def __init__(self, model: Model, name: str, output_retries: int) -> None:
        self._model = model
        self.name = name
        self._output_retries = output_retries

    async def generate[T: BaseModel](self, instructions: str, data: str, output_type: type[T], budget: CallBudget) -> T:
        if budget.remaining < 1:
            raise CallBudgetExceeded
        agent: Agent[None, T] = Agent(
            self._model,
            output_type=PromptedOutput(output_type),
            instructions=instructions,
            retries=self._output_retries,
        )
        allowed = min(budget.remaining, self._output_retries + 1)
        try:
            result = await agent.run(data, usage_limits=UsageLimits(request_limit=allowed))
        except UsageLimitExceeded as error:
            budget.used += allowed
            if allowed <= self._output_retries:
                raise CallBudgetExceeded from error
            raise InvalidModelOutput from error
        except UnexpectedModelBehavior as error:
            budget.used += allowed
            # The original message can quote the model's text: it stays out of logs and reports.
            raise InvalidModelOutput from error
        budget.used += sum(1 for message in result.all_messages() if message.kind == "response")
        return result.output
