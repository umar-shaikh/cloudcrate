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

After an explicitly approved provisioning session, the manual `Provision Azure cluster` workflow (`.github/workflows/azure-provision.yml`) applies Terraform with remote state using GitHub OIDC, then automatically runs Ansible and verifies the node. It is manual-only under the protected `azure-provision` environment and has no destroy workflow. See [terraform.md](terraform.md) and [ci-cd.md](ci-cd.md) for the one-time state backend, federated credential and environment setup. For a local fallback after Terraform apply, copy `ansible/inventory.example.ini` to the git-ignored `ansible/inventory.ini`, replace the VM public IP and SSH key path, and run `ansible-playbook site.yml` from `ansible/`. The role installs containerd, pinned Kubernetes `1.34.0`, and Calico `v3.33.1`, initializes the control plane and verifies a Ready untainted node. The temporary test deployment was torn down after validation.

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

- CI runs on pull requests and pushes to `main`; backend, frontend, Helm, Terraform, Ansible and image builds must pass before merge. The Helm job also runs the offline security checks. On `main`, a successful CI run calls image publishing and then deployment when automatic CD is enabled.
- For TLS deployments, set `config.auth.cookieSecurePolicy=Always` (or `CloudCrate__Auth__CookieSecurePolicy=Always`) and keep the API internal behind nginx/ClusterIP; see [security-review.md](security-review.md).
- `main` pushes, `v*.*.*` tags and manual publish dispatch publish `ghcr.io/<owner>/cloudcrate-api`, `-worker`, `-dashboard` images tagged by branch/tag, `sha-<short>` and `latest` on the default branch. Automatic deployments use the `sha-*` tag for the triggering commit.
- Provisioning is manual-only through `Provision Azure cluster` under the protected `azure-provision` environment. It uses GitHub OIDC (`id-token: write`, no Azure client secret), terraform remote state variables (`TF_STATE_RESOURCE_GROUP`, `TF_STATE_STORAGE_ACCOUNT`, `TF_STATE_CONTAINER`, optional `TF_STATE_KEY`), secrets (`AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `AZURE_SSH_PRIVATE_KEY`), and runs Terraform apply followed automatically by Ansible. The federated credential subject must target environment `azure-provision`.
- Automatic CD requires a provisioned cluster and repository configuration: `azure-test` environment secrets (`KUBECONFIG_B64`, `CLOUDRATE_OPERATOR_KEY_HASH`, `CLOUDRATE_POSTGRES_PASSWORD`; optional connection string/GHCR pull secrets), variables (`CLOUDRATE_AUTO_DEPLOY_ENABLED=true`, `CLOUDRATE_DASHBOARD_HOST`, `CLOUDRATE_ENVIRONMENT_BASE_DOMAIN`, and `CLOUDRATE_DEPLOY_RUNNER=self-hosted` or a reachable runner label), and a running self-hosted/custom runner with access to port 6443. Remove required reviewers on `azure-test` for unattended runs; keep them for approval-gated runs.
- Pushing to `main` then runs CI -> publish images -> deploy `sha-<short>`. Tag pushes publish images only. Manual dispatch of `Deploy to existing cluster` remains available with the same secrets/variables and optional input overrides.
- The Deploy workflow does not create or modify Azure infrastructure. If a rollout fails, inspect `kubectl -n cloudcrate get pods,pvc,ingress` and `helm -n cloudcrate history cloudcrate`, then push a fix, redeploy an older `sha-*` tag manually, or roll back with Helm from an administrator workstation.
- GHCR packages are private by default: make them public or provide `GHCR_PULL_USERNAME`/`GHCR_PULL_TOKEN` so the workflow creates the `ghcr-pull` Secret. The cluster still needs a StorageClass/provisioner for PostgreSQL and DataProtection claims.
- Automatic deployment is skipped while `CLOUDRATE_AUTO_DEPLOY_ENABLED` is unset or `false`. Once enabled, it fails if Azure is deleted or `KUBECONFIG_B64` is stale until the cluster is provisioned again with the manual workflow.
- Teardown is not automated in GitHub Actions: use an explicitly approved Terraform destroy with the configured remote backend or Azure resource-group deletion, verify the resource group is gone, and remove the remote state blob only when permanently finished.

## Planned production topics

- Verifying teardown and remote-state cleanup after an explicitly approved Azure test session.
- Checking CloudCrate health and worker status.
- Investigating a stuck `Deleting` environment (namespace finalizers, CNI issues).
- Retrying or manually removing a CloudCrate-managed namespace after verifying ownership labels.
- Collecting evidence for failure tests.

No cloud resources are provisioned by any command documented here without explicit approval.
