#!/usr/bin/env python3
"""Single place that knows where the product version lives.

  python scripts/release/set-version.py --show          # print every version (exit 0)
  python scripts/release/set-version.py --check 1.0.0   # exit 1 unless every place equals 1.0.0
  python scripts/release/set-version.py 1.0.0           # write 1.0.0 everywhere (the final bump; Phase 20B does it in ONE commit)

Places: backend/Directory.Build.props (<Version>, reported by /api/v1/ping), frontend/package.json and package-lock.json (root entries),
mobile/pubspec.yaml (name+build number: the build number is kept and must be raised by hand for each store upload),
ai-service/pyproject.toml and ai-service/app/main.py (FastAPI version). It never touches dependency versions.
"""
from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SEMVER = re.compile(r"^\d+\.\d+\.\d+$")

def read(p: str) -> str:
    return (ROOT / p).read_text(encoding="utf-8")

def write(p: str, text: str) -> None:
    # newline="" keeps the file's own line endings
    with open(ROOT / p, "w", encoding="utf-8", newline="") as f:
        f.write(text)

def found() -> dict[str, str]:
    out: dict[str, str] = {}
    out["backend/Directory.Build.props"] = re.search(r"<Version>([^<]+)</Version>", read("backend/Directory.Build.props")).group(1)  # type: ignore[union-attr]
    pkg = json.loads(read("frontend/package.json"))
    out["frontend/package.json"] = pkg["version"]
    lock = json.loads(read("frontend/package-lock.json"))
    out["frontend/package-lock.json"] = f'{lock["version"]} / {lock["packages"][""]["version"]}'
    out["mobile/pubspec.yaml"] = re.search(r"^version:\s*(\S+)", read("mobile/pubspec.yaml"), re.M).group(1)  # type: ignore[union-attr]
    out["ai-service/pyproject.toml"] = re.search(r'^version\s*=\s*"([^"]+)"', read("ai-service/pyproject.toml"), re.M).group(1)  # type: ignore[union-attr]
    out["ai-service/app/main.py"] = re.search(r'version="([^"]+)"', read("ai-service/app/main.py")).group(1)  # type: ignore[union-attr]
    return out

def normalized(v: str) -> str:
    return v.split("+")[0]

def check(version: str) -> int:
    bad = {k: v for k, v in found().items() if any(normalized(part.strip()) != version for part in v.split("/"))}
    for k, v in bad.items():
        print(f"MISMATCH {k}: {v} (want {version})")
    return 1 if bad else 0

def sub_once(p: str, pattern: str, repl: str, flags: int = 0) -> None:
    text, n = re.subn(pattern, repl, read(p), count=1, flags=flags)
    if n != 1:
        raise SystemExit(f"could not find the version in {p}")
    write(p, text)

def apply(version: str) -> None:
    sub_once("backend/Directory.Build.props", r"<Version>[^<]+</Version>", f"<Version>{version}</Version>")
    sub_once("frontend/package.json", r'("version":\s*")[^"]+(")', rf"\g<1>{version}\g<2>")
    # package-lock.json: the first two "version" keys (file and root package) only
    text = read("frontend/package-lock.json")
    text, n = re.subn(r'("version":\s*")[^"]+(")', rf"\g<1>{version}\g<2>", text, count=2)
    if n != 2:
        raise SystemExit("could not find the versions in frontend/package-lock.json")
    write("frontend/package-lock.json", text)
    current = re.search(r"^version:\s*[^+\s]+(\+\S+)?", read("mobile/pubspec.yaml"), re.M)
    build = current.group(1) if current and current.group(1) else "+1"
    sub_once("mobile/pubspec.yaml", r"^version:\s*\S+", f"version: {version}{build}", re.M)
    sub_once("ai-service/pyproject.toml", r'^(version\s*=\s*")[^"]+(")', rf"\g<1>{version}\g<2>", re.M)
    sub_once("ai-service/app/main.py", r'version="[^"]+"', f'version="{version}"')

def main(argv: list[str]) -> int:
    if len(argv) == 1 and argv[0] == "--show":
        for k, v in found().items():
            print(f"{k:34} {v}")
        return 0
    if len(argv) == 2 and argv[0] == "--check" and SEMVER.match(argv[1]):
        return check(argv[1])
    if len(argv) == 1 and SEMVER.match(argv[0]):
        apply(argv[0])
        return check(argv[0])
    print(__doc__)
    return 2

if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
