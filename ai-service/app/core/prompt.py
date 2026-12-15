"""How untrusted data is handed to a model: one JSON document between fixed delimiters."""

DATA_OPEN = "<event_data>"
DATA_CLOSE = "</event_data>"


def wrap_data(document: str) -> str:
    return f"{DATA_OPEN}\n{document}\n{DATA_CLOSE}"


def unwrap_data(prompt: str) -> str:
    """The document inside the delimiters (used by the Fake model and by tests)."""
    start = prompt.index(DATA_OPEN) + len(DATA_OPEN)
    return prompt[start : prompt.rindex(DATA_CLOSE)].strip()
