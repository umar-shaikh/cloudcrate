#!/usr/bin/env bash
set -euo pipefail

# Runs Node/npm commands inside Docker so no local Node installation is needed.
# Usage: ./scripts/node.sh npm run build

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
IMAGE="${NODE_IMAGE:-node:22-alpine}"
CACHE_DIR="${XDG_CACHE_HOME:-$HOME/.cache}/cloudcrate/npm"

mkdir -p "$CACHE_DIR"

exec docker run --rm \
  --user "$(id -u):$(id -g)" \
  -e HOME=/tmp \
  -e npm_config_cache=/tmp/npm \
  -e npm_config_fund=false \
  -e npm_config_audit=false \
  -v "$ROOT_DIR":/workspace \
  -v "$CACHE_DIR":/tmp/npm \
  -w /workspace/frontend/cloudcrate-dashboard \
  "$IMAGE" "$@"
