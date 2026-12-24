# CloudCrate

CloudCrate is a self-service portal for creating short-lived application environments on Kubernetes. Pick an app and version from the catalog, and CloudCrate creates an isolated namespace with the resources needed to run it. From the dashboard you can inspect pods and logs, open the app, restart or redeploy it, and delete it when you are done. Expired environments are cleaned up in the background.

![CloudCrate dashboard](docs/screenshots/dashboard.png)

| Catalog | Ready environment |
| --- | --- |
| ![Application catalog](docs/screenshots/catalog.png) | ![Environment detail](docs/screenshots/environment-ready.png) |

## Features

- Curated application catalog with multiple versions (`sample-app` `1.0.0` and `1.1.0`)
- Dedicated namespace per environment with restricted Pod Security, resource quota, limit range and NetworkPolicy
- Asynchronous lifecycle operations for create, restart, redeploy and delete
- Live Kubernetes status, pod details, services, events and bounded container logs
- Automatic expiration, reconciliation and cleanup with retry/lease handling
- Activity history backed by PostgreSQL
- Single-operator cookie authentication with per-IP login rate limiting
- Local development with Docker Compose and disposable Kind clusters
- Helm chart for in-cluster deployment
- Terraform and Ansible definitions for a temporary single-node Azure cluster
- GitHub Actions for CI, GHCR image publishing, manual OIDC Azure provisioning with Ansible and automatic deployment once the cluster is provisioned

## Why this exists

Preview and test environments usually end up as a pile of hand-edited namespaces, copied manifests and deployments nobody remembers to remove. CloudCrate turns that into an explicit workflow. The catalog defines what can be deployed, each environment gets its own isolated resources and URL, and every action goes through the same queue and ownership checks.

## Architecture

CloudCrate keeps a simple boundary between reading and writing the cluster. The API handles authentication, validation, database queries and read-only Kubernetes lookups. It never changes cluster resources. Lifecycle requests are stored as operations in PostgreSQL and return `202 Accepted`. A separate worker claims those operations with row-level locking and leases, provisions or deletes the Kubernetes resources, and updates the environment state.

```mermaid
flowchart LR
    browser(["Operator browser"])

    subgraph dev["Local machine"]
        subgraph compose["Docker Compose"]
            dashboard["Dashboard<br/>Angular served by nginx<br/>localhost:8080"]
            api["API<br/>ASP.NET Core<br/>localhost:5000"]
            worker["Worker<br/>background operations"]
            db[("PostgreSQL 17")]
            dashboard -->|"/api proxy"| api
            api --> db
            worker --> db
        end

        subgraph kind["Kind cluster: cloudcrate-dev (optional)"]
            kubeapi["Kubernetes API"]
            ingress["ingress-nginx<br/>NodePort 30080"]
            workloads["Environment namespaces<br/>sample-app Deployments, Services, Ingresses"]
            helm["Optional Helm release<br/>cloudcrate namespace"]
            ingress --> workloads
            ingress --> helm
        end
    end

    browser --> dashboard
    browser -->|"*.127.0.0.1.nip.io:30080"| ingress
    api -.->|"read-only queries"| kubeapi
    worker -->|"create, update, delete"| kubeapi
    kubeapi --> ingress
```

With `compose.yaml` alone, the API and worker do not need a Kubernetes cluster. `scripts/kind-up.sh` and `compose.kind.yaml` add a disposable Kind cluster for local integration testing. The Helm chart can also run the full platform inside Kind or another cluster; in that setup the API, worker, dashboard and PostgreSQL all run in the `cloudcrate` namespace while environment workloads land in their own namespaces.

### Environment lifecycle

1. `POST /api/environments` validates the request and writes an environment plus a provisioning operation.
2. The worker claims the operation and creates a namespace named `cc-<name>-<suffix>` with CloudCrate ownership labels, restricted Pod Security labels, quota, limit range and NetworkPolicy.
3. Inside that namespace it creates the application Deployment, Service, ConfigMap and Ingress.
4. Readiness polling waits for the expected image and a ready pod before marking the environment `Ready`.
5. Expiration and reconciliation loops remove stale environments and correct drift. Deletion verifies ownership labels before removing the namespace.

The API has a read-only ClusterRole. The worker has the write permissions and still checks ownership labels in its Kubernetes client before changing or deleting anything.

## Azure test deployment

The Azure test path provisions a single-node cluster on one Ubuntu 24.04 VM. Terraform creates the infrastructure only. Ansible installs containerd, Kubernetes `v1.34.0`, kubeadm and Calico. `ingress-nginx` runs with `hostNetwork`, and the CloudCrate Helm chart deploys the platform into the `cloudcrate` namespace. The NSG allows HTTP and HTTPS publicly, while SSH and the Kubernetes API are limited to the configured administrator CIDRs.

```mermaid
flowchart TB
    browser(["Operator browser"])

    subgraph azure["Azure subscription"]
        subgraph rg["Resource group: cloudcrate-rg"]
            pip["Static Standard public IP"]
            subgraph vnet["VNet 10.10.0.0/16"]
                subgraph subnet["Subnet 10.10.1.0/24"]
                    nsg["NSG<br/>80 and 443 from internet<br/>22 and 6443 from admin CIDRs"]
                    subgraph vm["Ubuntu 24.04 VM: Standard_D2s_v4<br/>containerd, kubeadm v1.34.0, Calico v3.33.1"]
                        ingress["ingress-nginx<br/>hostNetwork :80 and :443"]
                        subgraph k8s["Single-node Kubernetes"]
                            platform["CloudCrate Helm release<br/>namespace cloudcrate<br/>api, worker, dashboard, PostgreSQL"]
                            envs["Environment namespaces<br/>sample-app workloads"]
                        end
                    end
                end
            end
        end
    end

    tf["Terraform<br/>creates infrastructure only"] -.-> rg
    ansible["Ansible<br/>configures the cluster"] -.-> vm
    ghcr["GHCR<br/>container images"] -.-> k8s
    browser -->|"HTTP/HTTPS"| pip
    pip --> nsg
    nsg --> ingress
    ingress -->|"dashboard host"| platform
    ingress -->|"environment hosts"| envs
```

This was used as a temporary test environment and torn down afterwards. It is intentionally simple: one control-plane node, no high availability, HTTP hosts based on `nip.io`, and no bundled TLS or monitoring stack. The Terraform state and variable files stay git-ignored.

## Quick start

You need Docker with Compose. Everything else, including .NET and Node, runs in containers.

```bash
docker compose up -d --build --wait
./scripts/smoke-local.sh
```

- Dashboard: `http://localhost:8080`
- API health: `http://localhost:5000/health`
- Development operator key: `cloudcrate-dev-key`

Useful commands:

```bash
docker compose logs -f
docker compose down
docker compose down -v   # also removes the local database and DataProtection volumes
```

If you need to override defaults, copy `.env.example` to `.env`. A custom PBKDF2 operator key hash should be quoted in `.env` because it contains `$` characters.

## Local Kind cluster

The Kind workflow runs environment workloads in a disposable cluster while the API and worker stay in Compose.

```bash
./scripts/kind-up.sh
./scripts/build-sample-app.sh ghcr.io/your-org
kind load docker-image --name cloudcrate-dev \
  ghcr.io/your-org/cloudcrate-sample-app:1.0.0 \
  ghcr.io/your-org/cloudcrate-sample-app:1.1.0

CLOUDRATE_ENVIRONMENT_DOMAIN=127.0.0.1.nip.io \
CLOUDRATE_ENVIRONMENT_PORT=30080 \
docker compose -f compose.yaml -f compose.kind.yaml up -d --build --wait
```

Sign in and check `/api/info`; the Kubernetes component should report `Available`. Created environments are reachable at `http://<namespace>.127.0.0.1.nip.io:30080`. Remove the cluster with `./scripts/kind-down.sh` when finished.

To install CloudCrate itself into a Kind cluster with Helm, see [docs/kubernetes.md](docs/kubernetes.md).

## Tests and checks

```bash
./scripts/test-backend.sh
./scripts/node.sh npm test -- --watch=false
./scripts/node.sh npm run build
./scripts/verify-ci.sh
./scripts/verify-helm.sh
./scripts/verify-security.sh
```

`test-backend.sh` starts a disposable PostgreSQL 17 container and runs the unit and integration tests inside the pinned .NET 10 SDK image. The dashboard commands and builds use Node 22 through `scripts/node.sh`; no local .NET or Node installation is required.

## Provisioning Azure and enabling automatic deployment

Do not provision cloud resources unless you actually intend to use them. The Terraform configuration requires `location`, `vm_size`, an SSH public key and administrator CIDRs, with no default region or SKU. Only HTTP and HTTPS are public; SSH and port 6443 are restricted to the administrator CIDRs.

Provisioning is manual and approval-gated. The `Provision Azure cluster` workflow (`.github/workflows/azure-provision.yml`) is only started with `workflow_dispatch` under the protected `azure-provision` environment. It uses GitHub OIDC for short-lived Azure credentials, applies Terraform with remote state, then automatically runs the Ansible playbook and verifies the node. There is no Azure client secret, no push trigger and no destroy workflow. CI and the deployment workflow never create or modify Azure resources.

One-time prerequisites:

1. Create an Azure Storage account/container for Terraform remote state and grant the OIDC identity access to the state container.
2. Create an Azure app registration with a federated credential for this repository using **GitHub Actions environment** `azure-provision` (subject `repo:umar-shaikh/cloudcrate:environment:azure-provision`). Grant it permission to create the resource group and VM resources in the intended subscription (for example, tightly scoped Contributor or a custom role).
3. In the `azure-provision` GitHub environment, set secrets `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` and `AZURE_SSH_PRIVATE_KEY` (an unencrypted OpenSSH private key; its public key is derived automatically). Set state variables `TF_STATE_RESOURCE_GROUP`, `TF_STATE_STORAGE_ACCOUNT`, `TF_STATE_CONTAINER` and optional `TF_STATE_KEY` (default `cloudcrate.tfstate`) on that environment or at repository scope. Set optional `CLOUDRATE_PROVISION_RUNNER` (default `ubuntu-latest`) as a repository variable so `runs-on` can read it. Keep required reviewers on the environment for approval gating.

Then provision:

1. Dispatch `Provision Azure cluster` with required `location`, `vm_size` and `admin_source_address_prefixes` inputs plus optional `name_prefix` and `admin_username`. Confirm availability and current cost first; there are no default region or SKU values.
2. The workflow adds its runner egress `/32` to the SSH/Kubernetes API allow list for the session, writes the temporary SSH key/inventory with `0600` permissions, runs `terraform plan`/`apply`, then runs `ansible-playbook site.yml`, fetches the admin kubeconfig to verify `kubectl get nodes`, and discards the temporary copies when the job ends.
3. Copy `/home/<admin-username>/.kube/config` from the VM to your workstation and configure the `azure-test` GitHub environment secrets: `KUBECONFIG_B64`, `CLOUDRATE_OPERATOR_KEY_HASH` and `CLOUDRATE_POSTGRES_PASSWORD` (or `CLOUDRATE_POSTGRES_CONNECTION_STRING` when using an external database). Add `GHCR_PULL_USERNAME` and `GHCR_PULL_TOKEN` if the GHCR packages are private. Confirm the cluster has a StorageClass/provisioner; `ingress-nginx` and the CloudCrate release are installed by the deployment workflow or manually.
4. Configure repository variables:
   - Required: `CLOUDRATE_DASHBOARD_HOST=cloudcrate.<public-ip>.nip.io`, `CLOUDRATE_ENVIRONMENT_BASE_DOMAIN=<public-ip>.nip.io`.
   - Automatic deployment: `CLOUDRATE_AUTO_DEPLOY_ENABLED=true`.
   - Runner: `CLOUDRATE_DEPLOY_RUNNER=self-hosted` by default. The runner needs network access to the Kubernetes API; this works best with a self-hosted runner on the cluster VM or another machine that can reach port 6443. A provisioning runner's ephemeral egress address is not a substitute for a reachable deployment runner.
   - Optional: `CLOUDRATE_NAMESPACE`, `CLOUDRATE_RELEASE`, `CLOUDRATE_ENVIRONMENT_SCHEME`, `CLOUDRATE_ENVIRONMENT_PORT`, `CLOUDRATE_CATALOG_IMAGE_REGISTRY`.
5. For unattended deployments, make sure the `azure-test` environment has no required reviewers. Keeping reviewers turns automatic runs into approval-gated runs.

After that, a push to `main` runs CI, publishes images tagged `sha-<short-commit>`, and deploys that exact image tag to the existing cluster. If `CLOUDRATE_AUTO_DEPLOY_ENABLED` is unset or `false`, the deploy job is skipped. The same deployment can still be started manually with `workflow_dispatch`.

When finished, delete the resource group with an approved Terraform destroy or Azure CLI teardown, verify nothing remains, and remove the remote state blob when the deployment is permanently finished. Local Terraform/Ansible commands remain available as a fallback in [docs/terraform.md](docs/terraform.md) and [docs/cluster.md](docs/cluster.md).

Full steps and safety checks are in [docs/terraform.md](docs/terraform.md), [docs/cluster.md](docs/cluster.md), [docs/kubernetes.md](docs/kubernetes.md), and [docs/azure.md](docs/azure.md).

## CI and automatic deployment

The repository keeps four GitHub Actions workflows:

- **CI** (`.github/workflows/ci.yml`) runs on pushes to `main`, pull requests and manual dispatch. It runs backend tests, dashboard tests/build/formatting, Helm/workflow/security checks, offline Terraform validation, Ansible syntax checking and image build checks without pushing. On a push to `main`, it then calls the image publishing workflow and, when `CLOUDRATE_AUTO_DEPLOY_ENABLED` is `true`, the deployment workflow.
- **Publish images** (`.github/workflows/publish-images.yml`) builds `linux/amd64` images and pushes them to GHCR. It is called by CI after all checks pass on `main`, and still supports version tag pushes and manual dispatch. This includes `cloudcrate-api`, `cloudcrate-worker`, `cloudcrate-dashboard` and the versioned `cloudcrate-sample-app` images.
- **Provision Azure cluster** (`.github/workflows/azure-provision.yml`) is manual-only under the protected `azure-provision` environment. It authenticates to Azure with GitHub OIDC, applies Terraform using remote state, then automatically runs the Ansible kubeadm playbook and verifies the node. It has no push trigger and does not destroy infrastructure.
- **Deploy to existing cluster** (`.github/workflows/deploy.yml`) is called automatically after image publishing on `main` when automatic deployment is enabled, and can also be run manually with `workflow_dispatch`. It uses the `azure-test` environment, installs/upgrades `ingress-nginx` and deploys the Helm chart to an already-provisioned cluster. It never creates Azure resources, runs Terraform or uses Azure credentials.

Image tag pushes publish versioned images but do not deploy automatically; automatic deployment only follows successful pushes to `main`. See [docs/ci-cd.md](docs/ci-cd.md) for variables, environment secrets, runner requirements and rollback details.

External actions are pinned to full commit SHAs, and the workflow policy is checked locally by `scripts/verify-ci.sh`.

## Project layout

```text
.
├── src/                         ASP.NET Core API, worker, application and infrastructure projects
├── tests/                       Unit and PostgreSQL integration tests
├── frontend/cloudcrate-dashboard/  Angular dashboard and nginx image
├── sample-app/                  Small .NET reference application used by the catalog
├── docker/                      API and worker Dockerfiles
├── database/                    Database placeholder directory
├── helm/cloudcrate/             Helm chart for in-cluster deployment
├── kubernetes/ingress-nginx/    ingress-nginx values for Kind and kubeadm
├── ansible/                     kubeadm cluster bootstrap role and playbook
├── terraform/                   Azure VM, network, NSG and public IP definitions
├── scripts/                     Local build, test, Kind and verification helpers
├── docs/                        Architecture, operations, security and decision notes
├── monitoring/                  Reserved for a future monitoring stack
├── compose.yaml                 Local PostgreSQL, API, worker and dashboard stack
├── compose.kind.yaml            Kind kubeconfig overlay for the API and worker
└── .github/workflows/           CI, image publishing, OIDC provisioning and automatic deployment
```

## Documentation

- [Architecture](docs/architecture.md)
- [API reference](docs/api.md)
- [Local and Kubernetes deployment](docs/kubernetes.md)
- [Azure infrastructure](docs/azure.md) and [Terraform guide](docs/terraform.md)
- [Cluster setup with Ansible](docs/cluster.md)
- [CI/CD](docs/ci-cd.md)
- [Operations runbook](docs/runbook.md)
- [Security controls](docs/security.md) and [security review](docs/security-review.md)
- [Design decisions](docs/decisions.md)
- [Cost and teardown notes](docs/cost.md)

## Known limitations

- The Azure topology is a single-node test environment, not a highly available production deployment.
- TLS and cert-manager are not bundled. The examples use HTTP and `nip.io` hostnames.
- Prometheus and Grafana are deferred. Health endpoints, Kubernetes probes, logs, `/api/info` and the activity log provide the current observability.
- The Helm chart defaults contain a development operator key and password. Supply an existing Secret for any shared cluster.
- Automatic deployment requires a provisioned Azure cluster that stays running, plus `CLOUDRATE_AUTO_DEPLOY_ENABLED=true`. Provisioning is manual-only through the protected OIDC workflow; teardown remains a separate explicit operation.
