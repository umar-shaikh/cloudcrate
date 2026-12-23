#!/usr/bin/env bash
set -euo pipefail

BASE_URL="${CLOUDRATE_DASHBOARD_URL:-http://localhost:8080}"
API_URL="${CLOUDRATE_API_URL:-http://localhost:5000}"
OPERATOR_KEY="${CLOUDRATE_OPERATOR_KEY:-cloudcrate-dev-key}"
TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

fail() {
  echo "Smoke check failed: $*" >&2
  exit 1
}

assert_contains() {
  local file="$1"
  local expected="$2"
  local label="$3"
  grep -Fq -- "$expected" "$file" || fail "$label (missing '$expected')"
}

fetch() {
  local output_file="$1"
  shift
  curl -sS -o "$output_file" -w '%{http_code}' "$@"
}

if ! command -v curl >/dev/null 2>&1; then
  echo "Required tool 'curl' was not found in PATH." >&2
  exit 1
fi

status="$(fetch "$TMP_DIR/root.html" "$BASE_URL/")"
[[ "$status" == "200" ]] || fail "dashboard root returned HTTP $status"
assert_contains "$TMP_DIR/root.html" "<title>CloudCrate</title>" "dashboard root HTML"
grep -Fq 'media="print"' "$TMP_DIR/root.html" && fail "dashboard stylesheet is deferred to print media"
css_path="$(sed -n 's/.*href="\([^"]*\.css\)".*/\1/p' "$TMP_DIR/root.html" | head -n 1)"
[[ -n "$css_path" ]] || fail "dashboard root HTML is missing a stylesheet link"
status="$(fetch "$TMP_DIR/styles.css" "$BASE_URL/$css_path")"
[[ "$status" == "200" ]] || fail "dashboard stylesheet returned HTTP $status"
assert_contains "$TMP_DIR/styles.css" "--brand-400" "dashboard stylesheet contents"

status="$(fetch "$TMP_DIR/spa.html" "$BASE_URL/environments")"
[[ "$status" == "200" ]] || fail "SPA fallback returned HTTP $status"
assert_contains "$TMP_DIR/spa.html" "<app-root>" "SPA fallback HTML"

status="$(fetch "$TMP_DIR/dashboard-health.txt" "$BASE_URL/health")"
[[ "$status" == "200" ]] || fail "dashboard health returned HTTP $status"
[[ "$(tr -d '[:space:]' < "$TMP_DIR/dashboard-health.txt")" == "ok" ]] || fail "dashboard health body was not 'ok'"

status="$(fetch "$TMP_DIR/api-health.json" "$API_URL/health")"
[[ "$status" == "200" ]] || fail "API health returned HTTP $status"
assert_contains "$TMP_DIR/api-health.json" '"status":"Healthy"' "API health response"

status="$(fetch "$TMP_DIR/unauthorized.json" "$BASE_URL/api/dashboard")"
[[ "$status" == "401" ]] || fail "unauthenticated protected endpoint returned HTTP $status"
assert_contains "$TMP_DIR/unauthorized.json" '"code":"unauthorized"' "unauthenticated ProblemDetails"

status="$(
  curl -sS \
    -o "$TMP_DIR/login.json" \
    -D "$TMP_DIR/login.headers" \
    -c "$TMP_DIR/cookies.txt" \
    -H 'Content-Type: application/json' \
    -d "{\"key\":\"$OPERATOR_KEY\"}" \
    -w '%{http_code}' \
    "$BASE_URL/api/auth/login"
)"
[[ "$status" == "200" ]] || fail "login returned HTTP $status"
assert_contains "$TMP_DIR/login.json" '"authenticated":true' "login response"
assert_contains "$TMP_DIR/login.headers" "cloudcrate.session=" "login session cookie"
grep -qi '^set-cookie: .*httponly' "$TMP_DIR/login.headers" || fail "session cookie is missing HttpOnly"
grep -qi '^set-cookie: .*samesite=strict' "$TMP_DIR/login.headers" || fail "session cookie is missing SameSite=Strict"

check_authenticated() {
  local path="$1"
  local expected="$2"
  local body="$TMP_DIR/$(echo "$path" | tr '/' '_').json"
  local code
  code="$(fetch "$body" -b "$TMP_DIR/cookies.txt" "$BASE_URL$path")"
  [[ "$code" == "200" ]] || fail "$path returned HTTP $code"
  assert_contains "$body" "$expected" "$path response"
}

check_authenticated "/api/auth/me" '"authenticated":true'
check_authenticated "/api/info" '"service":"CloudCrate.Api"'
check_authenticated "/api/dashboard" '"totalEnvironments":'
check_authenticated "/api/environments" '"items":'
check_authenticated "/api/applications" '"id":"sample-app"'

status="$(fetch "$TMP_DIR/logout.txt" -b "$TMP_DIR/cookies.txt" -c "$TMP_DIR/cookies.txt" -X POST "$BASE_URL/api/auth/logout")"
[[ "$status" == "204" ]] || fail "logout returned HTTP $status"
status="$(fetch "$TMP_DIR/after-logout.json" -b "$TMP_DIR/cookies.txt" "$BASE_URL/api/auth/me")"
[[ "$status" == "401" ]] || fail "session remained authenticated after logout (HTTP $status)"

echo "Local stack smoke test passed."
echo "  Dashboard: $BASE_URL"
echo "  API:       $API_URL"
