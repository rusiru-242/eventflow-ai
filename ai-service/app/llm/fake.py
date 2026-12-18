"""A deterministic stand-in for a language model, for tests and demos. It makes no network call."""

import json
from collections.abc import Sequence
from decimal import Decimal
from typing import Any

from pydantic_ai.messages import ModelMessage, ModelRequest, ModelResponse, RetryPromptPart, TextPart, UserPromptPart
from pydantic_ai.models.function import AgentInfo, FunctionModel

from app.core.prompt import unwrap_data
from app.llm.pydantic_ai_model import PydanticAiModel

FAKE_MODEL_NAME = "fake-demo-model"


class FakeModel(PydanticAiModel):
    """Answers from ``script`` (one entry per call) or, without one, with a fixed text built from the data."""

    def __init__(self, script: Sequence[str] | None = None, output_retries: int = 2) -> None:
        self._script = list(script) if script is not None else None
        self.calls = 0
        # What the model was sent, for tests: (instructions, user message) of every call.
        self.requests: list[tuple[str | None, str]] = []
        # What the model was told when it had to try again (validation problems, sent back as data).
        self.retries: list[str] = []
        super().__init__(FunctionModel(self._respond, model_name=FAKE_MODEL_NAME), FAKE_MODEL_NAME, output_retries)

    def _respond(self, messages: list[ModelMessage], info: AgentInfo) -> ModelResponse:
        self.calls += 1
        self.requests.append((_instructions(messages), _user_prompt(messages)))
        self.retries = [
            str(part.content) for message in messages for part in message.parts if isinstance(part, RetryPromptPart)
        ]
        if self._script is not None:
            text = self._script.pop(0) if self._script else "no more scripted answers"
        else:
            text = self._default(messages)
        return ModelResponse(parts=[TextPart(text)])

    @staticmethod
    def _default(messages: list[ModelMessage]) -> str:
        data = json.loads(unwrap_data(_user_prompt(messages)))
        if "fixes" in data and "rules" in data:
            return json.dumps(demo_budget_answer(data))
        if "needs" in data:
            return json.dumps(demo_resource_answer(data))
        return json.dumps(demo_venue_scores(data) if "candidates" in data else demo_plan(data))


def _user_prompt(messages: list[ModelMessage]) -> str:
    return next(
        (
            part.content
            for message in messages
            for part in message.parts
            if isinstance(part, UserPromptPart) and isinstance(part.content, str)
        ),
        "",
    )


def _instructions(messages: list[ModelMessage]) -> str | None:
    return next((m.instructions for m in messages if isinstance(m, ModelRequest) and m.instructions), None)


def _money(value: Decimal) -> str:
    return f"{value:.2f}"


def demo_plan(data: dict[str, Any]) -> dict[str, Any]:
    """A fixed, plausible plan built from the numbers in the data. It copies none of the event's text."""
    attendance = int(data.get("expectedAttendance") or 0)
    minutes = min(int(data.get("eventDurationMinutes") or 240), 600)
    if minutes < 30:
        agenda = [{"title": "Gathering", "startOffsetMinutes": 0, "durationMinutes": max(5, minutes)}]
    else:
        welcome, main, network = max(5, minutes // 10), minutes // 2, minutes // 5
        closing = max(5, minutes - welcome - main - network)
        agenda = [
            {"title": "Welcome and registration", "startOffsetMinutes": 0, "durationMinutes": welcome},
            {"title": "Main programme", "startOffsetMinutes": welcome, "durationMinutes": main},
            {"title": "Refreshments and networking", "startOffsetMinutes": welcome + main, "durationMinutes": network},
            {"title": "Closing", "startOffsetMinutes": welcome + main + network, "durationMinutes": closing},
        ]
    limit = data.get("budgetLimit")
    total = (Decimal(limit) * Decimal("0.6")).quantize(Decimal("0.01")) if limit else Decimal("150000.00")
    shares = [
        ("Venue", "Venue hire", Decimal("0.4")),
        ("Catering", "Refreshments", Decimal("0.3")),
        ("Equipment", "Equipment hire", Decimal("0.2")),
        ("Marketing", "Promotion", Decimal("0.1")),
    ]
    lines = [(category, text, (total * share).quantize(Decimal("0.01"))) for category, text, share in shares]
    lines[0] = (lines[0][0], lines[0][1], lines[0][2] + total - sum(amount for _, _, amount in lines))
    cap = max(100, attendance * 2)
    return {
        "summary": f"Demo plan from the Fake model for about {attendance} guests. No AI judgement was used.",
        "plan": {
            "agenda": agenda,
            "tasks": [
                {"title": "Confirm the venue", "dueDaysBeforeEvent": 45, "priority": "High"},
                {"title": "Book equipment", "dueDaysBeforeEvent": 30, "priority": "Medium"},
                {"title": "Open registration", "dueDaysBeforeEvent": 28, "priority": "Medium"},
                {"title": "Brief the team", "dueDaysBeforeEvent": 3, "priority": "Low"},
            ],
            "venueCriteria": {
                "minCapacity": attendance,
                "requiredFeatures": [str(f) for f in data.get("requiredVenueFeatures", [])][:20],
                "preferredFeatures": [],
                "notes": "Demo criteria.",
            },
            "equipmentNeeds": [
                {"category": str(w["categoryOrItem"])[:80] or "Equipment", "quantity": min(int(w["quantity"]), cap)}
                for w in data.get("equipmentWishes", [])
            ][:30],
            "budgetOutline": {
                "lines": [{"category": c, "description": t, "amount": _money(a)} for c, t, a in lines],
                "total": _money(total),
                "currency": data.get("currency") or "LKR",
            },
            "assumptions": ["The numbers are placeholders from the Fake model."],
        },
        "risks": [{"message": "This text is demo output from the Fake model.", "severity": "Info"}],
    }


def demo_venue_scores(data: dict[str, Any]) -> dict[str, Any]:
    """Scripted, deterministic soft fits: derived from the candidate's position and facts, never from its text."""
    candidates = data.get("candidates", [])
    scores = []
    for index, candidate in enumerate(candidates):
        missing = len(candidate.get("missingFeatures", []))
        soft = max(0.0, min(5.0, 4.5 - 0.5 * index - 0.5 * missing))
        scores.append(
            {
                "venueId": candidate["venueId"],
                "softFit": soft,
                "reason": "Demo score from the Fake model: no AI judgement was used.",
                "caveats": [f"Missing {missing} requested feature(s)."] if missing else [],
            }
        )
    return {"scores": scores, "note": "Demo scores from the Fake model."}


def demo_resource_answer(data: dict[str, Any]) -> dict[str, Any]:
    """Scripted, deterministic choices: the first candidate that is free (else the first), at the baseline quantity."""
    lines = []
    for need in data.get("needs", []):
        candidates = need.get("candidates", [])
        if not candidates:
            continue
        chosen = next((c for c in candidates if int(c.get("available", 0)) > 0), candidates[0])
        shortage = int(chosen.get("available", 0)) < int(need["baselineQuantity"])
        lines.append(
            {
                "needKey": need["needKey"],
                "choices": [
                    {
                        "equipmentId": chosen["equipmentId"],
                        "quantity": int(need["baselineQuantity"]),
                        "reason": "Demo choice from the Fake model: no AI judgement was used.",
                        "caveats": ["Not enough is free at the busiest moment."] if shortage else [],
                    }
                ],
            }
        )
    return {"lines": lines, "note": "Demo choices from the Fake model."}


def demo_budget_answer(data: dict[str, Any]) -> dict[str, Any]:
    """Scripted, deterministic advice: every failing rule explained, the first fixes in the order the API gave them."""
    failing = [r for r in data.get("rules", []) if not r.get("passed", True)]
    return {
        "explanations": [
            {
                "ruleCode": rule["code"],
                "text": "Demo explanation from the Fake model: the rule engine reports this rule as not met.",
            }
            for rule in failing
        ],
        "recommendations": [
            {
                "fixId": fix["id"],
                "reason": "Demo recommendation from the Fake model: no AI judgement was used.",
                "tradeOff": "Review what the organizer gives up before applying it.",
            }
            for fix in data.get("fixes", [])[:3]
        ],
        "risks": ["Demo risk note from the Fake model."] if failing else [],
        "note": "Demo advice from the Fake model.",
    }
