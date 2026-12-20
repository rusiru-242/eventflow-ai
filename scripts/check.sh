#!/usr/bin/env bash
# Run every build, lint and test in the monorepo. Exits non-zero on the first failure.
#   ./scripts/check.sh [backend|frontend|mobile|ai]...   (default: all)
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
targets=("$@")
if [[ ${#targets[@]} -eq 0 ]]; then targets=(backend frontend mobile ai); fi

step() { echo; echo "==> $*"; }

for t in "${targets[@]}"; do
  case "$t" in
    backend)
      step "backend: build + test"
      (cd "$ROOT/backend" && dotnet build -c Release && dotnet test -c Release --no-build)
      ;;
    frontend)
      step "frontend: install + lint + test + build"
      (cd "$ROOT/frontend" && npm ci && npm run lint && npm test && npm run build)
      ;;
    mobile)
      step "mobile: pub get + analyze + test"
      (cd "$ROOT/mobile" && flutter pub get && dart format --output=none --set-exit-if-changed lib test integration_test test_driver && flutter analyze && flutter test)
      ;;
    ai)
      step "ai-service: ruff + mypy + pytest"
      if [[ -d "$ROOT/ai-service/.venv/bin" ]]; then BIN="$ROOT/ai-service/.venv/bin"
      elif [[ -d "$ROOT/ai-service/.venv/Scripts" ]]; then BIN="$ROOT/ai-service/.venv/Scripts"
      else echo "ai-service/.venv not found - see ai-service/README.md" >&2; exit 1; fi
      (cd "$ROOT/ai-service" && "$BIN/ruff" check . && "$BIN/ruff" format --check . && "$BIN/mypy" app && "$BIN/pytest")
      ;;
    *)
      echo "Unknown target: $t" >&2
      exit 2
      ;;
  esac
done

echo
echo "All checks passed."
