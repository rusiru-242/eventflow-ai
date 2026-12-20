"""Fails when an installed Python distribution declares a strong-copyleft or non-commercial licence.

Usage: python scripts/ci/python-license-check.py   (inside the environment to check)
Policy (docs/SECURITY_REVIEW.md): permissive licences and weak copyleft used as a library (LGPL, MPL) are allowed;
GPL, AGPL, SSPL, BUSL and "non-commercial" licences are not. A package that declares nothing is listed for a human to decide.
"""

from __future__ import annotations

import re
import sys
from importlib import metadata

DENY = re.compile(r"\b(AGPL|GPL|GNU General Public|SSPL|BUSL|Business Source|Non-?Commercial|Commons Clause)\b", re.I)
ALLOW_EXCEPTION = re.compile(r"\bLGPL|Lesser General Public\b", re.I)  # "GPL" inside "LGPL" is fine (library use)
OWN = {"eventflow-ai-service"}


def declared(dist: metadata.Distribution) -> list[str]:
    meta = dist.metadata
    values = [meta.get("License-Expression") or ""]
    values += [c for c in (meta.get_all("Classifier") or []) if c.startswith("License ::")]
    lic = meta.get("License") or ""
    if lic and len(lic) < 200:  # long values are full licence texts; the classifiers say the same thing
        values.append(lic)
    return [v for v in values if v]


def main() -> int:
    bad: list[str] = []
    unknown: list[str] = []
    for dist in sorted(metadata.distributions(), key=lambda d: (d.metadata["Name"] or "").lower()):
        name = dist.metadata["Name"] or "?"
        if name.lower() in OWN:
            continue
        values = declared(dist)
        if not values:
            unknown.append(name)
            continue
        text = " | ".join(values)
        if DENY.search(text) and not ALLOW_EXCEPTION.search(text):
            bad.append(f"{name}: {text}")
    for line in bad:
        print("DENIED", line)
    for name in unknown:
        print("UNDECLARED", name)
    print(f"{len(bad)} denied, {len(unknown)} undeclared")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
