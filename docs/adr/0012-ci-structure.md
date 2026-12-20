# ADR 0012: CI structure

Status: accepted (Phase 18)

## Context
CI began as one path-filtered workflow per app. Phase 18 added three jobs of a different kind: real-API browser specs, the
supply-chain checks, and coverage gates. This records how they fit. Which checks are *required* is a branch-protection setting the repository owner makes on GitHub; the table says what each is meant to gate.

## Decision
| Workflow | Triggers | Intended to block the merge | What it proves |
|---|---|---|---|
| `backend.yml` | backend paths | yes | build with warnings as errors, unit and integration tests (Testcontainers), OpenAPI and migration-script drift |
| `frontend.yml` | frontend paths | yes | lint, typecheck, vitest with coverage floors, production build, mock-API Playwright, generated-client drift |
| `mobile.yml` | mobile paths | yes | `flutter analyze`, tests including screen-reader semantics at text scale 1.0 and 2.0 |
| `ai-service.yml` | ai-service paths | yes | ruff, mypy, pytest with a 90 % coverage floor (offline: Fake model, fake backend) |
| `real-api.yml` | api, web, ai-service, scripts/ci | yes | the web app against the real API, a fresh Postgres, the AI service with the Fake model, in three phases (AI down / up / down) by `scripts/ci/real-api-run.sh`; screenshots are regenerated into `docs/screenshots` only when `REAL_API_SCREENSHOTS=1` |
| `security.yml` | every PR, weekly | yes for secrets, high/critical advisories, denied licences | gitleaks over the full history, npm / NuGet / pip advisories, licence allow-lists, SBOM artifacts (CycloneDX) |
| Dependabot | weekly | no (PRs) | npm, NuGet, pip, pub, GitHub Actions; majors of TypeScript, `Microsoft.*` and FluentAssertions are ignored on purpose (CLAUDE.md pins) |

Rules:
1. **No live Gemini call in CI.** The AI service runs with the Fake model; the free-tier guard refuses a real key outside
   Development.
2. **Throwaway infrastructure only.** Jobs create their own Postgres and never see a Neon string or a real key.
3. **A job that needs secrets does not run on fork PRs.** None needs one today.
4. **Flake policy.** A test that fails once in five consecutive CI-equivalent runs is a bug in the test or the code: it is
   fixed, not retried. The real-API Playwright config has no retries; the mock-API config allows one retry in CI
   (`retries: 1`), which can hide a flake, so a "flaky" line in its report is treated as a failure to investigate. The Phase 18 hunt found and fixed one real race
   (two concurrent budget-fix applications) and one fragile timeout (5 s unit-test default under coverage).
5. **The real-API suite is serial by design** (one worker, shared database, ordered phases). It takes ~10 minutes; it is
   path-filtered so it only runs when it can be affected.
