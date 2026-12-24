# CI/CD (GitHub Actions)

> Status: workflows are implemented and locally validated with `./scripts/verify-ci.sh` and `./scripts/verify-security.sh`. Pushes to `main` run CI, publish images and deploy automatically when `CLOUDRATE_AUTO_DEPLOY_ENABLED=true`. Manual deployment dispatch remains available. Azure provisioning is only available through the manual, protected `Provision Azure cluster` workflow using GitHub OIDC; CI and deployment workflows never provision Azure infrastructure.

## Workflows

| Workflow | File | Trigger | Purpose |
|---|---|---|---|
| CI | `.github/workflows/ci.yml` | Push to `main`, pull requests, manual dispatch | Backend tests, frontend tests/build/formatting, Helm/workflow checks, offline Terraform/Ansible validation, image build checks; on `main` calls image publishing and gated deployment |
| Publish images | `.github/workflows/publish-images.yml` | Called by CI after `main` checks pass, `v*.*.*` tag pushes, manual dispatch | Build and push platform images and versioned sample-app images to GitHub Container Registry (GHCR) |
| Provision Azure cluster | `.github/workflows/azure-provision.yml` | Manual `workflow_dispatch` only under the protected `azure-provision` environment | GitHub OIDC Terraform plan/apply with remote state, automatic Ansible kubeadm configuration and node verification |
| Deploy to existing cluster | `.github/workflows/deploy.yml` | Called after image publishing on `main` (when `CLOUDRATE_AUTO_DEPLOY_ENABLED=true`) or manual dispatch | Install/upgrade ingress-nginx and deploy the Helm chart to an already-provisioned cluster |

All workflows declare explicit least-privilege top-level permissions and use concurrency controls. On pushes to `main` the chain is CI -> publish images -> deploy, so publishing happens only after all CI jobs pass, and deployment only after publishing succeeds. Image tag pushes still publish versioned images directly but never trigger automatic deployment. The deploy job is skipped unless `CLOUDRATE_AUTO_DEPLOY_ENABLED` is set to `true`, which keeps pushes safe while Azure is not provisioned. Provisioning has no push trigger, requires the `azure-provision` environment and `id-token: write`, uses GitHub OIDC instead of a stored Azure client secret, and is serialized to one run at a time. There is no destroy workflow or credential-bearing scheduled deployment.

## CI pipeline (`ci.yml`)

- **Backend:** runs `./scripts/test-backend.sh`, which starts a disposable PostgreSQL 17 container and runs unit and integration tests in the pinned .NET 10 SDK container.
- **Frontend:** uses Node from `.nvmrc` with npm caching, runs `npm ci`, `npm test -- --watch=false`, `npm run build` and Prettier checks from `frontend/cloudcrate-dashboard`.
- **Helm and workflows:** installs PyYAML and Helm v3.22.2, runs `./scripts/verify-ci.sh`, `./scripts/verify-helm.sh` (`helm lint --strict` plus variant render assertions) and `./scripts/verify-security.sh` (offline security control checks).
- **Infrastructure:** Terraform 1.17.2 runs `fmt -recursive -check`, `init -backend=false -input=false`, `validate` and offline mock-provider `test`; no Azure login or state backend is used.
- **Ansible:** installs `ansible-core==2.20.1` and runs `ansible-playbook -i inventory.example.ini --syntax-check site.yml` in `ansible/`; no VM is contacted.
- **Container images:** builds `docker/api.Dockerfile`, `docker/worker.Dockerfile`, the dashboard Dockerfile and `sample-app/Dockerfile` with Buildx without pushing, using GitHub Actions cache.

Concurrency cancels superseded CI runs on the same ref.

## Image publishing (`publish-images.yml`)

The workflow is called by CI after all `main` checks pass. It also runs directly on `v*.*.*` tags or manual dispatch. It builds `linux/amd64` images and pushes them to:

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

## Provisioning workflow (`azure-provision.yml`)

`azure-provision.yml` is manual-only (`workflow_dispatch`) and protected by the `azure-provision` GitHub environment. It is the only workflow allowed to run Terraform `apply` against Azure. It has `contents: read` and `id-token: write` permissions, does not use an Azure client secret or Azure login action, and runs at most one provisioning job at a time (`concurrency.group: azure-provision`). It never runs on push or pull requests and does not destroy infrastructure.

### One-time Azure and GitHub setup

1. Create an Azure Storage account and container for Terraform remote state, separate from the short-lived application resource group. Grant the OIDC service principal `Storage Blob Data Contributor` on that state container/account.
2. Create an Azure app registration and grant its service principal permission to create the CloudCrate resource group/network/VM (for example, tightly scoped Contributor or a custom role). Add a federated credential with **Entity type: Environment**, **Environment: `azure-provision`** (subject `repo:umar-shaikh/cloudcrate:environment:azure-provision`). If the repository or environment name changes, update the federated credential subject.
3. Configure the `azure-provision` environment:
   - Secrets: `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `AZURE_SSH_PRIVATE_KEY` (raw unencrypted OpenSSH private key; the workflow derives the public key automatically).
   - Environment or repository variables: `TF_STATE_RESOURCE_GROUP`, `TF_STATE_STORAGE_ACCOUNT`, `TF_STATE_CONTAINER`, optional `TF_STATE_KEY` (default `cloudcrate.tfstate`). Set optional `CLOUDRATE_PROVISION_RUNNER` (default `ubuntu-latest`) as a repository variable so `runs-on` can read it.
   - Keep required reviewers on `azure-provision` for approval-gated provisioning. A self-hosted provisioning runner needs Bash, Python 3, `curl`, OpenSSH client tools (`ssh-keygen`, `ssh-keyscan`, `scp`) and disk for the downloaded tools.

### Inputs and behavior

| Input | Required | Default | Notes |
|---|---|---|---|
| `location` | yes | none | Azure region; confirm availability and current cost before dispatch |
| `vm_size` | yes | none | Azure `Standard_*` VM SKU; confirm availability and current cost before dispatch |
| `admin_source_address_prefixes` | yes | none | Comma-separated CIDRs allowed to reach SSH and port 6443 for the administrator |
| `name_prefix` | no | `cloudcrate` | Prefix for Azure resource names |
| `admin_username` | no | `cloudcrate` | SSH administrator user on the Ubuntu VM |

The job:

1. Checks out the repository, sets up Python, Terraform 1.17.2 and kubectl v1.34.0, and validates required secrets/variables.
2. Writes the temporary SSH private key with `0600` permissions, derives the public key and determines the runner's public IPv4 address. It appends `<runner-ip>/32` to `admin_source_address_prefixes` for the Terraform NSG so the runner can reach SSH/6443 during the run.
3. Runs `terraform fmt -recursive -check`, `terraform init -input=false` with remote `-backend-config` values (including `use_azuread_auth=true`), `terraform validate`, `terraform plan -out=...` and `terraform apply`.
4. Reads `public_ip_address` and `resource_group_name` outputs, installs `ansible-core==2.20.1`, scans the VM host key, and writes a temporary `0600` inventory and SSH key for the control-plane host.
5. Runs `ansible-playbook -i "$ANSIBLE_INVENTORY" site.yml` from `ansible/`, then copies `/home/<admin_username>/.kube/config` with `scp` into a `0600` temporary file and verifies `kubectl get nodes`.
6. Writes a secret-free job summary with resource group, public IP and next steps. Temporary SSH key, inventory, known-hosts and kubeconfig files are runner-local and cleaned up with the job workspace.

After provisioning, copy the kubeconfig to the `azure-test` environment secret `KUBECONFIG_B64` and configure the deployment variables/secrets described below. The provisioning runner's ephemeral egress address is not a durable deployment path: automatic deployment still needs a reachable runner (normally self-hosted) or a deliberate NSG/CIDR update. Terraform inputs, backend details, local CLI fallback and teardown are covered in [terraform.md](terraform.md).

## Deployment workflow (`deploy.yml`)

`deploy.yml` is callable from CI (`workflow_call`) and also supports manual `workflow_dispatch`. It uses the protected `azure-test` GitHub environment. On a push to `main`, CI calls it after image publishing succeeds only when repository variable `CLOUDRATE_AUTO_DEPLOY_ENABLED` is `true`. It **does not** create or modify Azure infrastructure. The cluster must already exist from an explicitly approved Terraform + Ansible session (or another approved cluster), and have a StorageClass/provisioner or explicit storage decision, plus a network path from the runner to the Kubernetes API.

### GitHub environment setup

Create an environment named `azure-test` in repository settings. Remove required reviewers when automatic push-to-deploy should run unattended; keeping reviewers makes automatic runs wait for approval. Configure:

- Secrets:
  - `KUBECONFIG_B64` (required): base64-encoded kubeconfig for the target cluster, e.g. `base64 -w0 ~/.kube/cloudcrate.yaml`.
  - `CLOUDRATE_OPERATOR_KEY_HASH` (required): output of `./scripts/hash-operator-key.sh`.
  - `CLOUDRATE_POSTGRES_PASSWORD` (required when `postgres_enabled=true`): password for the in-chart PostgreSQL StatefulSet.
  - `CLOUDRATE_POSTGRES_CONNECTION_STRING` (optional, required when `postgres_enabled=false`): full Npgsql connection string for an external database.
  - `GHCR_PULL_USERNAME` / `GHCR_PULL_TOKEN` (optional): used to create a `ghcr-pull` image pull Secret when the GHCR packages are private. If the packages are public, omit these.
- No Azure credentials are required or used by this workflow.

### Repository variables

Configure these under repository settings (or environment variables on `azure-test`; `CLOUDRATE_AUTO_DEPLOY_ENABLED` and `CLOUDRATE_DEPLOY_RUNNER` should be repository variables so the call job and runner selection can read them):

| Variable | Required | Default | Purpose |
|---|---|---|---|
| `CLOUDRATE_AUTO_DEPLOY_ENABLED` | for automatic CD | unset (`false`) | Must be `true` for a push to `main` to call the deploy workflow |
| `CLOUDRATE_DEPLOY_RUNNER` | no | `self-hosted` | Runner label with access to the Kubernetes API |
| `CLOUDRATE_DASHBOARD_HOST` | yes for automatic CD | none | Dashboard ingress host, e.g. `cloudcrate.<ip>.nip.io` |
| `CLOUDRATE_ENVIRONMENT_BASE_DOMAIN` | yes for automatic CD | none | Base domain for generated environment URLs |
| `CLOUDRATE_NAMESPACE` | no | `cloudcrate` | Helm namespace |
| `CLOUDRATE_RELEASE` | no | `cloudcrate` | Helm release name |
| `CLOUDRATE_ENVIRONMENT_SCHEME` | no | `http` | Scheme for generated environment URLs |
| `CLOUDRATE_ENVIRONMENT_PORT` | no | `80` | Public ingress port for generated environment URLs |
| `CLOUDRATE_CATALOG_IMAGE_REGISTRY` | no | `ghcr.io/<owner>` | Registry prefix for sample-app catalog images |

Automatic deployments use the commit image tag `sha-<short-sha>` from the triggering `main` push. Manual dispatch inputs override variables when supplied.

### Inputs

| Input | Default | Notes |
|---|---|---|
| `runner` | `ubuntu-latest` (manual); variable/default `self-hosted` (automatic) | Choose `self-hosted` when the cluster API's admin CIDR does not permit GitHub-hosted runner egress |
| `image_tag` | `sha-<commit>` | Manual input can select a branch, `sha-*`, or release tag; automatic uses the triggering commit SHA |
| `namespace` | `cloudcrate` | One CloudCrate release per namespace |
| `release` | `cloudcrate` | Helm release name |
| `dashboard_host` | `CLOUDRATE_DASHBOARD_HOST` variable | e.g. `cloudcrate.<vm-public-ip>.nip.io` |
| `environment_base_domain` | `CLOUDRATE_ENVIRONMENT_BASE_DOMAIN` variable | e.g. `<vm-public-ip>.nip.io` |
| `environment_scheme` | `http` | `http` or `https` |
| `environment_port` | `80` | Public ingress port for generated environment URLs |
| `catalog_image_registry` | `ghcr.io/<owner>` | Registry prefix for catalog workload images |
| `postgres_enabled` | `true` | Set `false` for an external database and provide its connection-string Secret |
| `install_ingress` | `true` | Installs/upgrades ingress-nginx with `kubernetes/ingress-nginx/values-kubeadm.yaml` |

### What the workflow does

1. Checks out the repository and installs Helm v3.22.2 and kubectl v1.34.0.
2. Resolves the image tag (`sha-<short-sha>` for automatic runs), dashboard/environment domains, scheme and port from inputs or repository variables.
3. Decodes `KUBECONFIG_B64` into a temporary `0600` kubeconfig and verifies cluster access (`kubectl get nodes`).
4. Creates/updates the `cloudcrate` namespace and an existing Secret with `ConnectionStrings__Postgres`, `CloudCrate__Auth__OperatorKeyHash` and, for the in-chart database, `POSTGRES_PASSWORD`.
5. Optionally creates the `ghcr-pull` docker-registry Secret from `GHCR_PULL_*` secrets.
6. Optionally installs/upgrades `ingress-nginx` chart `4.15.1` with the kubeadm hostNetwork values.
7. Runs `helm upgrade --install` for `helm/cloudcrate` with the existing Secret, GHCR image repositories/tag, build commit/time and the provided domain/ingress settings, waiting up to 10 minutes.
8. Prints deployment resources and waits for API, worker and dashboard rollouts.

The workflow never runs `terraform`, Azure CLI provisioning or `kubectl` against arbitrary namespaces other than the configured release namespace and `ingress-nginx`.

### Network requirement

The Terraform NSG restricts SSH (22) and the Kubernetes API (6443) to administrator CIDRs, while GitHub-hosted runner IPs are ephemeral. To use the workflow:

- Prefer a **self-hosted runner** with network access to the API server and select `runner: self-hosted`, or
- Temporarily allow a specific approved runner egress address in the NSG for the session (admin CIDR changes are explicit and reverted as part of teardown).

For automatic CD the recommended setup is a self-hosted runner on the cluster VM or another host with access to port 6443, selected through `CLOUDRATE_DEPLOY_RUNNER=self-hosted`. A GitHub-hosted runner only works when the API server is reachable from GitHub runner egress. Manual Helm deployment from an administrator workstation remains documented in [kubernetes.md](kubernetes.md).

### Rollback and redeploy

- Redeploy: push a new commit to `main` with automatic CD enabled, or dispatch `deploy.yml` with an older `sha-*` or release `image_tag`.
- Helm rollback: use the Helm release history from an approved cluster/admin workstation (`helm -n cloudcrate history cloudcrate`, then `helm -n cloudcrate rollback cloudcrate <revision> --wait`). The workflow does not run arbitrary rollback revisions.
- Package visibility: make GHCR packages public for simplest cluster pulls, or provide `GHCR_PULL_USERNAME`/`GHCR_PULL_TOKEN` so the workflow creates the pull Secret.

## Local and offline validation

```bash
./scripts/verify-ci.sh
./scripts/verify-helm.sh
./scripts/verify-security.sh
```

`verify-ci.sh` parses all workflow YAML, checks triggers, permissions, required jobs/steps and policies (no `pull_request_target`, no implicit writes, no Terraform/Azure provisioning in CI, CI -> publish -> gated deploy chain, protected `azure-test` deployment with `CLOUDRATE_AUTO_DEPLOY_ENABLED`, manual-only `azure-provision.yml` with GitHub OIDC and Terraform-before-Ansible ordering, full-SHA action pinning), extracts embedded shell blocks and runs `bash -n` on them. `verify-security.sh` checks supply-chain pinning, repository secret hygiene, container/nginx/API hardening, Helm controls, Terraform NSG restrictions, Ansible checksum pinning and private-key material.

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
- Pull requests receive no repository secrets. Publishing runs only after successful CI on `main`, on version tags or on manual dispatch, never on pull requests. The deploy workflow requires the protected `azure-test` environment and, for automatic runs, `CLOUDRATE_AUTO_DEPLOY_ENABLED=true`. Provisioning is manual-only under the protected `azure-provision` environment, uses a short-lived GitHub OIDC token (`id-token: write`) with no Azure client secret, and runs Terraform before Ansible.
- GHCR image publishing does not sign images or scan vulnerabilities yet; signing/SBOM/scanning remains deferred (see [security-review.md](security-review.md)).
- The deploy workflow requires images to exist (publish runs first in the CI chain) and the cluster to have a usable StorageClass; it does not install a storage provisioner or provision Azure.
- Sample-app versions are published by the separate `publish-sample-app` job using catalog version tags `1.0.0` and `1.1.0`; a local Kind cluster should load the same images with `kind load docker-image` if it cannot pull from GHCR. The deploy workflow defaults `catalog_image_registry` to `ghcr.io/<owner>` so registry-backed deployments use the published images.
- Automatic deployment on `main` requires a running, provisioned cluster and `CLOUDRATE_AUTO_DEPLOY_ENABLED=true`. If the cluster is removed or `KUBECONFIG_B64` is stale, automatic deployment fails until the manual provisioning workflow is run again. Keeping required reviewers on `azure-test` changes automatic runs into approval-gated runs.
