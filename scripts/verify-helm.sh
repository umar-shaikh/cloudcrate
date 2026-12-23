#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
CHART_DIR="$ROOT_DIR/helm/cloudcrate"
TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

if ! command -v helm >/dev/null 2>&1; then
  echo "Required tool 'helm' was not found in PATH." >&2
  exit 1
fi

if ! command -v python3 >/dev/null 2>&1; then
  echo "Required tool 'python3' was not found in PATH." >&2
  exit 1
fi

echo "Linting chart..."
helm lint "$CHART_DIR" --strict

echo "Rendering default manifest..."
helm template cloudcrate "$CHART_DIR" --namespace cloudcrate > "$TMP_DIR/default.yaml"

echo "Rendering with an existing Secret..."
helm template cloudcrate "$CHART_DIR" --namespace cloudcrate \
  --set secrets.existingSecret=external-secrets > "$TMP_DIR/existing-secret.yaml"

echo "Rendering with an external database..."
helm template cloudcrate "$CHART_DIR" --namespace cloudcrate \
  --set postgres.enabled=false \
  --set 'secrets.connectionString=Host=db.example;Port=5432;Database=cloudcrate;Username=cloudcrate;Password=example' \
  > "$TMP_DIR/external-db.yaml"

echo "Rendering minimal optional components..."
helm template cloudcrate "$CHART_DIR" --namespace cloudcrate \
  --set secrets.existingSecret=external-secrets \
  --set ingress.enabled=false \
  --set api.dataProtection.enabled=false \
  --set postgres.persistence.enabled=false \
  > "$TMP_DIR/minimal.yaml"

python3 - "$TMP_DIR" <<'PY'
from pathlib import Path
import sys
import yaml

root = Path(sys.argv[1])


def load(name):
    with (root / name).open() as handle:
        return [doc for doc in yaml.safe_load_all(handle) if doc]


def by_kind_and_name(docs):
    return {(doc["kind"], doc["metadata"]["name"]): doc for doc in docs}


def selector_matches(labels, selector):
    return all(labels.get(key) == value for key, value in selector.items())


default = by_kind_and_name(load("default.yaml"))
existing = by_kind_and_name(load("existing-secret.yaml"))
external = by_kind_and_name(load("external-db.yaml"))
minimal = by_kind_and_name(load("minimal.yaml"))

expected_default = {
    ("Secret", "cloudcrate-secrets"),
    ("ConfigMap", "cloudcrate-config"),
    ("ServiceAccount", "cloudcrate-api"),
    ("ServiceAccount", "cloudcrate-worker"),
    ("ClusterRole", "cloudcrate-api-reader"),
    ("ClusterRole", "cloudcrate-worker"),
    ("ClusterRoleBinding", "cloudcrate-api-reader"),
    ("ClusterRoleBinding", "cloudcrate-worker"),
    ("PersistentVolumeClaim", "cloudcrate-api-dataprotection"),
    ("Service", "api"),
    ("Service", "dashboard"),
    ("Service", "postgres"),
    ("Deployment", "cloudcrate-api"),
    ("Deployment", "cloudcrate-dashboard"),
    ("Deployment", "cloudcrate-worker"),
    ("StatefulSet", "cloudcrate-postgres"),
    ("Ingress", "cloudcrate"),
}
missing = expected_default - default.keys()
assert not missing, f"missing default resources: {sorted(missing)}"

secret = default[("Secret", "cloudcrate-secrets")]
for key in (
    "ConnectionStrings__Postgres",
    "CloudCrate__Auth__OperatorKeyHash",
    "POSTGRES_PASSWORD",
):
    assert secret["stringData"][key], f"empty secret key {key}"

configmap = default[("ConfigMap", "cloudcrate-config")]
assert configmap["data"]["CloudCrate__Kubernetes__InCluster"] == "true"
assert configmap["data"]["CloudCrate__EnvironmentUrl__BaseDomain"] == "127.0.0.1.nip.io"
assert configmap["data"]["CloudCrate__EnvironmentUrl__Port"] == "30080"
assert configmap["data"]["CloudCrate__Catalog__ImageRegistry"] == "ghcr.io/your-org"

for name, port in (("api", 8080), ("dashboard", 8080), ("postgres", 5432)):
    service = default[("Service", name)]
    assert service["spec"]["ports"][0]["port"] == port, f"{name} service port"

api = default[("Deployment", "cloudcrate-api")]
api_template = api["spec"]["template"]
api_pod = api_template["spec"]
api_container = api_pod["containers"][0]
assert api["spec"]["selector"]["matchLabels"].items() <= api_template["metadata"]["labels"].items()
assert api_pod["serviceAccountName"] == "cloudcrate-api"
assert api_pod["automountServiceAccountToken"] is True
assert api_pod["securityContext"]["runAsNonRoot"] is True
assert api_pod["securityContext"]["seccompProfile"]["type"] == "RuntimeDefault"
assert api_container["securityContext"]["allowPrivilegeEscalation"] is False
assert api_container["securityContext"]["readOnlyRootFilesystem"] is True
assert "ALL" in api_container["securityContext"]["capabilities"]["drop"]
assert {source["configMapRef"]["name"] for source in api_container["envFrom"] if "configMapRef" in source} == {"cloudcrate-config"}
assert {source["secretRef"]["name"] for source in api_container["envFrom"] if "secretRef" in source} == {"cloudcrate-secrets"}
assert any(mount["mountPath"] == "/home/app/.aspnet/DataProtection-Keys" for mount in api_container["volumeMounts"])
assert api["spec"]["strategy"]["type"] == "Recreate"
api_init = api_pod["initContainers"][0]
assert api_init["name"] == "wait-for-postgres"
assert api_init["securityContext"]["allowPrivilegeEscalation"] is False
assert api_init["securityContext"]["readOnlyRootFilesystem"] is True
assert "pg_isready" in api_init["command"][2]

worker = default[("Deployment", "cloudcrate-worker")]
worker_pod = worker["spec"]["template"]["spec"]
worker_container = worker_pod["containers"][0]
assert worker_pod["serviceAccountName"] == "cloudcrate-worker"
assert worker_pod["initContainers"][0]["name"] == "wait-for-postgres"
assert worker_container["securityContext"]["readOnlyRootFilesystem"] is True
assert worker_container["securityContext"]["allowPrivilegeEscalation"] is False

dashboard = default[("Deployment", "cloudcrate-dashboard")]
dashboard_pod = dashboard["spec"]["template"]["spec"]
dashboard_container = dashboard_pod["containers"][0]
assert dashboard_pod["automountServiceAccountToken"] is False
assert dashboard_pod["securityContext"]["runAsUser"] == 101
assert dashboard_pod["securityContext"]["runAsGroup"] == 101
assert dashboard_container["securityContext"]["readOnlyRootFilesystem"] is True
assert dashboard_container["securityContext"]["allowPrivilegeEscalation"] is False

postgres = default[("StatefulSet", "cloudcrate-postgres")]
postgres_pod = postgres["spec"]["template"]["spec"]
postgres_container = postgres_pod["containers"][0]
assert postgres_pod["automountServiceAccountToken"] is False
assert postgres_pod["securityContext"]["runAsUser"] == 70
assert postgres_pod["securityContext"]["fsGroup"] == 70
assert postgres_pod["securityContext"]["seccompProfile"]["type"] == "RuntimeDefault"
assert postgres_container["securityContext"]["allowPrivilegeEscalation"] is False
assert "ALL" in postgres_container["securityContext"]["capabilities"]["drop"]
assert postgres["spec"]["volumeClaimTemplates"][0]["metadata"]["name"] == "data"
assert postgres_container["env"][3]["name"] == "PGDATA"

ingress = default[("Ingress", "cloudcrate")]
assert ingress["spec"]["ingressClassName"] == "nginx"
assert ingress["spec"]["rules"][0]["host"] == "cloudcrate.127.0.0.1.nip.io"
backend = ingress["spec"]["rules"][0]["http"]["paths"][0]["backend"]["service"]
assert backend == {"name": "dashboard", "port": {"number": 8080}}

api_role = default[("ClusterRole", "cloudcrate-api-reader")]
worker_role = default[("ClusterRole", "cloudcrate-worker")]
for rule in api_role["rules"]:
    forbidden = {"create", "update", "patch", "delete", "deletecollection"} & set(rule["verbs"])
    assert not forbidden, f"API reader has write verbs: {forbidden}"
worker_rules = {(tuple(rule["resources"]), tuple(rule["verbs"])) for rule in worker_role["rules"]}
assert (("namespaces",), ("get", "create", "update", "delete")) in worker_rules
assert (("networkpolicies",), ("get", "create", "update")) in worker_rules

assert ("Secret", "cloudcrate-secrets") not in existing
for name in ("cloudcrate-api", "cloudcrate-worker"):
    container = existing[("Deployment", name)]["spec"]["template"]["spec"]["containers"][0]
    assert {source["secretRef"]["name"] for source in container["envFrom"] if "secretRef" in source} == {"external-secrets"}

assert ("StatefulSet", "cloudcrate-postgres") not in external
assert ("Service", "postgres") not in external
assert "initContainers" not in external[("Deployment", "cloudcrate-api")]["spec"]["template"]["spec"]
external_secret = external[("Secret", "cloudcrate-secrets")]["stringData"]
assert "Host=db.example" in external_secret["ConnectionStrings__Postgres"]

assert ("Ingress", "cloudcrate") not in minimal
assert ("PersistentVolumeClaim", "cloudcrate-api-dataprotection") not in minimal
minimal_api = minimal[("Deployment", "cloudcrate-api")]
assert minimal_api["spec"]["strategy"]["type"] == "RollingUpdate"
minimal_api_volumes = {volume["name"]: volume for volume in minimal_api["spec"]["template"]["spec"]["volumes"]}
assert "emptyDir" in minimal_api_volumes["data-protection"]
minimal_postgres = minimal[("StatefulSet", "cloudcrate-postgres")]
assert "volumeClaimTemplates" not in minimal_postgres["spec"]
assert any("emptyDir" in volume for volume in minimal_postgres["spec"]["template"]["spec"]["volumes"])

print("Rendered chart checks passed.")
PY

echo "Helm chart verification passed."
