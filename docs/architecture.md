# Architecture

> CloudCrate has been validated locally with Docker Compose and Kind, and deployed to a temporary single-node Azure kubeadm cluster that was destroyed after testing. Nothing is currently deployed in Azure. See the [README](../README.md) for the local and Azure architecture diagrams.

## Components

| Component | Responsibility |
|---|---|
| Angular dashboard | Operator UI; served by nginx-unprivileged, proxies `/api` |
| `CloudCrate.Api` | REST API, validation, auth, read-only live Kubernetes queries, health/info |
| `CloudCrate.Worker` | Operation queue, provisioning, readiness tracking, reconciliation, expiry and cleanup |
| `CloudCrate.Application` | Use cases, desired-spec planning, expiry policy, contracts |
| `CloudCrate.Domain` | Entities, state transitions, error categories |
| `CloudCrate.Infrastructure` | EF Core/PostgreSQL, migrations, seeding, Kubernetes gateway, ownership checks |
| PostgreSQL | Environment metadata, catalog, operations, activity history |
| Kubernetes | Per-environment namespaces and workload resources |
| ingress-nginx | Host-based routing to environments and the dashboard |

## Key rules

- The API never mutates Kubernetes. It records requests and enqueues `ProvisioningOperation` rows.
- The worker owns all Kubernetes mutations and claims operations with database locking and leases.
- Every environment namespace is labelled `app.kubernetes.io/managed-by=cloudcrate` and `cloudcrate.io/environment-id=<id>`.
- Cleanup verifies namespace ownership before deletion and is idempotent.
- The database must not remain `Ready` when Kubernetes resources are unhealthy or missing; the reconciler corrects this.
- Long-running work returns `202 Accepted` with a reference to the operation.

## Frontend

- Angular 22 standalone application with lazy-loaded feature routes and signals for local view state.
- Routes: `/login` (guest guard), then authenticated shell routes `/dashboard`, `/environments`, `/environments/new`, `/environments/:id`, `/catalog`, `/activity`, `/system` and a wildcard not-found page.
- A functional HTTP interceptor sends `withCredentials` so the HttpOnly session cookie is included, and redirects to `/login` with the current URL on unexpected 401 responses. The login and session-probe calls handle 401 themselves.
- The UI renders only API results: database-backed summaries and activity, live Kubernetes reads with graceful `clusterReachable: false` warnings, and the active worker operation shown on environment detail.
- Lifecycle actions show the asynchronous worker model explicitly: create, restart, redeploy and delete are queued and followed by polling; errors are surfaced from ProblemDetails detail text.
- Styling is a custom token-based CSS design system with inline SVG icons, responsive navigation and no external UI/icon dependencies. The dev server proxies `/api` to the local API; production serving uses the unprivileged nginx image (UID 101) with SPA fallback, `/api` proxying, gzip, cache headers and CSP/security headers.

## Local Docker topology

- `compose.yaml` runs PostgreSQL 17, the API, the worker and the dashboard on a private Compose network. API and dashboard ports bind to `127.0.0.1` only.
- PostgreSQL has a persistent named volume and healthcheck. The API waits for PostgreSQL, applies migrations/seeds the catalog and then becomes healthy; the worker waits for both PostgreSQL and the healthy API so startup migrations do not race. The dashboard waits for the healthy API.
- API and worker images are multi-stage .NET 10 builds that run as the non-root `app` user (UID 1654). The API image includes `curl` for its healthcheck and a named DataProtection key volume; the worker installs Kerberos libraries required by Npgsql without logging optional-library load errors.
- The dashboard image builds Angular with Node 22 and serves static assets from `nginxinc/nginx-unprivileged:1.29-alpine`. `/api/` is proxied to `http://api:8080` with the original host and forwarding headers.
- `compose.kind.yaml` is an opt-in overlay for the disposable Kind cluster created by `scripts/kind-up.sh`. Both backend services mount a container-specific kubeconfig read-only at `/run/kind-kubeconfig`; the plain stack leaves Kubernetes `NotConfigured`.
- Local defaults use `ASPNETCORE_ENVIRONMENT=Development` and a known development operator hash. Production configuration is supplied by the deployment environment instead of these defaults.

## Azure test topology

- Terraform creates one resource group, VNet/subnet, NSG, static Standard public IP, NIC and Ubuntu 24.04 LTS VM with SSH-key-only authentication. It does not install Kubernetes or CloudCrate.
- Region and VM SKU are required variables with no defaults. SSH (22) and the Kubernetes API (6443) are restricted to administrator CIDRs; HTTP (80) and HTTPS (443) are open for dashboard and environment ingress.
- Terraform state, plans and variable files remain git-ignored, and only public SSH keys are supplied. State is stored in an access-controlled `azurerm` remote backend for the manual provisioning workflow. The VM is single-node and short-lived, with teardown verification documented in [terraform.md](terraform.md).
- Ansible configures containerd, pinned kubelet/kubeadm/kubectl, the single control plane, admin kubeconfigs, Calico and verification over SSH; the provisioning workflow invokes it immediately after Terraform apply. The API server certificate includes the public IP, while SSH and port 6443 remain restricted by the NSG. The Helm chart and ingress-nginx values were used for the temporary Azure test deployment; the resource group was deleted afterward.

## Kubernetes cluster topology

- `ansible/site.yml` uses the `ansible/roles/kubeadm` role on one Ubuntu 24.04 control-plane node. It disables swap, loads kernel modules/sysctls, installs `containerd.io` with systemd cgroups, and installs held `v1.34.0` packages from `pkgs.k8s.io`.
- `kubeadm init` uses the `v1beta4` API with private-IP advertisement, public-IP certificate SAN, pod subnet `10.244.0.0/16`, service subnet `10.96.0.0/16` and systemd kubelet cgroups.
- Calico `v3.33.1` (checksum-pinned manifest) provides pod networking and NetworkPolicy enforcement. The single-node control-plane taint is removed so workloads can schedule.
- Role verification waits for Calico, node `Ready` and CoreDNS, then confirms the node is Ready and untainted. Kubeconfigs are written with `0600` permissions for root and the configured admin user.

## Kubernetes deployment topology

- `helm/cloudcrate/` renders one release per namespace: API, worker and nginx dashboard Deployments, optional PostgreSQL 17 StatefulSet, fixed-name Services (`api`, `dashboard`, `postgres`), ConfigMap, Secret (or externally managed Secret), DataProtection/PostgreSQL PVCs and a host-based Ingress.
- Separate ServiceAccounts and ClusterRoles split permissions: `cloudcrate-api` is read-only for namespaces, pods, logs, services, events, deployments and ingresses; `cloudcrate-worker` can create/update/delete namespaces and apply workload resources. The worker's Kubernetes client still enforces ownership labels before mutation/deletion.
- API, worker and dashboard run non-root with read-only root filesystems and dropped capabilities; PostgreSQL runs as UID/GID 70. API/worker database-wait init containers avoid crash loops while PostgreSQL initializes, and probes cover `/health`, `/ready`, dashboard `/health` and `pg_isready`.
- Dashboard Service is named `dashboard` and API Service `api` on port 8080 so the production nginx `/api/` proxy and environment URL generation work unchanged. Ingress uses host-based routing with nip.io domains for local and single-IP deployments.
- `kubernetes/ingress-nginx/values-kind.yaml` uses NodePort 30080 with admission webhooks disabled; `values-kubeadm.yaml` uses hostNetwork 80/443. PostgreSQL and DataProtection persistence require a default StorageClass or explicit claims.

## CI/CD topology

- GitHub Actions CI (`ci.yml`) validates backend unit/PostgreSQL integration tests, frontend tests/build/formatting, Helm rendering and workflow policy, offline Terraform validation/tests, Ansible syntax and Buildx image builds without pushing.
- Image publishing (`publish-images.yml`) is called by CI after all `main` checks pass, and also runs on `v*.*.*` tags or manual dispatch. It pushes API, worker and dashboard images to GHCR using branch/tag/SHA/`latest` tags and `linux/amd64` builds with `GITHUB_TOKEN` package permission.
- Deployment (`deploy.yml`) is called by CI after image publishing on `main` when repository variable `CLOUDRATE_AUTO_DEPLOY_ENABLED=true`, and remains available through manual `workflow_dispatch` under the protected `azure-test` environment. It resolves the `sha-<short>` image tag and deployment settings from inputs or repository variables, decodes a kubeconfig Secret, creates/updates the namespace and application Secret, optionally installs ingress-nginx and runs `helm upgrade --install` against an existing cluster. It contains no Terraform or Azure provisioning steps.
- Azure provisioning (`azure-provision.yml`) is manual-only under the protected `azure-provision` environment: GitHub OIDC supplies short-lived Azure credentials, Terraform applies against a remote state backend, and Ansible runs automatically afterwards to configure kubeadm and verify the node. There is no push-triggered provisioning or destroy workflow; teardown remains an explicit separate operation. Automatic push deployment is disabled unless `CLOUDRATE_AUTO_DEPLOY_ENABLED=true` and requires a reachable runner (self-hosted by default), environment secrets and repository configuration.

## Security hardening

- External GitHub Actions are pinned to full commit SHAs and enforced by `scripts/verify-ci.sh` and `scripts/verify-security.sh`; the security script also checks secret hygiene, container/nginx/API controls, Helm controls, Terraform NSG restrictions and Ansible checksum pinning.
- Login rate limiting is partitioned per client IP using bounded forwarded-header processing (`ForwardLimit = 1`); the API remains internal behind nginx/ClusterIP. Cookie `SecurePolicy` is configurable (`SameAsRequest`/`Always`/`None`) for TLS deployments.
- Environment NetworkPolicy ingress remains namespace-wide as a documented accepted risk because kubeadm ingress-nginx uses `hostNetwork`; monitoring/`/metrics` is deferred. See [security-review.md](security-review.md).

## Worker processing

- Operations are claimed using PostgreSQL `FOR UPDATE SKIP LOCKED`; each claim sets a lease and attempt count, and stale leases are reclaimed after the configured lease duration.
- Readiness and deletion polling renews leases and uses bounded timeouts. Retryable failures are rescheduled with exponential backoff; terminal failures update the environment and activity log atomically with operation completion.
- Expiration and reconciliation run as independent hosted loops in the same worker process, with database initialization at startup. Multiple worker instances are safe because claims use row-level locking and environment transitions use the `xmin` concurrency token.
- The worker's Kubernetes gateway classifies network and transient HTTP failures as retryable (`KubernetesApiUnavailable`) and preserves ownership failures as non-retryable.

## Diagrams

The local Compose/Kind and Azure Terraform/Ansible/Helm diagrams are in the [README](../README.md#architecture).

See [decisions.md](decisions.md) for rationale and [roadmap.md](roadmap.md) for delivery history.
