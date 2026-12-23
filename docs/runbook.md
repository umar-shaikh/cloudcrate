# Operations Runbook

Procedures cover local Compose, disposable Kind, the single-node kubeadm cluster and Helm deployment.

## Local Compose stack

Start, verify and stop the local stack from the repository root:

```bash
docker compose up -d --build --wait
./scripts/smoke-local.sh
docker compose ps
docker compose logs -f api worker
docker compose down
```

Use `docker compose down -v` to delete the local PostgreSQL and DataProtection volumes. The dashboard is at `http://localhost:8080` and the API health endpoint at `http://localhost:5000/health`; both ports are loopback-only. The default development operator key is `cloudcrate-dev-key`.

If startup fails, check `docker compose ps` and logs. The worker intentionally starts after the API is healthy because both processes apply database initialization on startup. Missing `.editorconfig` during image builds breaks Release analyzer rules for generated migrations; keep it copied in the backend Dockerfiles.

### Disposable Kind cluster

```bash
./scripts/kind-up.sh
./scripts/build-sample-app.sh ghcr.io/your-org
kind load docker-image --name cloudcrate-dev \
  ghcr.io/your-org/cloudcrate-sample-app:1.0.0 \
  ghcr.io/your-org/cloudcrate-sample-app:1.1.0
CLOUDRATE_ENVIRONMENT_DOMAIN=127.0.0.1.nip.io \
CLOUDRATE_ENVIRONMENT_PORT=30080 \
docker compose -f compose.yaml -f compose.kind.yaml up -d --wait
# Sign in and inspect /api/info; kubernetes.status should be Available.
./scripts/kind-down.sh
```

`kind-up.sh` binds the Kind API server for host and container access, adds `127.0.0.1`, `localhost` and `host.docker.internal` to the API server certificate SANs, and writes `.cloudcrate/kind-kubeconfig` plus `.cloudcrate/kind-kubeconfig.docker`. Re-run it to regenerate kubeconfigs for an existing cluster. Delete the cluster when finished to reclaim memory; do not use this disposable admin kubeconfig outside local development.

For a local lifecycle check, create an environment from the API (`POST /api/environments` with `applicationId: "sample-app"` and version `1.0.0` or `1.1.0`), wait for `Ready`, curl `http://<namespace>.127.0.0.1.nip.io:30080/healthz`, `/readyz`, `/api/info` and `/`, then delete the environment and confirm its namespace is removed. `scripts/build-sample-app.sh` accepts an optional registry prefix; if you change it, also override `CloudCrate__Catalog__ImageRegistry` (Compose) or `config.catalog.imageRegistry` (Helm) and load the matching tags into Kind.

## Single-node kubeadm cluster

After an explicitly approved Terraform apply, use the Ansible playbook in `ansible/` to configure the Azure test VM. The temporary test deployment was torn down after validation. Copy `ansible/inventory.example.ini` to the git-ignored `ansible/inventory.ini`, replace the VM public IP and SSH key path, and run `ansible-playbook site.yml` from `ansible/`. The role installs containerd, pinned Kubernetes `1.34.0`, and Calico `v3.33.1`, initializes the control plane and verifies a Ready untainted node.

See [cluster.md](cluster.md) for verification, local kubeconfig setup, overrides and disposable-cluster reset steps. Do not store kubeconfigs or private keys in git.

## Helm deployment and recovery

Full deployment details, values and production differences are in [kubernetes.md](kubernetes.md).

```bash
./scripts/verify-helm.sh
export KUBECONFIG="$PWD/.cloudcrate/kind-kubeconfig"
helm list -A
helm -n cloudcrate status cloudcrate
helm -n cloudcrate history cloudcrate
helm upgrade cloudcrate helm/cloudcrate -n cloudcrate --wait --timeout 10m
helm rollback cloudcrate 1 -n cloudcrate --wait --timeout 10m
```

- Verify the platform after install or upgrade: `kubectl -n cloudcrate get pods,pvc,ingress`, then sign in and confirm `/api/info` reports Database and Kubernetes `Available`. Dashboard at `http://cloudcrate.127.0.0.1.nip.io:30080` for Kind defaults.
- If pods restart before PostgreSQL is ready, confirm both API and worker pod specs include the `wait-for-postgres` init container; the chart adds it when `postgres.enabled=true` and `api/worker.waitForDatabase.enabled=true`.
- If PostgreSQL or DataProtection claims stay `Pending`, check for a default StorageClass or set `postgres.persistence.storageClassName` / `api.dataProtection.storageClassName`. Do not disable persistence on shared clusters.
- If `helm ... --wait` times out because images were still pulling, rerun the same `helm upgrade --install`; Helm reconciles existing resources. This also repairs a `failed` ingress-nginx release whose controller is already Running.
- `helm uninstall cloudcrate -n cloudcrate` retains the PostgreSQL/DataProtection PVCs; remove them only after confirming data is no longer needed. Cluster-scoped RBAC is removed by Helm.
- For secret handling, create `cloudcrate-secrets` with `ConnectionStrings__Postgres`, `CloudCrate__Auth__OperatorKeyHash` and `POSTGRES_PASSWORD` and set `secrets.existingSecret`; never deploy chart defaults to a shared cluster.

## CI/CD workflows

See [ci-cd.md](ci-cd.md) for full details.

```bash
./scripts/verify-ci.sh
./scripts/verify-helm.sh
./scripts/verify-security.sh
```

- CI runs on pull requests and pushes to `main`; backend, frontend, Helm, Terraform, Ansible and image builds must pass before merge. The Helm job also runs the offline security checks.
- For TLS deployments, set `config.auth.cookieSecurePolicy=Always` (or `CloudCrate__Auth__CookieSecurePolicy=Always`) and keep the API internal behind nginx/ClusterIP; see [security-review.md](security-review.md).
- `main` pushes and `v*.*.*` tags publish `ghcr.io/<owner>/cloudcrate-api`, `-worker`, `-dashboard` images tagged by branch/tag, `sha-<short>` and `latest` on the default branch. Prefer `sha-*` tags for deployments.
- To deploy to an existing approved cluster, configure the `azure-test` environment secrets (`KUBECONFIG_B64`, `CLOUDRATE_OPERATOR_KEY_HASH`, `CLOUDRATE_POSTGRES_PASSWORD`; optional connection string/GHCR pull secrets), then dispatch `Deploy to existing cluster` with dashboard/environment domains and image tag. If the NSG restricts API access, use an approved self-hosted runner or manual Helm deployment from `docs/kubernetes.md`.
- The Deploy workflow does not create or modify Azure infrastructure. If a rollout fails, inspect `kubectl -n cloudcrate get pods,pvc,ingress` and `helm -n cloudcrate history cloudcrate`, then redeploy an older `sha-*` tag or roll back with Helm from an administrator workstation.
- GHCR packages are private by default: make them public or provide `GHCR_PULL_USERNAME`/`GHCR_PULL_TOKEN` so the workflow creates the `ghcr-pull` Secret. The cluster still needs a StorageClass/provisioner for PostgreSQL and DataProtection claims.
- No automatic deployment occurs on push; environment protection/reviewers and the manual dispatch are the approval gate.

## Planned production topics

- Provisioning a short-lived Azure test VM (only after explicit approval) and immediate teardown.
- Checking CloudCrate health and worker status.
- Investigating a stuck `Deleting` environment (namespace finalizers, CNI issues).
- Retrying or manually removing a CloudCrate-managed namespace after verifying ownership labels.
- Collecting evidence for failure tests.

No cloud resources are provisioned by any command documented here without explicit approval.
