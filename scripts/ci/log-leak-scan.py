"""Scans the logs of a real-stack run for things that must never be logged.

    python scripts/ci/log-leak-scan.py <log file or directory> [--password-file real-api.env]

Looks for: JWTs, Authorization/Bearer values, refresh-token-shaped strings, the demo password and any "password=" value,
Google API keys, prompt or raw-model-output markers, connection strings with a password, and e-mail addresses.
The Development e-mail sink logs account links on purpose (lines containing "(<Kind>) to <address>"): those lines are
reported separately and are not a finding, because production uses the real sender (docs/SECURITY_REVIEW.md, 7).
Exit code 1 when anything else is found.
"""

from __future__ import annotations

import re
import sys
from pathlib import Path

PATTERNS = {
    "jwt": re.compile(r"eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}"),
    "bearer": re.compile(r"Bearer\s+[A-Za-z0-9._~+/=-]{16,}", re.I),
    "authorization-header": re.compile(r"authorization\W{1,4}[A-Za-z0-9._~+/=-]{24,}", re.I),
    "refresh-token-shape": re.compile(r"\b[A-Za-z0-9_-]{43}\b"),
    "google-api-key": re.compile(r"AIza[0-9A-Za-z_-]{20,}"),
    "password-value": re.compile(r"(password|passwd|pwd)\"?\s*[:=]\s*\"?[^\s\",;]{4,}", re.I),
    "connection-string-password": re.compile(r"Password=[^;\s]+", re.I),
    "model-output-or-prompt": re.compile(r"(system prompt|raw model output|\"?instructions\"?\s*:\s*\"You are|<\|im_start\|>|BEGIN PROMPT)", re.I),
    "email-address": re.compile(r"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b"),
}
EMAIL_SINK = re.compile(r"\((ConfirmEmail|PasswordReset|\w+)\) to ", re.I)
SAFE_EMAIL = re.compile(r"@(eventflow\.test|example\.(com|test|org))$", re.I)
# Not secrets: ids, hashes, ETags and sha256 digests are 43 characters too.
LIKELY_ID = re.compile(r"^[0-9a-f-]{36}$", re.I)


def files(target: Path) -> list[Path]:
    return [target] if target.is_file() else sorted(p for p in target.rglob("*.log") if p.is_file())


def main(argv: list[str]) -> int:
    if not argv:
        print(__doc__)
        return 2
    target = Path(argv[0])
    secrets: list[str] = []
    if "--password-file" in argv:
        env = Path(argv[argv.index("--password-file") + 1]).read_text(encoding="utf-8")
        secrets = [m.group(1) for m in re.finditer(r"^REAL_API_PASSWORD=(.+)$", env, re.M)]
    findings: dict[str, list[str]] = {}
    sink_lines = 0
    total = 0
    for path in files(target):
        for number, line in enumerate(path.read_text(encoding="utf-8", errors="replace").splitlines(), 1):
            total += 1
            if EMAIL_SINK.search(line) and "@" in line:
                sink_lines += 1
                continue
            for secret in secrets:
                if secret and secret in line:
                    findings.setdefault("known-demo-password", []).append(f"{path.name}:{number}")
            for name, pattern in PATTERNS.items():
                for match in pattern.finditer(line):
                    text = match.group(0)
                    if name == "refresh-token-shape" and (
                        LIKELY_ID.match(text)
                        or "/" in line.split(text)[0][-2:]
                        or not (re.search(r"\d", text) and re.search(r"[a-z]", text) and re.search(r"[A-Z]", text))
                    ):  # a random 32-byte token has digits and both cases; type names and words do not
                        continue
                    if name == "email-address" and SAFE_EMAIL.search(text):
                        continue
                    if name == "password-value" and re.search(r"(password|passwd|pwd)\"?\s*[:=]\s*\"?(\*+|\[redacted\]|null|true|false|<[^>]*>)", text, re.I):
                        continue
                    findings.setdefault(name, []).append(f"{path.name}:{number}")
    print(f"scanned {total} log lines; e-mail sink lines (Development only, expected): {sink_lines}")
    for name, where in sorted(findings.items()):
        print(f"FINDING {name}: {len(where)} (first: {', '.join(where[:3])})")
    if not findings:
        print("no findings")
    return 1 if findings else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
