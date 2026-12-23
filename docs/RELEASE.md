# Releasing 1.0.0

Phase 20A prepares; Phase 20B (after the deploy) performs the steps below. Nothing here has been done yet: **no tag exists and version numbers are still 0.x.**

## Version numbers, one step
`python scripts/release/set-version.py --show` lists every place the version lives: `backend/Directory.Build.props` (reported by `/api/v1/ping`), `frontend/package.json` and its lock file, `mobile/pubspec.yaml` (`1.0.0+1`; raise the build number by hand for each store upload), `ai-service/pyproject.toml` and `ai-service/app/main.py`.

The final bump is **one commit**: `python scripts/release/set-version.py 1.0.0` (it re-checks itself and exits non-zero if any place disagrees), then `CHANGELOG.md`: rename "Unreleased - 1.0.0" to "1.0.0 - <date>" and add a fresh "Unreleased". Run the full test suites, push, open the PR.

## Order
1. Deploy to the host ([DEPLOYMENT.md](DEPLOYMENT.md)); run [QA_STAGING.md](QA_STAGING.md) read-only, then with writes; fix what it finds.
2. Manual checklist ([QA_MANUAL_CHECKLIST.md](QA_MANUAL_CHECKLIST.md)); send back [QA_REPORT_TEMPLATE.md](QA_REPORT_TEMPLATE.md).
3. Version bump commit (above), PR, CI green, merge with "Create a merge commit".
4. Tag `main`: `git tag phase-20b` and the release tag `v1.0.0` (the tag also triggers `deploy.yml`). The tag is created by the human.
5. Rotate every credential that was ever typed on a shared screen; confirm backups ([RUNBOOK.md](RUNBOOK.md)).
