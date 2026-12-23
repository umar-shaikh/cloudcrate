# CI/CD (GitHub Actions)

> Status: workflows are implemented and locally validated with `./scripts/verify-ci.sh` and `./scripts/verify-security.sh`. Pushes to `main` run CI and image publishing; deployment remains manual and approval-gated. CI/CD never provisions Azure infrastructure.

## Workflows

| Workflow | File | Trigger | Purpose |
|---|---|---|---|
| CI | `.github/workflows/ci.yml` | Push to `main`, pull requests, manual dispatch | Backend tests, frontend tests/build/formatting, Helm/workflow checks, offline Terraform/Ansible validation, image build checks |
| Publish images | `.github/workflows/publish-images.yml` | Push to `main`, `v*.*.*` tags, manual dispatch | Build and push platform images and versioned sample-app images to GitHub Container Registry (GHCR) |
| Deploy to existing cluster | `.github/workflows/deploy.yml` | Manual dispatch with `azure-test` environment approval | Install/upgrade ingress-nginx and deploy the Helm chart to an already-provisioned cluster |

All workflows declare explicit least-privilege top-level permissions and use concurrency controls. There is no Azure provisioning workflow, Terraform apply, or credential-bearing scheduled deployment.

## CI pipeline (`ci.yml`)

- **Backend:** runs `./scripts/test-backend.sh`, which starts a disposable PostgreSQL 17 container and runs unit and integration tests in the pinned .NET 10 SDK container.
- **Frontend:** uses Node from `.nvmrc` with npm caching, runs `npm ci`, `npm test -- --watch=false`, `npm run build` and Prettier checks from `frontend/cloudcrate-dashboard`.
- **Helm and workflows:** installs PyYAML and Helm v3.22.2, runs `./scripts/verify-ci.sh`, `./scripts/verify-helm.sh` (`helm lint --strict` plus variant render assertions) and `./scripts/verify-security.sh` (offline security control checks).
- **Infrastructure:** Terraform 1.17.2 runs `fmt -recursive -check`, `init -backend=false -input=false`, `validate` and offline mock-provider `test`; no Azure login or state backend is used.
- **Ansible:** installs `ansible-core==2.20.1` and runs `ansible-playbook -i inventory.example.ini --syntax-check site.yml` in `ansible/`; no VM is contacted.
- **Container images:** builds `docker/api.Dockerfile`, `docker/worker.Dockerfile`, the dashboard Dockerfile and `sample-app/Dockerfile` with Buildx without pushing, using GitHub Actions cache.

Concurrency cancels superseded CI runs on the same ref.

## Image publishing (`publish-images.yml`)

On pushes to `main`, `v*.*.*` tags or manual dispatch, the workflow builds `linux/amd64` images and pushes them to:

- `ghcr.io/<lowercase-owner>/cloudcrate-api`
- `ghcr.io/<lowercase-owner>/cloudcrate-worker`
- `ghcr.io/<lowercase-owner>/cloudcrate-dashboard`

`docker/metadata-action` produces tags for the branch (`main`), release tag (`v1.2.3`), commit (`sha-<short-sha>`) and `latest` on the default branch. The workflow uses the repository `GITHUB_TOKEN` with `contents: read` and `packages: write`; no long-lived registry password is stored.

A separate `publish-sample-app` job builds `sample-app/` for `linux/amd64` with `APP_VERSION` set from its matrix and pushes the catalog's exact image tags:

- `ghcr.io/<lowercase-owner>/cloudcrate-sample-app:1.0.0`
- `ghcr.io/<lowercase-owner>/cloudcrate-sample-app:1.1.0`

The catalog expects version tags rather than branch/SHA tags, so the seeder's `1.0.0` and `1.1.0` versions map directly to these images. When adding a catalog version, add its matching matrix entry and ensure the image is published.

The chart consumes these images with:

```bash
--set images.api.repository=ghcr.io/<owner>/cloudcrate-api \
--set images.api.tag=<tag> \
--set images.worker.repository=ghcr.io/<owner>/cloudcrate-worker \
--set images.worker.tag=<tag> \
--set images.dashboard.repository=ghcr.io/<owner>/cloudcrate-dashboard \
--set images.dashboard.tag=<tag>
```

The deploy workflow resolves the same repository prefix and uses the requested `image_tag`.

## Deployment workflow (`deploy.yml`)

`deploy.yml` is manual (`workflow_dispatch`) and requires the protected `azure-test` GitHub environment. It **does not** create or modify Azure infrastructure. The cluster must already exist from an explicitly approved Terraform + Ansible session (or another approved cluster), and have a StorageClass/provisioner or explicit storage decision, plus a network path from the runner to the Kubernetes API.

### GitHub environment setup

Create an environment named `azure-test` in repository settings and configure:

- Required reviewers for deployment approval.
- Secrets:
  - `KUBECONFIG_B64` (required): base64-encoded kubeconfig for the target cluster, e.g. `base64 -w0 ~/.kube/cloudcrate.yaml`.
  - `CLOUDRATE_OPERATOR_KEY_HASH` (required): output of `./scripts/hash-operator-key.sh`.
  - `CLOUDRATE_POSTGRES_PASSWORD` (required when `postgres_enabled=true`): password for the in-chart PostgreSQL StatefulSet.
  - `CLOUDRATE_POSTGRES_CONNECTION_STRING` (optional, required when `postgres_enabled=false`): full Npgsql connection string for an external database.
  - `GHCR_PULL_USERNAME` / `GHCR_PULL_TOKEN` (optional): used to create a `ghcr-pull` image pull Secret when the GHCR packages are private. If the packages are public, omit these.
- No Azure credentials are required or used by this workflow.

### Inputs

| Input | Default | Notes |
|---|---|---|
| `runner` | `ubuntu-latest` | Choose `self-hosted` when the cluster API's admin CIDR does not permit GitHub-hosted runner egress |
| `image_tag` | `latest` | Use a `sha-*` tag for reproducible deployments or a release tag |
| `namespace` | `cloudcrate` | One CloudCrate release per namespace |
| `release` | `cloudcrate` | Helm release name |
| `dashboard_host` | required | e.g. `cloudcrate.<vm-public-ip>.nip.io` |
| `environment_base_domain` | required | e.g. `<vm-public-ip>.nip.io` |
| `environment_scheme` | `http` | `http` or `https` |
| `environment_port` | `80` | Public ingress port for generated environment URLs |
| `catalog_image_registry` | `ghcr.io/<owner>` | Registry prefix for catalog workload images |
| `postgres_enabled` | `true` | Set `false` for an external database and provide its connection-string Secret |
| `install_ingress` | `true` | Installs/upgrades ingress-nginx with `kubernetes/ingress-nginx/values-kubeadm.yaml` |

### What the workflow does

1. Checks out the repository and installs Helm v3.22.2 and kubectl v1.34.0.
2. Decodes `KUBECONFIG_B64` into a temporary `0600` kubeconfig and verifies cluster access (`kubectl get nodes`).
3. Creates/updates the `cloudcrate` namespace and an existing Secret with `ConnectionStrings__Postgres`, `CloudCrate__Auth__OperatorKeyHash` and, for the in-chart database, `POSTGRES_PASSWORD`.
4. Optionally creates the `ghcr-pull` docker-registry Secret from `GHCR_PULL_*` secrets.
5. Optionally installs/upgrades `ingress-nginx` chart `4.15.1` with the kubeadm hostNetwork values.
6. Runs `helm upgrade --install` for `helm/cloudcrate` with the existing Secret, GHCR image repositories/tag, build commit/time and the provided domain/ingress settings, waiting up to 10 minutes.
7. Prints deployment resources and waits for API, worker and dashboard rollouts.

The workflow never runs `terraform`, Azure CLI provisioning or `kubectl` against arbitrary namespaces other than the configured release namespace and `ingress-nginx`.

### Network requirement

The Terraform NSG restricts SSH (22) and the Kubernetes API (6443) to administrator CIDRs, while GitHub-hosted runner IPs are ephemeral. To use the workflow:

- Prefer a **self-hosted runner** with network access to the API server and select `runner: self-hosted`, or
- Temporarily allow a specific approved runner egress address in the NSG for the session (admin CIDR changes are explicit and reverted as part of teardown).

The workflow's GitHub-hosted option is simplest when the cluster API is reachable from the runner; otherwise use manual deployment from an administrator workstation as documented in [kubernetes.md](kubernetes.md).

### Rollback and redeploy

- Redeploy: dispatch `deploy.yml` with an older `sha-*` or release `image_tag`.
- Helm rollback: use the Helm release history from an approved cluster/admin workstation (`helm -n cloudcrate history cloudcrate`, then `helm -n cloudcrate rollback cloudcrate <revision> --wait`). The workflow does not run arbitrary rollback revisions.
- Package visibility: make GHCR packages public for simplest cluster pulls, or provide `GHCR_PULL_USERNAME`/`GHCR_PULL_TOKEN` so the workflow creates the pull Secret.

## Local and offline validation

```bash
./scripts/verify-ci.sh
./scripts/verify-helm.sh
./scripts/verify-security.sh
```

`verify-ci.sh` parses all workflow YAML, checks triggers, permissions, required jobs/steps and policies (no `pull_request_target`, no implicit writes, no Terraform/Azure provisioning in CI, manual-only protected deployment, full-SHA action pinning), extracts embedded shell blocks and runs `bash -n` on them. `verify-security.sh` checks supply-chain pinning, repository secret hygiene, container/nginx/API hardening, Helm controls, Terraform NSG restrictions, Ansible checksum pinning and private-key material.

Equivalent local commands for each CI job:

```bash
./scripts/test-backend.sh
(cd frontend/cloudcrate-dashboard && npm ci && npm test -- --watch=false && npm run build)
./scripts/verify-helm.sh
(cd terraform && terraform fmt -recursive -check && terraform init -backend=false -input=false && terraform validate && terraform test)
(cd ansible && ansible-playbook -i inventory.example.ini --syntax-check site.yml)
docker build -f docker/api.Dockerfile -t cloudcrate-api:ci .
docker build -f docker/worker.Dockerfile -t cloudcrate-worker:ci .
docker build -f frontend/cloudcrate-dashboard/Dockerfile -t cloudcrate-dashboard:ci frontend/cloudcrate-dashboard
./scripts/build-sample-app.sh
```

## Security notes and limitations

- All external actions are pinned to full 40-character commit SHAs (with version comments); `verify-ci.sh` and `verify-security.sh` reject unpinned actions. Update pins deliberately when upgrading an action.
- Pull requests receive no repository secrets and the publish workflow runs on pushes to `main`/tags or manual dispatch, not pull requests. The deploy workflow requires the protected `azure-test` environment.
- GHCR image publishing does not sign images or scan vulnerabilities yet; signing/SBOM/scanning remains deferred (see [security-review.md](security-review.md)).
- The deploy workflow requires images to exist (publish workflow first) and the cluster to have a usable StorageClass; it does not install a storage provisioner or Terraform.
- Sample-app versions are published by the separate `publish-sample-app` job using catalog version tags `1.0.0` and `1.1.0`; a local Kind cluster should load the same images with `kind load docker-image` if it cannot pull from GHCR. The deploy workflow defaults `catalog_image_registry` to `ghcr.io/<owner>` so registry-backed deployments use the published images.
- No automatic deployment occurs on push; deployments are intentionally manual and approval-gated because Azure test infrastructure is short-lived.
