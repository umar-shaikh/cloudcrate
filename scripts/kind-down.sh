#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
STATE_DIR="$ROOT_DIR/.cloudcrate"
CLUSTER_NAME="${CLOUDCRATE_KIND_CLUSTER:-cloudcrate-dev}"

if ! command -v kind >/dev/null 2>&1; then
  echo "Required tool 'kind' was not found in PATH." >&2
  exit 1
fi

if kind get clusters 2>/dev/null | grep -Fxq "$CLUSTER_NAME"; then
  kind delete cluster --name "$CLUSTER_NAME"
else
  echo "Kind cluster '$CLUSTER_NAME' does not exist."
fi

rm -f \
  "$STATE_DIR/kind-kubeconfig" \
  "$STATE_DIR/kind-kubeconfig.docker" \
  "$STATE_DIR/kind-config.yaml"
rmdir "$STATE_DIR" 2>/dev/null || true
