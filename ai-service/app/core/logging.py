"""Structured JSON logs with the request and run ids. Tokens and keys are removed; prompts are never logged."""

import json
import logging
import re
import sys
from contextvars import ContextVar
from datetime import UTC, datetime

request_id_var: ContextVar[str | None] = ContextVar("request_id", default=None)
run_id_var: ContextVar[str | None] = ContextVar("run_id", default=None)

_SECRETS = re.compile(r"eyJ[\w-]+\.[\w-]+\.[\w-]+|AIza[\w-]{20,}|(?i:bearer)\s+\S+")
_REQUEST_ID = re.compile(r"^[A-Za-z0-9:_.-]{1,64}$")
_EXTRA = (
    "event",
    "outcome",
    "step",
    "duration_ms",
    "llm_calls",
    "status_code",
    "model",
    "input_tokens",
    "output_tokens",
    "latency_ms",
)
_known_secrets: set[str] = set()


def register_secret(value: str | None) -> None:
    """A configured secret (such as the provider key): it is removed from every log line, wherever it appears."""
    if value and len(value) >= 8:
        _known_secrets.add(value)


def safe_request_id(value: str | None) -> str | None:
    """A caller's request id, only if it is short and plain (it ends up in logs)."""
    return value if value and _REQUEST_ID.match(value) else None


def redact(text: str) -> str:
    for secret in _known_secrets:
        text = text.replace(secret, "[redacted]")
    return _SECRETS.sub("[redacted]", text)


class JsonFormatter(logging.Formatter):
    def format(self, record: logging.LogRecord) -> str:
        entry: dict[str, object] = {
            "time": datetime.fromtimestamp(record.created, UTC).isoformat(),
            "level": record.levelname,
            "logger": record.name,
            "message": redact(record.getMessage()),
        }
        if request_id := request_id_var.get():
            entry["request_id"] = request_id
        if run_id := run_id_var.get():
            entry["run_id"] = run_id
        entry.update({key: getattr(record, key) for key in _EXTRA if hasattr(record, key)})
        if record.exc_info and record.exc_info[0]:
            # The type only: exception messages can quote data.
            entry["exception"] = record.exc_info[0].__name__
        return json.dumps(entry, default=str)


def configure_logging(level: str) -> None:
    handler = logging.StreamHandler(sys.stdout)
    handler.setFormatter(JsonFormatter())
    root = logging.getLogger()
    root.handlers = [handler]
    root.setLevel(level.upper())
    # httpx logs full URLs at INFO; the API's query strings are not worth keeping.
    logging.getLogger("httpx").setLevel(logging.WARNING)
