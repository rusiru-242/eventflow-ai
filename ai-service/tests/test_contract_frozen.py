"""The proposal contract (schema_version 1.0, ADR 0004) is frozen.

The committed snapshot is the JSON schema the API's proposal intake was built against. Existing properties may not
be removed, renamed, retyped or become required; new optional properties are allowed (that is how phases 14-17 added
sections). A change to the schema must also update the snapshot on purpose:
UPDATE_CONTRACT=1 pytest tests/test_contract_frozen.py
"""

import json
import os
from pathlib import Path
from typing import Any

from app.schemas.proposal import ProposalSubmission

SNAPSHOT = Path(__file__).parent / "contracts" / "proposal_v1.schema.json"


def _current() -> dict[str, Any]:
    return ProposalSubmission.model_json_schema(by_alias=True)


def test_snapshot_matches_current_schema() -> None:
    current = _current()
    if os.environ.get("UPDATE_CONTRACT") == "1":
        SNAPSHOT.write_text(json.dumps(current, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    assert SNAPSHOT.exists(), "run with UPDATE_CONTRACT=1 to create the snapshot"
    frozen = json.loads(SNAPSHOT.read_text(encoding="utf-8"))
    assert current == frozen, (
        "the proposal contract changed: if intended, UPDATE_CONTRACT=1 pytest tests/test_contract_frozen.py"
    )


def _walk(
    frozen: Any, current: Any, defs_f: dict[str, Any], defs_c: dict[str, Any], at: str, problems: list[str]
) -> None:
    def deref(node: Any, defs: dict[str, Any]) -> Any:
        while isinstance(node, dict) and "$ref" in node:
            node = defs[node["$ref"].split("/")[-1]]
        return node

    f, c = deref(frozen, defs_f), deref(current, defs_c)
    if not isinstance(f, dict) or not isinstance(c, dict):
        return
    for name, sub in f.get("properties", {}).items():
        if name not in c.get("properties", {}):
            problems.append(f"{at}.{name} was removed")
            continue
        _walk(sub, c["properties"][name], defs_f, defs_c, f"{at}.{name}", problems)
    newly_required = set(c.get("required", [])) - set(f.get("required", []))
    if newly_required:
        problems.append(f"{at}: {sorted(newly_required)} became required")
    if "type" in f and "type" in c and f["type"] != c["type"]:
        problems.append(f"{at}: type {f['type']} -> {c['type']}")
    if "items" in f and "items" in c:
        _walk(f["items"], c["items"], defs_f, defs_c, f"{at}[]", problems)
    for branch in ("anyOf",):
        for fb, cb in zip(f.get(branch, []), c.get(branch, []), strict=False):
            _walk(fb, cb, defs_f, defs_c, at, problems)


def test_changes_since_the_frozen_snapshot_are_backward_compatible() -> None:
    """Independent of the equality check: even a regenerated snapshot must not break what a v1 producer sends."""
    frozen = json.loads(SNAPSHOT.read_text(encoding="utf-8"))
    current = _current()
    problems: list[str] = []
    _walk(frozen, current, frozen.get("$defs", {}), current.get("$defs", {}), "$", problems)
    assert problems == []


def test_schema_version_is_still_1_0() -> None:
    version = _current()["properties"]["schemaVersion"]
    assert version.get("const", version.get("default")) == "1.0"
