# Kubernetes Deployment (Helm)

> Status: Helm chart and ingress-nginx values are complete. They were validated with offline checks, a disposable Kind cluster and the temporary Azure kubeadm cluster. The `sample-app/` reference application and its `1.0.0`/`1.1.0` images are validated locally end-to-end.

## Overview

The CloudCrate Helm chart in `helm/cloudcrate/` deploys the platform into one namespace:

| Resource | Purpose |
|---|---|
| `Deployment/cloudcrate-api` | API on port 8080, `/ready` readiness, `/health` startup/liveness, persistent DataProtection keys |
| `Deployment/cloudcrate-worker` | Background operation, expiration and reconciliation worker; no Service |
| `Deployment/cloudcrate-dashboard` | Unprivileged nginx dashboard on port 8080, proxies `/api` to the `api` Service |
| `StatefulSet/cloudcrate-postgres` | Optional PostgreSQL 17 with a PersistentVolumeClaim (`postgres.enabled`) |
| `Service/api`, `Service/dashboard`, `Service/postgres` | ClusterIP services; the dashboard image requires the API Service to be named `api` |
| `ConfigMap/cloudcrate-config` | Non-secret platform, URL, catalog, auth, worker and build settings |
| `Secret/cloudcrate-secrets` | PostgreSQL connection string, operator key hash and database password, unless `secrets.existingSecret` is supplied |
| `PersistentVolumeClaim/*` | PostgreSQL data and API DataProtection keys |
| `Ingress/cloudcrate` | Host-based ingress to the dashboard through IngressClass `nginx` |
| ServiceAccounts + ClusterRoles/Bindings | Separate least-privilege API reader and worker writer identities |

The worker is still the only component that mutates Kubernetes. The API's ClusterRole has no create, update, patch or delete verbs. The worker uses its own ServiceAccount with in-cluster configuration (`CloudCrate__Kubernetes__InCluster=true`). Both deployments wait for PostgreSQL with a `pg_isready` init container before starting.

## Prerequisites

- Helm v3 and kubectl.
- A Kubernetes cluster supported by the chart (`kubeVersion: >=1.30.0-0`); verified locally on Kubernetes v1.34.0.
- `ingress-nginx` installed with IngressClass `nginx` (values examples are provided).
- A default StorageClass for the PostgreSQL and DataProtection claims, or explicit `storageClassName` values. The kubeadm cluster has no built-in dynamic provisioner; install a provisioner such as `local-path-provisioner`, supply static PersistentVolumes, or disable persistence only for a throwaway test.
- Cluster RBAC permission to create ClusterRoles and ClusterRoleBindings (the chart creates cluster-scoped RBAC by default).
- Images available to the cluster, either built locally and loaded (Kind) or published to a registry (`images.*.repository`/`tag`). Chart defaults use local image names `cloudcrate-api:local`, `cloudcrate-worker:local`, `cloudcrate-dashboard:local` and `postgres:17-alpine`; catalog environments use `<config.catalog.imageRegistry>/cloudcrate-sample-app:1.0.0` and `:1.1.0`. The sample app is built by `scripts/build-sample-app.sh` and published by `.github/workflows/publish-images.yml`; platform images can also be published to GHCR (see [ci-cd.md](ci-cd.md)).

## Validation

Offline chart checks are repeatable and require no cluster:

```bash
./scripts/verify-helm.sh
./scripts/verify-security.sh
```

`verify-helm.sh` runs `helm lint --strict`, renders default and variant manifests (existing Secret, external database, disabled ingress/persistence) and checks services, security contexts, probes, init containers, RBAC verbs, secret references, storage and ingress wiring. `verify-security.sh` checks workflow pinning, container/nginx/API hardening, Helm controls, Terraform NSG restrictions and Ansible checksum pinning.

Live validation in a disposable Kind cluster confirmed the deployed API, worker, dashboard and PostgreSQL pods were Ready with zero restarts (after the PostgreSQL wait init containers), both PVCs were Bound, ingress served the dashboard and `/health`, login and `/api/info` reported Database and Kubernetes Available, and impersonated `kubectl auth can-i` checks matched the split RBAC. In a fresh disposable Kind cluster with ingress-nginx and the Kind-enabled local stack, both `sample-app` versions `1.0.0` and `1.1.0` provisioned to `Ready`; the worker created the namespace with restricted Pod Security, Deployment, Service, ConfigMap, Ingress, quota, LimitRange and NetworkPolicy; the pod ran as non-root with a read-only root filesystem; ingress served `/healthz`, `/readyz`, `/api/info` and `/` with the expected application version; deleting each environment removed its namespace and marked it `Deleted`.

Direct rendering:

```bash
helm lint helm/cloudcrate --strict
helm template cloudcrate helm/cloudcrate --namespace cloudcrate
```

## Install ingress-nginx

Add the chart repository once:

```bash
helm repo add ingress-nginx https://kubernetes.github.io/ingress-nginx
helm repo update
```

### Disposable Kind cluster

`scripts/kind-up.sh` maps host port `30080` to node container port `30080`. If an older `cloudcrate-dev` cluster was created before this mapping existed, delete it with `./scripts/kind-down.sh` and recreate it.

```bash
helm upgrade --install ingress-nginx ingress-nginx/ingress-nginx \
  --namespace ingress-nginx --create-namespace \
  --version 4.15.1 -f kubernetes/ingress-nginx/values-kind.yaml \
  --wait --timeout 10m
```

The Kind values expose the controller as NodePort `30080` and disable admission webhooks to keep the local footprint small.

### Single-node kubeadm cluster

```bash
helm upgrade --install ingress-nginx ingress-nginx/ingress-nginx \
  --namespace ingress-nginx --create-namespace \
  --version 4.15.1 -f kubernetes/ingress-nginx/values-kubeadm.yaml \
  --wait --timeout 10m
```

The kubeadm values enable `hostNetwork` so ingress-nginx binds directly to the node's TCP 80/443 ports. The Terraform NSG already allows 80/443 while keeping SSH and the Kubernetes API restricted.

## Local Kind deployment

Build/load the local images and install the chart with its development defaults:

```bash
./scripts/kind-up.sh
./scripts/build-sample-app.sh ghcr.io/your-org
kind load docker-image --name cloudcrate-dev \
  ghcr.io/your-org/cloudcrate-sample-app:1.0.0 \
  ghcr.io/your-org/cloudcrate-sample-app:1.1.0
docker compose build api worker dashboard
kind load docker-image --name cloudcrate-dev \
  cloudcrate-api:local cloudcrate-worker:local cloudcrate-dashboard:local

export KUBECONFIG="$PWD/.cloudcrate/kind-kubeconfig"
helm upgrade --install cloudcrate helm/cloudcrate \
  --namespace cloudcrate --create-namespace --wait --timeout 10m
```

`scripts/build-sample-app.sh` defaults to `ghcr.io/your-org`, matching the chart's `config.catalog.imageRegistry` default, and builds both `1.0.0` and `1.1.0`. Pass a different registry prefix (or set `CLOUDRATE_IMAGE_REGISTRY`) and override `config.catalog.imageRegistry` when deploying. Local Kind clusters need the sample-app images loaded with `kind load docker-image` with the exact repository/tag pair; clusters pulling from a registry get the images from the publish workflow.

The chart defaults target this topology:

- dashboard host: `http://cloudcrate.127.0.0.1.nip.io:30080`
- environment URLs: `http://<namespace>.127.0.0.1.nip.io:30080`
- development operator key: `cloudcrate-dev-key`

Verify from the host:

```bash
curl -fsS --resolve cloudcrate.127.0.0.1.nip.io:30080:127.0.0.1 \
  http://cloudcrate.127.0.0.1.nip.io:30080/health

curl -c /tmp/cloudcrate-cookies \
  --resolve cloudcrate.127.0.0.1.nip.io:30080:127.0.0.1 \
  -H 'Content-Type: application/json' \
  -d '{"key":"cloudcrate-dev-key"}' \
  http://cloudcrate.127.0.0.1.nip.io:30080/api/auth/login

curl -b /tmp/cloudcrate-cookies \
  --resolve cloudcrate.127.0.0.1.nip.io:30080:127.0.0.1 \
  http://cloudcrate.127.0.0.1.nip.io:30080/api/info
```

`/api/info` should report both `database` and `kubernetes` components as `Available`.

## Production-style deployment

### 1. Provide secrets

The default chart values contain the local development password and operator key hash. Do not use them on a shared cluster.

Generate a PBKDF2 hash without writing the plaintext key to disk:

```bash
./scripts/hash-operator-key.sh
```

Create the Secret before installing the chart:

```bash
kubectl create namespace cloudcrate

kubectl -n cloudcrate create secret generic cloudcrate-secrets \
  --from-literal='ConnectionStrings__Postgres=Host=postgres;Port=5432;Database=cloudcrate;Username=cloudcrate;Password=<database-password>' \
  --from-literal='CloudCrate__Auth__OperatorKeyHash=<pbkdf2-hash>' \
  --from-literal='POSTGRES_PASSWORD=<database-password>'
```

The chart-managed and existing Secret contracts use the same keys:

| Key | Purpose |
|---|---|
| `ConnectionStrings__Postgres` | Npgsql connection string used by API and worker |
| `CloudCrate__Auth__OperatorKeyHash` | PBKDF2-SHA256 operator credential hash |
| `POSTGRES_PASSWORD` | Password for the in-chart PostgreSQL StatefulSet |

Use the same database password in the connection string and `POSTGRES_PASSWORD` when `postgres.enabled=true`. For external databases, set `postgres.enabled=false` and provide `secrets.connectionString` (chart-managed Secret) or put the connection string in the existing Secret.

### 2. Install with explicit settings

For the kubeadm cluster, replace `<vm-public-ip>` with the Azure public IP and update image repositories/tags:

```bash
helm upgrade --install cloudcrate helm/cloudcrate \
  --namespace cloudcrate --create-namespace \
  --set secrets.existingSecret=cloudcrate-secrets \
  --set config.environmentUrl.baseDomain=<vm-public-ip>.nip.io \
  --set config.environmentUrl.port=80 \
  --set ingress.host=cloudcrate.<vm-public-ip>.nip.io \
  --set config.catalog.imageRegistry=<registry>/<namespace> \
  --set config.build.commit=<git-sha> \
  --set config.build.time=<utc-timestamp> \
  --set images.api.repository=<registry>/cloudcrate-api \
  --set images.api.tag=<version> \
  --set images.worker.repository=<registry>/cloudcrate-worker \
  --set images.worker.tag=<version> \
  --set images.dashboard.repository=<registry>/cloudcrate-dashboard \
  --set images.dashboard.tag=<version> \
  --wait --timeout 10m
```

- Environment hostnames are built by the backend as `<environment-namespace>.<baseDomain>`; `nip.io` resolves both the dashboard host and environment hosts to the VM IP in this HTTP-only setup.
- If the cluster has no default StorageClass, install a provisioner or set `postgres.persistence.storageClassName` / `api.dataProtection.storageClassName`. Disabling persistence is for disposable tests only.
- `config.catalog.imageRegistry` controls seeded image repositories (`<registry>/cloudcrate-sample-app:1.0.0` and `:1.1.0`). The sample application lives in `sample-app/` and its two catalog images are built and published with matching version tags; use a registry visible to the cluster or load the images locally for Kind.
- For TLS, configure an ingress TLS Secret with `ingress.tls`, set `config.environmentUrl.scheme=https` and port `443`, update the `ssl-redirect` annotation, and set `config.auth.cookieSecurePolicy=Always`. TLS/cert-manager is not installed by this chart.

### 3. Configuration keys

| Values path | Environment key | Notes |
|---|---|---|
| `config.environmentUrl.scheme/baseDomain/port` | `CloudCrate__EnvironmentUrl__*` | Used by API for links and worker for stored environment URLs |
| `config.catalog.imageRegistry` | `CloudCrate__Catalog__ImageRegistry` | Catalog image registry prefix |
| `config.kubernetes.*` | `CloudCrate__Kubernetes__*` | In-cluster client, IngressClass, managed-by label, timeout and log limits |
| `config.auth.*` | `CloudCrate__Auth__*` | Session minutes, cookie name, cookie Secure policy (`SameAsRequest`/`Always`/`None`) and login rate limits |
| `config.platform.*` | `CloudCrate__Platform__*` | Lifetime limits and page sizes |
| `config.worker.*` | `CloudCrate__Worker__*` | Polling, lease, retry, expiry and reconciliation tuning |
| `config.build.*` | `CloudCrate__Build__*` | Commit/time shown by `/api/info` |

Resource requests/limits, node selectors, tolerations, affinities and `extraEnv` are configurable per component under `api`, `worker`, `dashboard` and `postgres`.

## Verification and operations

```bash
kubectl -n cloudcrate get pods,svc,pvc,ingress
kubectl -n cloudcrate describe pod -l app.kubernetes.io/component=api
kubectl -n cloudcrate logs -f deployment/cloudcrate-worker

helm history cloudcrate -n cloudcrate
helm rollback cloudcrate 1 -n cloudcrate

helm uninstall cloudcrate -n cloudcrate
```

- Rollout checksums on the API/worker/dashboard pod templates include the ConfigMap (and chart-managed Secret), so configuration changes trigger a rollout.
- The API uses `Recreate` when DataProtection persistence is enabled because its claim is `ReadWriteOnce`.
- `helm uninstall` removes workloads, Services, Ingress, ServiceAccounts and ClusterRoles/ClusterRoleBindings; PostgreSQL and DataProtection PVCs are retained. Delete them explicitly only after confirming data is no longer needed.
- If `helm ... --wait` times out while images are still pulling, rerun the same `helm upgrade --install` command; Helm reuses the created resources. A failed initial ingress-nginx release can be repaired the same way.
- RBAC grants the worker cluster-wide namespace write permissions because environments are created as arbitrary namespaces. The gateway enforces CloudCrate ownership labels before deletion and restart; the API identity has read-only cluster permissions.

## Remaining limitations

- Sample-app images must exist for every catalog version (`1.0.0` and `1.1.0` today): use the publish workflow for a registry-backed cluster, or build and load them locally for Kind. Adding a catalog version also requires publishing/loading its matching `cloudcrate-sample-app:<version>` image or updating the seeder to point at existing image tags.
- No TLS/cert-manager; environment and dashboard URLs are HTTP and depend on nip.io DNS.
- Single-node clusters have no high availability, and kubeadm storage requires a provisioner or static volumes.
- No platform-namespace NetworkPolicy or monitoring stack is included. Environment NetworkPolicy ingress is namespace-wide as an accepted risk because kubeadm ingress-nginx uses `hostNetwork`; see [security-review.md](security-review.md). Prometheus/Grafana and `/metrics` are deferred.
- The chart supports one CloudCrate release per namespace because Service names `api`, `dashboard` and `postgres` are fixed to match image/runtime defaults, and ClusterRole names are release-name scoped across the cluster.
