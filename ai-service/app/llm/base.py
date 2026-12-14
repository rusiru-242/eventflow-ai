"""The provider-agnostic interface. Output is always a validated Pydantic model."""

from abc import ABC, abstractmethod

from pydantic import BaseModel


class ModelNotConfigured(Exception):
    """The selected provider cannot be used. The message names settings, never their values."""


class InvalidModelOutput(Exception):
    """The model kept answering with something that does not match the schema."""


class CallBudgetExceeded(Exception):
    """The run has used all the model calls it may make."""


class CallBudget:
    """The model calls one run may still make."""

    def __init__(self, limit: int) -> None:
        self.limit = limit
        self.used = 0

    @property
    def remaining(self) -> int:
        return self.limit - self.used


class LanguageModel(ABC):
    name: str

    @abstractmethod
    async def generate[T: BaseModel](self, instructions: str, data: str, output_type: type[T], budget: CallBudget) -> T:
        """One structured answer. ``data`` is untrusted: it goes in the user message, never in the instructions.

        No tools are offered to the model, so nothing it reads can make it act.
        """
