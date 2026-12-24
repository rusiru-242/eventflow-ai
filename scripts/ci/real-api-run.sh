#!/usr/bin/env bash
# Runs every real-api-*.spec.ts in the three phases the specs were written for (the AI service must be stopped for some,
# running for others), on the stack from real-api-stack.sh (which must be up). Exit code: the first failing phase.
#
#   1. AI service stopped   ai spec "service is down"; the fallback parts of the venue, equipment and budget specs
#   2. AI service running   ai spec "retry"; everything else (main parts), the API log checked by the staff spec
#   3. AI service stopped   ai spec "cancel"
#
# REAL_API_SCREENSHOTS=1 also runs the opt-in screenshot specs (they rewrite docs/screenshots: leave it off on a work tree).
set -uo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
RUN_DIR="${RUN_DIR:-${RUNNER_TEMP:-${TMPDIR:-/tmp}}/eventflow-real-api}"
STACK="$ROOT/scripts/ci/real-api-stack.sh"
set -a; . "$RUN_DIR/real-api.env"; set +a
export REAL_AI_STAMP="${REAL_AI_STAMP:-$(date +%s)}" REAL_API_LOG="$RUN_DIR/api.log"
[ "${REAL_API_SCREENSHOTS:-}" = 1 ] && export SCREENSHOTS=1
cd "$ROOT/frontend"
# Not npx: on Windows its cmd shim re-quotes the "|" and spaces of --grep-invert and hangs.
# Every call writes to its own test-results/pN and playwright-report/pN, so the CI artifact keeps the failing phase's evidence.
runs=0
pw() { runs=$((runs + 1)); REAL_API_OUT="p$runs" node node_modules/@playwright/test/cli.js test -c playwright.real-api.config.ts "$@"; }
status=0
phase() { echo; echo "=== phase $1 ==="; }

phase "1 (AI service stopped)"
"$STACK" ai-stop || exit 1
pw e2e/real-api-ai.spec.ts -g "service is down" || status=1
REAL_VENUE_PART=fallback REAL_RESOURCE_PART=fallback REAL_BUDGET_PART=fallback \
  pw e2e/real-api-venue.spec.ts e2e/real-api-resource.spec.ts e2e/real-api-budget.spec.ts || status=1

phase "2 (AI service running)"
"$STACK" ai-start || exit 1
pw e2e/real-api-ai.spec.ts -g "retry" || status=1
# The three specs above run their main part; the AI spec skips itself without REAL_AI_STAMP.
# The screenshot specs reuse the data the behaviour specs leave behind (the finished "Staff flow" event, the "Real flow"
# events); alphabetically they would run first, so they are held back and run last. They skip themselves unless REAL_API_SCREENSHOTS=1.
REAL_AI_STAMP= pw --grep-invert "a run fails with a reason|retry finishes the run|a queued run can be cancelled|organizer portal screenshots|staff screens|approval center on a phone|(light|dark) (desktop|mobile)$" || status=1
pw e2e/real-api-screenshots.spec.ts e2e/real-api-staff-screenshots.spec.ts e2e/real-api-design-screenshots.spec.ts || status=1

phase "3 (AI service stopped)"
"$STACK" ai-stop || exit 1
pw e2e/real-api-ai.spec.ts -g "cancel" || status=1
"$STACK" ai-start || true
exit $status
