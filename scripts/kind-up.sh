#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
STATE_DIR="$ROOT_DIR/.cloudcrate"
CLUSTER_NAME="${CLOUDCRATE_KIND_CLUSTER:-cloudcrate-dev}"
CONTEXT="kind-$CLUSTER_NAME"
HOST_KUBECONFIG="$STATE_DIR/kind-kubeconfig"
DOCKER_KUBECONFIG="$STATE_DIR/kind-kubeconfig.docker"
KIND_CONFIG="$STATE_DIR/kind-config.yaml"

for tool in docker kind kubectl; do
  if ! command -v "$tool" >/dev/null 2>&1; then
    echo "Required tool '$tool' was not found in PATH." >&2
    exit 1
  fi
done

if ! docker info >/dev/null 2>&1; then
  echo "Docker daemon is not reachable." >&2
  exit 1
fi

mkdir -p "$STATE_DIR"
chmod 700 "$STATE_DIR"

cat > "$KIND_CONFIG" <<'EOF'
kind: Cluster
apiVersion: kind.x-k8s.io/v1alpha4
networking:
  apiServerAddress: "0.0.0.0"
  apiServerPort: 0
nodes:
  - role: control-plane
    extraPortMappings:
      - containerPort: 30080
        hostPort: 30080
        protocol: TCP
kubeadmConfigPatches:
  - |
    kind: ClusterConfiguration
    apiServer:
      certSANs:
        - "127.0.0.1"
        - "localhost"
        - "host.docker.internal"
EOF

if kind get clusters 2>/dev/null | grep -Fxq "$CLUSTER_NAME"; then
  echo "Reusing existing Kind cluster '$CLUSTER_NAME'..."
  kind get kubeconfig --name "$CLUSTER_NAME" > "$HOST_KUBECONFIG"
else
  echo "Creating Kind cluster '$CLUSTER_NAME'..."
  kind create cluster \
    --name "$CLUSTER_NAME" \
    --config "$KIND_CONFIG" \
    --kubeconfig "$HOST_KUBECONFIG" \
    --wait 120s
fi

SERVER="$(kubectl --kubeconfig "$HOST_KUBECONFIG" config view --minify -o jsonpath='{.clusters[0].cluster.server}')"
CLUSTER_ENTRY="$(kubectl --kubeconfig "$HOST_KUBECONFIG" config view --minify -o jsonpath='{.clusters[0].name}')"
PORT="${SERVER##*:}"

if [[ ! "$PORT" =~ ^[0-9]+$ ]]; then
  echo "Could not determine the Kind API server port from '$SERVER'." >&2
  exit 1
fi

kubectl --kubeconfig "$HOST_KUBECONFIG" config set-cluster "$CLUSTER_ENTRY" \
  --server="https://127.0.0.1:$PORT" >/dev/null

cp "$HOST_KUBECONFIG" "$DOCKER_KUBECONFIG"
kubectl --kubeconfig "$DOCKER_KUBECONFIG" config set-cluster "$CLUSTER_ENTRY" \
  --server="https://host.docker.internal:$PORT" >/dev/null

chmod 600 "$HOST_KUBECONFIG"
chmod 644 "$DOCKER_KUBECONFIG"

kubectl --kubeconfig "$HOST_KUBECONFIG" get nodes >/dev/null

echo "Kind cluster '$CLUSTER_NAME' is ready."
echo "Host kubectl: export KUBECONFIG=$HOST_KUBECONFIG"
echo "Compose stack: docker compose -f compose.yaml -f compose.kind.yaml up -d --build"
echo "Helm ingress-nginx NodePort 30080 is mapped to host port 30080."
echo "Context: $CONTEXT"
