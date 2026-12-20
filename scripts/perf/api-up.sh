#!/usr/bin/env bash
# Starts the API (Release build) against the throwaway perf database for load tests. Quiet logging so log I/O does not
# skew timings. Needs: PG_PASSWORD (throwaway Postgres), RUN_DIR with real-api.env (demo password) or DEMO_PASSWORD.
#   scripts/perf/api-up.sh            start (background, pid in $RUN_DIR/perf-api.pid)
#   scripts/perf/api-up.sh down       stop that process tree
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
RUN_DIR="${RUN_DIR:?RUN_DIR is required}"
API_DLL="${API_DLL:-$ROOT/backend/src/EventFlow.Api/bin/Release/net10.0/EventFlow.Api.dll}"
PORT="${PERF_API_PORT:-5091}"
if [ "${1:-}" = down ]; then
  pid="$(cat "$RUN_DIR/perf-api.pid" 2>/dev/null || true)"
  if [ -n "$pid" ]; then
    winpid="$(ps -p "$pid" 2>/dev/null | awk 'NR==2{print $4}' || true)"
    [ -n "$winpid" ] && taskkill //PID "$winpid" //T //F >/dev/null 2>&1 || true
    kill "$pid" 2>/dev/null || true
    rm -f "$RUN_DIR/perf-api.pid"
  fi
  exit 0
fi
: "${PG_PASSWORD:?}"
conn="Host=${PG_HOST:-127.0.0.1};Port=${PG_PORT:-5432};Database=${PG_DB:-eventflow_perf};Username=${PG_USER:-postgres};Password=$PG_PASSWORD;Maximum Pool Size=${POOL:-50}"
export HOME="$RUN_DIR/home" APPDATA="$RUN_DIR/home" ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS="http://localhost:$PORT"
mkdir -p "$HOME"
export ConnectionStrings__DefaultConnection="$conn" ConnectionStrings__MigrationsConnection="$conn"
export Jwt__Issuer=eventflow-perf Jwt__Audience=eventflow-perf-clients
export Jwt__SigningKey="$(python -c 'import secrets;print(secrets.token_urlsafe(48))')" Qr__SigningKey="$(python -c 'import secrets;print(secrets.token_urlsafe(48))')"
export Serilog__MinimumLevel__Default=Warning
export RateLimiting__PermitLimit=10000000 RateLimiting__Auth__LoginPerMinute=100000 RateLimiting__CheckInsPerMinute=10000000
export Cors__AllowedOrigins__0="http://localhost:5199" Jobs__OutboxDispatcher__Interval=00:00:02 RateLimiting__HubConnectionsPerMinute=100000
(cd "$(dirname "$API_DLL")" && exec env "Serilog__MinimumLevel__Override__Microsoft.AspNetCore=Warning" dotnet "$API_DLL" > "$RUN_DIR/perf-api.log" 2>&1) &
echo $! > "$RUN_DIR/perf-api.pid"
for _ in $(seq 1 60); do curl -fsS -o /dev/null "http://localhost:$PORT/health/ready" && { echo "API up on $PORT"; exit 0; }; sleep 1; done
echo "API did not become ready; tail of log:" >&2; tail -n 20 "$RUN_DIR/perf-api.log" >&2; exit 1
