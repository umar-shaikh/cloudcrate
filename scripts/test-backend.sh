#!/usr/bin/env bash
set -euo pipefail

# Runs unit and PostgreSQL-backed integration tests using disposable containers.
# No host .NET SDK and no published ports are required.

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
POSTGRES_IMAGE="${POSTGRES_TEST_IMAGE:-postgres:17-alpine}"
NETWORK="cloudcrate-test-net-$$"
DB_CONTAINER="cloudcrate-test-db-$$"
DB_NAME="cloudcrate_test"
DB_USER="cloudcrate"
DB_PASSWORD="cloudcrate_test"

cleanup() {
  docker rm -f "$DB_CONTAINER" >/dev/null 2>&1 || true
  docker network rm "$NETWORK" >/dev/null 2>&1 || true
}
trap cleanup EXIT

docker network create "$NETWORK" >/dev/null

docker run -d \
  --name "$DB_CONTAINER" \
  --network "$NETWORK" \
  -e "POSTGRES_USER=$DB_USER" \
  -e "POSTGRES_PASSWORD=$DB_PASSWORD" \
  -e "POSTGRES_DB=$DB_NAME" \
  "$POSTGRES_IMAGE" >/dev/null

echo "Waiting for PostgreSQL test container ($DB_CONTAINER)..."
ready=0
for _ in $(seq 1 60); do
  if docker exec "$DB_CONTAINER" pg_isready -U "$DB_USER" -d "$DB_NAME" >/dev/null 2>&1; then
    ready=1
    break
  fi
  sleep 1
done

if [[ "$ready" -ne 1 ]]; then
  echo "PostgreSQL test container did not become ready." >&2
  docker logs "$DB_CONTAINER" >&2 || true
  exit 1
fi

export CLOUDRATE_DOCKER_NETWORK="$NETWORK"
export CLOUDRATE_TEST_DB_CONNECTION="Host=$DB_CONTAINER;Port=5432;Database=$DB_NAME;Username=$DB_USER;Password=$DB_PASSWORD"

"$ROOT_DIR/scripts/dotnet.sh" test CloudCrate.sln --logger "console;verbosity=normal" "$@"
