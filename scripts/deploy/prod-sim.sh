#!/usr/bin/env bash
# Runs the PRODUCTION images locally the way the platform runs them, against a throwaway Postgres, to prove that they start, that the
# schema is not applied by the app, and that the gateway, health checks and smoke script work. Nothing here touches any real database:
# every secret is generated per run, kept in a temp folder, and never printed.
#
#   scripts/deploy/prod-sim.sh up      # builds the three images (cached), starts postgres, api, ai-service and the web gateway
#   scripts/deploy/prod-sim.sh smoke   # runs scripts/deploy/smoke.sh against it
#   scripts/deploy/prod-sim.sh down    # removes the containers, the network and the temp folder
#
# SIM_PG_PORT=55440 also publishes Postgres on 127.0.0.1 (for the QA user command; the superuser password is in $SIM_DIR/secrets).
# Web gateway: http://localhost:${SIM_WEB_PORT:-18080}; API direct: http://localhost:${SIM_API_PORT:-15000}.
# The API validates its configuration as Production, so it is given an https web origin (https://sim.example.test) that nothing serves.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
ROOT="$PWD"
SIM_DIR="${SIM_DIR:-${TMPDIR:-/tmp}/eventflow-prod-sim}"
NET=eventflow-sim; PG=eventflow-sim-pg; API=eventflow-sim-api; AI=eventflow-sim-ai; WEB=eventflow-sim-web
WEB_PORT="${SIM_WEB_PORT:-18080}"; API_PORT="${SIM_API_PORT:-15000}"
ORIGIN="https://sim.example.test"
rand() { python -c "import secrets;print(secrets.token_urlsafe($1))" 2>/dev/null || python3 -c "import secrets;print(secrets.token_urlsafe($1))"; }
export MSYS_NO_PATHCONV=1

down() {
  docker rm -f "$WEB" "$AI" "$API" "$PG" >/dev/null 2>&1 || true
  docker network rm "$NET" >/dev/null 2>&1 || true
  rm -rf "$SIM_DIR"
}

up() {
  down
  mkdir -p "$SIM_DIR"; chmod 700 "$SIM_DIR"
  local pgpw apppw jwt qr svc
  pgpw="$(rand 24)"; apppw="$(rand 24)"; jwt="$(rand 48)"; qr="$(rand 48)"; svc="$(rand 48)"
  printf 'pgpw=%s\napppw=%s\njwt=%s\nqr=%s\nsvc=%s\n' "$pgpw" "$apppw" "$jwt" "$qr" "$svc" > "$SIM_DIR/secrets"

  echo "==> images"
  docker build -q -t eventflow-p19-api backend >/dev/null
  docker build -q -t eventflow-p19-ai ai-service >/dev/null
  docker build -q --build-arg VITE_API_BASE_URL="$ORIGIN" -t eventflow-p19-web frontend >/dev/null

  echo "==> postgres (throwaway)"
  docker network create "$NET" >/dev/null
  docker run -d --name "$PG" --network "$NET" ${SIM_PG_PORT:+-p 127.0.0.1:$SIM_PG_PORT:5432} -e POSTGRES_PASSWORD="$pgpw" -e POSTGRES_DB=eventflow postgres:17 >/dev/null
  for _ in $(seq 1 60); do docker exec "$PG" pg_isready -U postgres -d eventflow >/dev/null 2>&1 && break; sleep 1; done
  sleep 2

  if [ "${SIM_SKIP_SCHEMA:-}" != 1 ]; then
    echo "==> schema (what neon-setup.ps1 does: migrations, runtime role, grants), then the reference seed"
    docker exec -i "$PG" psql -U postgres -d eventflow -X -q -v ON_ERROR_STOP=1 < docs/db/migrations.sql
    docker exec -i -e EVENTFLOW_APP_DB_PASSWORD="$apppw" "$PG" psql -U postgres -d eventflow -X -q -v ON_ERROR_STOP=1 < scripts/sql/create-app-role.sql
    docker exec -i "$PG" psql -U postgres -d eventflow -X -q -v ON_ERROR_STOP=1 < scripts/sql/grant-app-privileges.sql
    docker run --rm --network "$NET" -e "ConnectionStrings__MigrationsConnection=Host=$PG;Database=eventflow;Username=postgres;Password=$pgpw" \
      eventflow-p19-api seed 2>&1 | grep -E "finished|failed" || true
  fi

  echo "==> ai-service (private: no published port)"
  docker run -d --name "$AI" --network "$NET" -e PORT=10000 -e ENVIRONMENT=Production -e AI_PROVIDER=fake \
    -e BACKEND_BASE_URL="http://$API:10000" -e SERVICE_SHARED_SECRET="$svc" eventflow-p19-ai >/dev/null

  echo "==> api"
  docker run -d --name "$API" --network "$NET" -p "$API_PORT:10000" -e PORT=10000 \
    -e "ConnectionStrings__DefaultConnection=Host=$PG;Database=eventflow;Username=eventflow_app;Password=$apppw" \
    -e Jwt__Issuer=eventflow-sim -e Jwt__Audience=eventflow-sim-clients -e Jwt__SigningKey="$jwt" -e Qr__SigningKey="$qr" \
    -e Cors__AllowedOrigins="$ORIGIN" -e App__PublicWebUrl="$ORIGIN" \
    -e ForwardedHeaders__KnownNetworks="10.0.0.0/8,172.16.0.0/12,192.168.0.0/16" \
    -e AiService__BaseUrl="http://$AI:10000" -e AiService__SharedSecret="$svc" eventflow-p19-api >/dev/null

  echo "==> web gateway"
  docker run -d --name "$WEB" --network "$NET" -p "$WEB_PORT:8080" -e API_UPSTREAM="http://$API:10000" eventflow-p19-web >/dev/null

  for _ in $(seq 1 60); do curl -fsS -o /dev/null "http://localhost:$API_PORT/health/live" 2>/dev/null && break; sleep 1; done
  echo "up: web http://localhost:$WEB_PORT  api http://localhost:$API_PORT"
}

case "${1:-}" in
  up) up ;;
  smoke) unset MSYS_NO_PATHCONV; SMOKE_ALLOW_HTTP=1 scripts/deploy/smoke.sh "http://localhost:$WEB_PORT" ;;
  down) down ;;
  *) echo "usage: $0 up|smoke|down" >&2; exit 2 ;;
esac
