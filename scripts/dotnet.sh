#!/usr/bin/env bash
set -euo pipefail

# Runs the pinned .NET SDK inside Docker so no local .NET installation is needed.
# Usage: ./scripts/dotnet.sh build CloudCrate.sln

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
IMAGE="${DOTNET_SDK_IMAGE:-mcr.microsoft.com/dotnet/sdk:10.0}"
CACHE_DIR="${XDG_CACHE_HOME:-$HOME/.cache}/cloudcrate/nuget"

mkdir -p "$CACHE_DIR"

docker_args=(
  --rm
  --user "$(id -u):$(id -g)"
  -e HOME=/tmp
  -e DOTNET_CLI_HOME=/tmp
  -e DOTNET_NOLOGO=1
  -e DOTNET_CLI_TELEMETRY_OPTOUT=1
  -e NUGET_PACKAGES=/tmp/nuget
  -v "$ROOT_DIR":/workspace
  -v "$CACHE_DIR":/tmp/nuget
  -w /workspace
)

if [[ -n "${CLOUDRATE_DOCKER_NETWORK:-}" ]]; then
  docker_args+=(--network "$CLOUDRATE_DOCKER_NETWORK")
fi

if [[ -n "${CLOUDRATE_TEST_DB_CONNECTION:-}" ]]; then
  docker_args+=(-e CLOUDRATE_TEST_DB_CONNECTION)
fi

exec docker run "${docker_args[@]}" "$IMAGE" dotnet "$@"
