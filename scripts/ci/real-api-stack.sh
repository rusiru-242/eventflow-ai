#!/usr/bin/env bash
# Starts (up) or stops (down) the throwaway real-API stack the real-api-*.spec.ts Playwright specs run against:
# a FRESH database (migrations.sql + demo seed), the API (Fake AI provider), the AI service (Fake model) and the built web
# app. Used by .github/workflows/real-api.yml and, unchanged, on a developer machine.
#
#   PG_PASSWORD=... scripts/ci/real-api-stack.sh up      # then: source "$RUN_DIR/real-api.env"; run Playwright
#   scripts/ci/real-api-stack.sh ai-stop | ai-start       # the AI service alone (specs that need it down)
#   scripts/ci/real-api-stack.sh down                     # stops only the processes this script started
#
# Needs a Postgres 17 you may wipe. It only ever connects to PG_HOST (default 127.0.0.1) - never point it at Neon or any
# shared database: "up" DROPS and recreates the database PG_DB. No real secret is read or written: every key below is
# random per run and lives only in $RUN_DIR.
#
# Environment: PG_HOST PG_PORT PG_USER PG_PASSWORD(required) PG_DB PSQL_DOCKER (container to `docker exec psql` in when
# psql is not installed) API_DLL WEB_DIST AI_DIR AI_PYTHON RUN_DIR REAL_API_PORT REAL_AI_PORT REAL_WEB_PORT
#        RATE_LIMIT_LOGIN_PER_MINUTE (default 1000: the limit itself is covered by integration tests)
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
RUN_DIR="${RUN_DIR:-${RUNNER_TEMP:-${TMPDIR:-/tmp}}/eventflow-real-api}"
PG_HOST="${PG_HOST:-127.0.0.1}"; PG_PORT="${PG_PORT:-5432}"; PG_USER="${PG_USER:-postgres}"; PG_DB="${PG_DB:-eventflow}"
API_PORT="${REAL_API_PORT:-5090}"; AI_PORT="${REAL_AI_PORT:-8010}"; WEB_PORT="${REAL_WEB_PORT:-4175}"
API_DLL="${API_DLL:-$ROOT/backend/src/EventFlow.Api/bin/Release/net10.0/EventFlow.Api.dll}"
WEB_DIST="${WEB_DIST:-$ROOT/frontend/dist}"
AI_DIR="${AI_DIR:-$ROOT/ai-service}"
mkdir -p "$RUN_DIR"
PIDS="$RUN_DIR/pids"

random() { python -c "import secrets,sys;print(secrets.token_urlsafe(int(sys.argv[1])))" "$1"; }

psql_run() {
  if command -v psql >/dev/null 2>&1 && [ -z "${PSQL_DOCKER:-}" ]; then
    PGPASSWORD="$PG_PASSWORD" psql -h "$PG_HOST" -p "$PG_PORT" -U "$PG_USER" -v ON_ERROR_STOP=1 -q "$@"
  else
    docker exec -i "${PSQL_DOCKER:?psql is not installed: set PSQL_DOCKER to the throwaway container name}" psql -U "$PG_USER" -v ON_ERROR_STOP=1 -q "$@"
  fi
}

wait_http() { # url name seconds
  for _ in $(seq 1 "$3"); do
    if curl -fsS -o /dev/null "$1"; then return 0; fi
    sleep 1
  done
  echo "$2 did not become healthy at $1 within $3 s" >&2
  for f in api ai web; do [ -f "$RUN_DIR/$f.log" ] && { echo "--- $f.log (tail)"; tail -n 25 "$RUN_DIR/$f.log"; }; done >&2
  return 1
}

down() {
  if [ -f "$PIDS" ]; then
    while read -r pid; do
      [ -n "$pid" ] || continue
      if command -v taskkill >/dev/null 2>&1; then # Git Bash on Windows: kill the whole process tree (npx, cmd, node)
        winpid="$(ps -p "$pid" 2>/dev/null | awk 'NR==2{print $4}' || true)"
        [ -n "$winpid" ] && taskkill //PID "$winpid" //T //F >/dev/null 2>&1 || true
      fi
      kill "$pid" 2>/dev/null || true
    done < "$PIDS"
    rm -f "$PIDS"
  fi
}

port_in_use() { curl -s -o /dev/null --max-time 2 "$1"; }

# The AI service on its own: the specs that check "AI service down" stop and start it between phases.
ai_start() {
  local py="${AI_PYTHON:-python}"
  (cd "$AI_DIR" && SERVICE_SHARED_SECRET="$(cat "$RUN_DIR/ai.secret")" BACKEND_BASE_URL="http://localhost:$API_PORT" AI_PROVIDER=fake \
     exec "$py" -m uvicorn app.main:app --host 127.0.0.1 --port "$AI_PORT" >> "$RUN_DIR/ai.log" 2>&1) &
  echo $! > "$RUN_DIR/ai.pid"
  echo $! >> "$PIDS"
  wait_http "http://127.0.0.1:$AI_PORT/health/ready" "AI service" 60
}

ai_stop() {
  [ -f "$RUN_DIR/ai.pid" ] || return 0
  local pid; pid="$(cat "$RUN_DIR/ai.pid")"
  if command -v taskkill >/dev/null 2>&1; then
    local winpid; winpid="$(ps -p "$pid" 2>/dev/null | awk 'NR==2{print $4}' || true)"
    [ -n "$winpid" ] && taskkill //PID "$winpid" //T //F >/dev/null 2>&1 || true
  fi
  kill "$pid" 2>/dev/null || true
  rm -f "$RUN_DIR/ai.pid"
  for _ in $(seq 1 20); do curl -s -o /dev/null --max-time 1 "http://127.0.0.1:$AI_PORT/health/live" || return 0; sleep 0.5; done
  echo "AI service is still answering after ai-stop" >&2; return 1
}

up() {
  : "${PG_PASSWORD:?PG_PASSWORD is required (the throwaway Postgres password)}"
  down
  : > "$PIDS"
  local pw jwt qr ai demo conn
  jwt="$(random 48)"; qr="$(random 48)"; ai="$(random 32)"; demo="Aa1-$(random 12)"
  conn="Host=$PG_HOST;Port=$PG_PORT;Database=$PG_DB;Username=$PG_USER;Password=$PG_PASSWORD"

  for u in "http://localhost:$API_PORT/health/live" "http://127.0.0.1:$AI_PORT/health/live" "http://localhost:$WEB_PORT/"; do
    if port_in_use "$u"; then echo "$u already answers: another process owns that port. Stop it (or set REAL_*_PORT) and retry." >&2; exit 1; fi
  done

  echo "==> fresh database $PG_DB on $PG_HOST:$PG_PORT"
  psql_run -d postgres -c "DROP DATABASE IF EXISTS \"$PG_DB\" WITH (FORCE)" -c "CREATE DATABASE \"$PG_DB\""
  psql_run -d "$PG_DB" < "$ROOT/docs/db/migrations.sql"

  # A dummy HOME/APPDATA keeps the API from reading any user-secrets of the machine it runs on.
  export HOME="$RUN_DIR/home" APPDATA="$RUN_DIR/home" ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS="http://localhost:$API_PORT"
  mkdir -p "$HOME"
  export ConnectionStrings__DefaultConnection="$conn" ConnectionStrings__MigrationsConnection="$conn"
  export Jwt__Issuer=eventflow-realapi Jwt__Audience=eventflow-realapi-clients Jwt__SigningKey="$jwt" Qr__SigningKey="$qr"
  export Seed__DemoUserPassword="$demo"
  export Cors__AllowedOrigins__0="http://localhost:$WEB_PORT" Cors__AllowedOrigins__1="http://127.0.0.1:$WEB_PORT"
  export App__PublicWebUrl="http://localhost:$WEB_PORT"
  export AiService__BaseUrl="http://127.0.0.1:$AI_PORT" AiService__SharedSecret="$ai"
  export AiService__RetryBaseDelay=00:00:05 AiService__CircuitBreakDuration=00:00:10
  export Jobs__AiRunDispatcher__Interval=00:00:05 Jobs__OutboxDispatcher__Interval=00:00:05
  export RateLimiting__Auth__LoginPerMinute="${RATE_LIMIT_LOGIN_PER_MINUTE:-1000}"

  echo "==> demo seed"
  (cd "$(dirname "$API_DLL")" && dotnet "$API_DLL" seed --demo > "$RUN_DIR/seed.log" 2>&1) || { tail -n 20 "$RUN_DIR/seed.log" >&2; exit 1; }

  echo "==> API"
  (cd "$(dirname "$API_DLL")" && exec dotnet "$API_DLL" > "$RUN_DIR/api.log" 2>&1) &
  echo $! >> "$PIDS"

  umask 077
  echo "$ai" > "$RUN_DIR/ai.secret"
  echo "==> AI service (Fake model)"
  ai_start

  echo "==> web (production build, preview server)"
  # The preview server derives its CSP connect-src from VITE_API_BASE_URL (the dist must have been built with the same value).
  (cd "$ROOT/frontend" && VITE_API_BASE_URL="http://localhost:$API_PORT" exec npx vite preview --outDir "$WEB_DIST" --host localhost --port "$WEB_PORT" --strictPort > "$RUN_DIR/web.log" 2>&1) &
  echo $! >> "$PIDS"

  wait_http "http://localhost:$API_PORT/health/ready" "API" 90
  wait_http "http://localhost:$WEB_PORT/" "web" 30

  umask 077
  { echo "REAL_API_PASSWORD=$demo"; echo "REAL_API_URL=http://localhost:$API_PORT"; echo "REAL_WEB_URL=http://localhost:$WEB_PORT"; } > "$RUN_DIR/real-api.env"
  echo "==> stack is up; environment for the specs: $RUN_DIR/real-api.env (logs: $RUN_DIR/*.log)"
}

case "${1:-}" in
  up) up ;;
  down) down ;;
  ai-start) ai_start ;;
  ai-stop) ai_stop ;;
  *) echo "usage: $0 up|down|ai-start|ai-stop" >&2; exit 2 ;;
esac
