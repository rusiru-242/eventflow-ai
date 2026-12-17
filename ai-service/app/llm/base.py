"""The provider-agnostic interface. Output is always a validated Pydantic model."""

from abc import ABC, abstractmethod
from collections.abc import Callable

from pydantic import BaseModel


class ModelNotConfigured(Exception):
    """The selected provider cannot be used. The message names settings, never their values."""


class InvalidModelOutput(Exception):
    """The model kept answering with something that does not match the schema."""


class CallBudgetExceeded(Exception):
    """The run has used all the model calls it may make."""


class QuotaReached(Exception):
    """The provider's quota or this service's own daily cap is used up. Nothing is retried."""


class ProviderFailure(Exception):
    """The provider could not answer. The message is ours: it holds no response text and no key."""


class OutputRejected(Exception):
    """A semantic check failed. ``reasons`` go back to the model as data, so it can correct itself."""

    def __init__(self, reasons: list[str]) -> None:
        super().__init__("; ".join(reasons))
        self.reasons = reasons


class CallBudget:
    """The model calls one run may still make, and what they used."""

    def __init__(self, limit: int, agent: str = "planning") -> None:
        self.limit = limit
        # Whose daily budget the calls count against.
        self.agent = agent
        self.used = 0
        self.input_tokens = 0
        self.output_tokens = 0
        self.latency_ms = 0

    @property
    def remaining(self) -> int:
        return self.limit - self.used

    @property
    def tokens(self) -> int:
        return self.input_tokens + self.output_tokens


class LanguageModel(ABC):
    name: str

    @abstractmethod
    async def generate[T: BaseModel](
        self,
        instructions: str,
        data: str,
        output_type: type[T],
        budget: CallBudget,
        validator: Callable[[T], None] | None = None,
    ) -> T:
        """One structured answer. ``data`` is untrusted: it goes in the user message, never in the instructions.

        No tools are offered to the model, so nothing it reads can make it act. ``validator`` may raise
        ``OutputRejected``; the reasons are sent back and the model tries again, within the retry limit.
        """
