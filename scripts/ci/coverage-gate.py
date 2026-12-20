#!/usr/bin/env python3
"""Fails when the merged Cobertura line coverage under a directory is below a floor.

    python scripts/ci/coverage-gate.py backend/TestResults --lines 90
Reads every coverage.cobertura.xml below the directory and uses the best (highest) line-rate per package, so unit and
integration runs may each report a package.
"""
import argparse
import glob
import sys
import xml.etree.ElementTree as ET

parser = argparse.ArgumentParser()
parser.add_argument("directory")
parser.add_argument("--lines", type=float, required=True, help="minimum line coverage, percent")
args = parser.parse_args()

files = glob.glob(f"{args.directory}/**/coverage.cobertura.xml", recursive=True)
if not files:
    sys.exit(f"no coverage.cobertura.xml under {args.directory}")
best: dict[str, float] = {}
for file in files:
    for package in ET.parse(file).getroot().iter("package"):
        best[package.get("name", "?")] = max(best.get(package.get("name", "?"), 0.0), float(package.get("line-rate", 0)) * 100)
failed = False
for name, rate in sorted(best.items()):
    ok = rate >= args.lines
    failed |= not ok
    print(f"{'ok  ' if ok else 'FAIL'} {name}: {rate:.1f} % lines (floor {args.lines:.0f})")
sys.exit(1 if failed else 0)
