#!/usr/bin/env bash
# QA suite for a deployed (or locally simulated) EventFlow host. See docs/QA_STAGING.md.
#
#   scripts/qa/qa.sh users-create   # creates 7 QA accounts (random passwords -> owner-only file outside the repo; never printed)
#   scripts/qa/qa.sh run            # read-only checks; QA_ALLOW_WRITES=1 adds the mutating role flows
#   scripts/qa/qa.sh cleanup        # QA_ALLOW_WRITES=1: removes the QA data through the API, then disables the QA accounts
#   scripts/qa/qa.sh users-disable  # disables the QA accounts only
#
# Required environment:
#   QA_BASE_URL            the web origin to test (the nginx gateway), e.g. https://eventflow-web.onrender.com
#   QA_ALLOWED_HOSTS       comma list of host[:port] the suite may touch; anything else is refused
# users-create / users-disable / cleanup also need (in THIS shell only, never in a file):
#   ConnectionStrings__MigrationsConnection   the owner connection string of the target database
#   QA_DB_HOST             the database host name in that string (typed again on purpose: a guard against the wrong database)
# Optional: QA_ALLOW_WRITES=1, QA_CREDENTIALS_FILE, QA_REPORT_DIR, QA_API_DLL
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
ROOT="$PWD"
API_DLL="${QA_API_DLL:-$ROOT/backend/src/EventFlow.Api/bin/Release/net10.0/EventFlow.Api.dll}"
need() { [ -n "${!1:-}" ] || { echo "$1 is required (see docs/QA_STAGING.md)" >&2; exit 2; }; }
cli() {
  need ConnectionStrings__MigrationsConnection; need QA_DB_HOST
  [ -f "$API_DLL" ] || (cd backend && dotnet build src/EventFlow.Api -c Release >/dev/null)
  dotnet "$API_DLL" qa-users "$1" --confirm-host "$QA_DB_HOST" ${QA_CREDENTIALS_FILE:+--file "$QA_CREDENTIALS_FILE"}
}
suite() { (cd frontend && node node_modules/@playwright/test/cli.js test -c playwright.qa.config.ts "$@"); }
case "${1:-}" in
  users-create) cli create ;;
  users-disable) cli disable ;;
  run) need QA_BASE_URL; need QA_ALLOWED_HOSTS; shift; suite --project=qa-smoke --project=qa-flows "$@" ;;
  cleanup) need QA_BASE_URL; need QA_ALLOWED_HOSTS; need QA_ALLOW_WRITES; suite --project=qa-cleanup; cli disable ;;
  *) sed -n 2,17p "$0"; exit 2 ;;
esac
