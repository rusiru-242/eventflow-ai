#!/usr/bin/env bash
# Post-deploy smoke check: read-only requests against a deployed (or local) EventFlow. Usable from the deploy workflow and by hand.
#
#   scripts/deploy/smoke.sh https://app.example.org                    # web app + API through the gateway (same origin)
#   scripts/deploy/smoke.sh https://app.example.org https://api.example.org   # web and API on different origins
#
# Optional sign-in check (a real account; the password is read from the SMOKE_PASSWORD variable or asked for, never printed or put in an argument):
#   SMOKE_EMAIL=you@example.org scripts/deploy/smoke.sh https://app.example.org
#
# Environment: SMOKE_TIMEOUT (seconds per request, default 20; a cold free-tier instance can need 60), SMOKE_WAIT (seconds to keep
# retrying the first request while the service wakes up, default 0), SMOKE_ALLOW_HTTP=1 (for a local http target: skips the HTTPS/HSTS checks).
# Exit code 0 only when every check passed.
set -uo pipefail

WEB="${1:-}"
API="${2:-$WEB}"
[ -n "$WEB" ] || { echo "usage: $0 <web-url> [api-url]" >&2; exit 2; }
WEB="${WEB%/}"; API="${API%/}"
TIMEOUT="${SMOKE_TIMEOUT:-20}"
WAIT="${SMOKE_WAIT:-0}"
failures=0
pass() { printf '  ok   %s\n' "$1"; }
fail() { printf '  FAIL %s\n' "$1"; failures=$((failures + 1)); }

# fetch URL [extra curl args...] -> sets STATUS, HEADERS, BODY (headers lower-cased)
fetch() {
  local url="$1"; shift
  local out; out="$(mktemp)"; local hdr; hdr="$(mktemp)"
  STATUS="$(curl -sS -m "$TIMEOUT" -o "$out" -D "$hdr" -w '%{http_code}' "$@" "$url" 2>/dev/null || true)"
  HEADERS="$(tr -d '\r' < "$hdr" | tr 'A-Z' 'a-z')"; BODY="$(cat "$out")"
  rm -f "$out" "$hdr"
}
has_header() { printf '%s\n' "$HEADERS" | grep -q "^$1:"; }

echo "Smoke check: web=$WEB api=$API"

# 0. wake-up: a sleeping free-tier instance answers the first request slowly (or with 502/503 from the edge).
if [ "$WAIT" -gt 0 ]; then
  end=$(( $(date +%s) + WAIT ))
  while [ "$(date +%s)" -lt "$end" ]; do
    fetch "$API/health/live"; [ "$STATUS" = 200 ] && break; sleep 5
  done
fi

echo "API health"
fetch "$API/health/live";  [ "$STATUS" = 200 ] && pass "GET /health/live 200" || fail "GET /health/live -> $STATUS"
fetch "$API/health/ready"; [ "$STATUS" = 200 ] && pass "GET /health/ready 200 (database reachable)" || fail "GET /health/ready -> $STATUS"
fetch "$API/api/v1/ping";  { [ "$STATUS" = 200 ] && printf '%s' "$BODY" | grep -q '"status"'; } && pass "GET /api/v1/ping" || fail "GET /api/v1/ping -> $STATUS"

echo "API read-only calls"
fetch "$API/api/v1/events/public?pageSize=1"
if [ "$STATUS" = 200 ] && printf '%s' "$BODY" | grep -q '"items"'; then pass "GET /api/v1/events/public returns a page"; else fail "GET /api/v1/events/public -> $STATUS"; fi
fetch "$API/api/v1/me"; [ "$STATUS" = 401 ] && pass "GET /api/v1/me without a token -> 401" || fail "GET /api/v1/me without a token -> $STATUS (expected 401)"
fetch "$API/api/v1/admin/system-health"; [ "$STATUS" = 401 ] && pass "admin endpoint without a token -> 401" || fail "admin endpoint without a token -> $STATUS (expected 401)"
fetch "$API/swagger/v1/swagger.json"; { [ "$STATUS" = 404 ] || [ "$STATUS" = 401 ]; } && pass "Swagger is not exposed ($STATUS)" || fail "Swagger answered $STATUS (expected 404 or 401)"

echo "No demo accounts"
fetch "$API/api/v1/auth/login" -X POST -H 'Content-Type: application/json' -d '{"email":"admin@eventflow.test","password":"not-the-password-0"}'
[ "$STATUS" = 401 ] || [ "$STATUS" = 429 ] && pass "demo admin cannot sign in ($STATUS)" || fail "login for the demo admin -> $STATUS (expected 401)"

echo "API security headers"
fetch "$API/health/live"
for h in x-content-type-options x-frame-options referrer-policy permissions-policy content-security-policy; do
  has_header "$h" && pass "$h present" || fail "$h missing"
done
printf "%s\n" "$HEADERS" | grep -Eq "^server:.*[0-9]" && fail "Server header reveals a version" || pass "no server version disclosed"
if [ "${SMOKE_ALLOW_HTTP:-}" != 1 ]; then
  case "$API" in https://*) has_header strict-transport-security && pass "HSTS on the API" || fail "HSTS missing on the API";; *) fail "API URL is not https";; esac
fi

echo "Web app"
fetch "$WEB/"
if [ "$STATUS" = 200 ] && printf '%s' "$BODY" | grep -qi '<div id="root"'; then pass "GET / serves the app"; else fail "GET / -> $STATUS"; fi
for h in content-security-policy x-content-type-options x-frame-options referrer-policy permissions-policy; do
  has_header "$h" && pass "web $h present" || fail "web $h missing"
done
has_header content-security-policy && printf '%s\n' "$HEADERS" | grep "^content-security-policy:" | grep -q "frame-ancestors 'none'" && pass "CSP has frame-ancestors 'none'" || fail "CSP lacks frame-ancestors"
printf '%s' "$BODY" | grep -qi "localhost" && fail "the page mentions localhost (a development API URL was built in)" || pass "no localhost in the page"
fetch "$WEB/login"; [ "$STATUS" = 200 ] && pass "SPA fallback: /login serves the app" || fail "SPA fallback: /login -> $STATUS"
asset="$(printf '%s' "$BODY" | grep -o '/assets/[^"]*\.js' | head -1)"
if [ -n "$asset" ]; then
  fetch "$WEB$asset"; { [ "$STATUS" = 200 ] && has_header cache-control && printf '%s\n' "$HEADERS" | grep "^cache-control:" | grep -q immutable; } && pass "hashed asset is cached as immutable" || fail "asset $asset -> $STATUS / cache header"
  fetch "$WEB$asset.map"; [ "$STATUS" = 200 ] && printf '%s' "$BODY" | head -c 1 | grep -q '{' && fail "a source map is published" || pass "no source map published"
fi

if [ "$WEB" != "$API" ]; then
  echo "CORS (web and API on different origins)"
  fetch "$API/api/v1/ping" -H "Origin: $WEB"
  printf '%s\n' "$HEADERS" | grep -q "^access-control-allow-origin: $WEB\$" && pass "the web origin is allowed" || fail "the web origin is not allowed by the API"
  fetch "$API/api/v1/ping" -H "Origin: https://evil.example"
  has_header access-control-allow-origin && fail "an unrelated origin is allowed" || pass "an unrelated origin is refused"
fi

if [ -n "${SMOKE_EMAIL:-}" ]; then
  echo "Sign-in (account supplied by the caller)"
  pw="${SMOKE_PASSWORD:-}"
  if [ -z "$pw" ] && [ -t 0 ]; then read -r -s -p "Password for $SMOKE_EMAIL: " pw; echo; fi
  if [ -z "$pw" ]; then fail "no SMOKE_PASSWORD and no terminal"; else
    # the body goes to curl on stdin: the password never appears in a process list
    login="$(printf '{"email":"%s","password":"%s"}' "$SMOKE_EMAIL" "$pw" | curl -sS -m "$TIMEOUT" -X POST -H 'Content-Type: application/json' -H 'X-Client: mobile' -d @- "$API/api/v1/auth/login" || true)"
    token="$(printf '%s' "$login" | sed -n 's/.*"accessToken":"\([^"]*\)".*/\1/p')"
    unset pw
    if [ -n "$token" ]; then
      pass "login succeeded"
      fetch "$API/api/v1/me" -H "Authorization: Bearer $token"; [ "$STATUS" = 200 ] && pass "GET /api/v1/me 200" || fail "GET /api/v1/me -> $STATUS"
      fetch "$API/api/v1/admin/system-health" -H "Authorization: Bearer $token"
      [ "$STATUS" = 200 ] && { pass "GET /api/v1/admin/system-health 200"; printf '%s' "$BODY" | grep -q '"databaseHealthy":true' && pass "database healthy" || fail "database not healthy"; printf '%s' "$BODY" | grep -q '"status":"Disabled"' && echo "  note e-mail delivery is DISABLED (expected until a sender is configured)"; }
    else fail "login failed"; fi
  fi
fi

echo
if [ "$failures" -eq 0 ]; then echo "All checks passed."; else echo "$failures check(s) FAILED."; exit 1; fi
