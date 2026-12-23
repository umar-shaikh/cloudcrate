#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
REGISTRY="${1:-${CLOUDRATE_IMAGE_REGISTRY:-ghcr.io/your-org}}"
REGISTRY="${REGISTRY%/}"
VERSIONS="${CLOUDRATE_SAMPLE_APP_VERSIONS:-1.0.0 1.1.0}"

if [[ -z "$REGISTRY" ]]; then
  echo "An image registry prefix is required." >&2
  exit 1
fi

for version in $VERSIONS; do
  image="$REGISTRY/cloudcrate-sample-app:$version"
  echo "Building $image..."
  docker build \
    --build-arg "APP_VERSION=$version" \
    --tag "$image" \
    "$ROOT_DIR/sample-app"
  echo "Built $image"
done
