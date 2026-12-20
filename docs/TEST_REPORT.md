# EventFlow AI — Test report (Phase 18)

All numbers are from runs on the Phase 18 branch on one Windows machine (Docker Desktop, a throwaway Postgres 17 container).
Nothing ran against Neon or Gemini.

## 1. Suites and counts (final build)

| Suite | Count | Notes |
|---|---|---|
| Backend unit | 466 passed | includes architecture, CSV, TimeWindow, state machine, money rounding |
| Backend integration (Testcontainers) | 2187 passed | includes the generated authorization matrix, IDOR, token attacks, input hardening, response contract, migrations |
| Web unit (Vitest) | 336 passed (38 files) | with v8 coverage |
| Web e2e on the mock API (Chromium) | 67 passed, 15 skipped | the 15 are the real-API specs, which need their own stack |
| Web cross-browser smoke | 21 passed (Chromium, Firefox, WebKit × public page + 6 roles) | `e2e/cross-browser-smoke.spec.ts` |
| Web e2e on the real API (CI-equivalent run) | all phases passed | 1 + 3 + 1 + 8 + 1 specs in three phases |
| AI service | 197 passed, 1 skipped (live Gemini), 1 deselected | coverage 97 % |
| Mobile | 54 passed, `flutter analyze` clean | includes 9 semantics tests and 2.0 text-scale layout tests in both themes |

## 2. Repetition and flake budget

| Check | Result |
|---|---|
| Backend integration suite, 5 runs in a row | 5 of 5 passed, 2184 tests each (190–237 s) |
| Real-API Playwright specs, 3 runs in a row (before the last logging/migration changes) | 3 of 3 passed (586, 582, 572 s) |
| Real-API specs on the final build | 1 of 1 passed (569 s) |
| Full `scripts/check.ps1` (backend, web, mobile, AI service), twice in a row | 2 of 2 passed (360 s, 356 s) |

No test needed a retry to pass in any of these runs. Flake sources found and fixed: the real-API loop hung on Windows
because `npx` re-quotes `--grep-invert "a|b"` (now the Playwright CLI is called through node); the stack `down` helper
died under `set -e` when a process had already exited; three organizer-page Vitest tests exceeded 5 s under coverage
instrumentation (global timeout is now 20 s). The first `check.ps1` run caught two un-formatted files (Prettier), now fixed.
The real-API stack serves a **prebuilt** `dist/` and derives its CSP from `VITE_API_BASE_URL`; a `dist/` built for another
API origin makes every browser login fail with "Unable to reach the EventFlow API" (CI builds with the right value).

A repetition count is evidence, not proof: 5 runs would reveal a test that fails more than about one run in two, not a
rare one-in-fifty flake.

## 3. Coverage and gates

| Area | Measured | Gate in CI |
|---|---|---|
| Backend lines (unit + integration, Cobertura) | 98.4 % overall; per package Api 96.7, Application 90.0, Domain 85.1, Infrastructure 98.7; branches 76.1 % | 80 % lines per package (`scripts/ci/coverage-gate.py`) |
| Web (Vitest v8) | statements 70.8, branches 60.7, functions 68.4, lines 71.3 | lines 70, statements 70, functions 65, branches 58 |
| AI service | 97 % | 90 % (`--cov-fail-under=90`) |

Weakest web files: admin pages, budget and resources tabs, movements dialog. They are exercised by Playwright on the mock API,
which the v8 report does not count. The web floors are set just under the measured values; they stop decline, they do not
prove the remaining 30 % is tested.

## 4. Mutation spot checks (manual, not a mutation-testing tool)

Each mutant was applied to the source, the matching tests were run, then the source was restored.

| Mutant | Result |
|---|---|
| `TimeWindow.Overlaps`: `<` to `<=` (touching windows overlap) | **survived**: no unit test existed (the real overlap rule is a database exclusion constraint). Added `TimeWindowTests` (9); the mutant now fails 2 |
| `MoneyMath.Round`: away-from-zero to banker's rounding | killed (7 failures) |
| `EventStateMachine.CanTransition` always true | killed (6 failures) |
| Ticket sale check `Sold < Capacity` to `<=` | killed (3 failures) |

Four mutants is a spot check, not a mutation score.

## 5. Property, boundary and contract tests added

- CSV formula neutralisation: 12 tests (leading `=+-@`, tab, CR, quotes, round trip).
- `TimeWindow` boundaries (back-to-back, containment, one-minute overlap, non-UTC, empty).
- Response contract: every parameterless GET for the six roles and the event-scoped GETs are validated against the committed
  OpenAPI schemas (types, required, enum names, undocumented properties). It found that Swashbuckle omits `nullable` on
  `$ref` properties (for example `JobHealth.lastOutcome`), so a non-required property may be null; that is the only rule loosened.
- AI proposal v1 is frozen: a committed JSON-schema snapshot plus a compatibility check (no property removed, retyped or
  newly required; `schemaVersion` stays `1.0`). Changing it needs `UPDATE_CONTRACT=1`.
- Dates: demo seed events are placed relative to the seeding day, so the seed no longer ages out (`DemoSeedDatesTests`).

## 6. Other verification

- **Axe** over every navigation entry of all six roles, signed in, on the mock API (`a11y-all-routes.spec.ts`): found a
  real critical violation (`aria-valid-attr-value`: the notification tabs' `aria-controls` pointed at nothing, on the attendee
  and organizer pages); fixed by making the list the tab panel. All six roles pass. Light theme only for the sweep; dark theme
  is covered on the organizer and portal pages by the existing specs, not on every route.
- **Log leak scan** of the final real-API run (API, AI service, web logs; 241,514 lines): no findings.
- **`docker compose up --build`**: both images built, both containers healthy, `/health/ready` 200 (README lists what it needs).
- **Mobile CI**: the latest `mobile` workflow runs on `main` (phase-15, 16, 17 merges) show success in `gh run list`; I did not
  read their logs. Mobile for this branch has not run in CI yet.
- **Performance**: see PERFORMANCE_REPORT.md. **Security**: see SECURITY_REVIEW.md.

## 7. Not done

- Dark-theme axe on every route; visual regression.
- Real devices, TalkBack, a live notification arriving on the phone, mobile startup and jank numbers (QA_MANUAL_CHECKLIST.md).
- Live Gemini behaviour (the user runs the opt-in test).
- A mutation-testing tool run over the code base.
- The CI workflows added in this phase (`security.yml`, `real-api.yml`, coverage steps, Firefox/WebKit install) have been
  run only as their scripts locally, not yet by GitHub Actions on this branch.
