#!/usr/bin/env bash
# Start the local EventFlow stack.
#   ./scripts/dev-up.sh            -> API + AI service in Docker (docker compose)
#   ./scripts/dev-up.sh --native   -> API (dotnet run) + AI service (uvicorn) + web (vite) without Docker
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

if [[ "${1:-}" != "--native" ]]; then
  docker compose up --build -d
  echo
  echo "API:        http://localhost:5000  (swagger: /swagger, health: /health)"
  echo "AI service: http://localhost:8000/health/ready"
  echo "Web:        cd frontend && npm run dev   -> http://localhost:5173"
  echo "Stop:       docker compose down"
  exit 0
fi

if [[ -x ai-service/.venv/bin/uvicorn ]]; then
  UVICORN="$ROOT/ai-service/.venv/bin/uvicorn"
elif [[ -x ai-service/.venv/Scripts/uvicorn.exe ]]; then
  UVICORN="$ROOT/ai-service/.venv/Scripts/uvicorn.exe"
else
  echo "ai-service/.venv not found - see ai-service/README.md" >&2
  exit 1
fi

pids=()
cleanup() {
  echo "Stopping..."
  for p in "${pids[@]}"; do kill "$p" 2>/dev/null || true; done
}
trap cleanup EXIT INT TERM

dotnet run --project backend/src/EventFlow.Api --launch-profile http &
pids+=($!)

(cd ai-service && "$UVICORN" app.main:app --port 8000 --reload) &
pids+=($!)

(cd frontend && VITE_API_BASE_URL="${VITE_API_BASE_URL:-http://localhost:5000}" npm run dev) &
pids+=($!)

echo "API http://localhost:5000 | AI http://localhost:8000 | Web http://localhost:5173 (Ctrl+C to stop)"
wait
