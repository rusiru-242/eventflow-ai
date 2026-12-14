"""A deterministic stand-in for a language model, for tests and demos. It makes no network call."""

import json
from collections.abc import Sequence

from pydantic_ai.messages import ModelMessage, ModelResponse, TextPart, UserPromptPart
from pydantic_ai.models.function import AgentInfo, FunctionModel

from app.llm.pydantic_ai_model import PydanticAiModel

FAKE_MODEL_NAME = "fake-demo-model"


class FakeModel(PydanticAiModel):
    """Answers from ``script`` (one entry per call) or, without one, with a fixed text built from the data."""

    def __init__(self, script: Sequence[str] | None = None, output_retries: int = 2) -> None:
        self._script = list(script) if script is not None else None
        self.calls = 0
        super().__init__(FunctionModel(self._respond, model_name=FAKE_MODEL_NAME), FAKE_MODEL_NAME, output_retries)

    def _respond(self, messages: list[ModelMessage], info: AgentInfo) -> ModelResponse:
        self.calls += 1
        if self._script is not None:
            text = self._script.pop(0) if self._script else "no more scripted answers"
        else:
            text = self._default(messages)
        return ModelResponse(parts=[TextPart(text)])

    @staticmethod
    def _default(messages: list[ModelMessage]) -> str:
        prompt = next(
            (
                part.content
                for message in messages
                for part in message.parts
                if isinstance(part, UserPromptPart) and isinstance(part.content, str)
            ),
            "{}",
        )
        attendance = json.loads(prompt).get("requirements", {}).get("expectedAttendance", 0)
        return json.dumps(
            {
                "summary": f"Demo plan from the Fake model for about {attendance} guests. No AI judgement was used.",
                "risks": ["This text is demo output from the Fake model."],
            }
        )
