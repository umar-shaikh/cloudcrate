# Architecture Decision Log

Short ADRs for decisions that affect multiple phases. New decisions are appended.

## ADR-001: .NET 10 LTS instead of .NET 9

- **Date:** 2026-12-20
- **Status:** Accepted
- **Context:** The initial specification named .NET 9, which is out of support (STS ended May 2026).
- **Decision:** Target .NET 10 LTS (`net10.0`). Pin the SDK with `global.json` (10.0.405, `latestFeature`). Run `restore`, `build`, `test` and `publish` in pinned `mcr.microsoft.com/dotnet/sdk:10.0` Docker images and run in `mcr.microsoft.com/dotnet/aspnet:10.0`. No local .NET SDK is required.
- **Consequences:** Supported runtime; identical workflow; CI uses .NET 10 tooling.

## ADR-002: Kind for local Kubernetes integration testing

- **Date:** 2026-12-20
- **Status:** Accepted
- **Context:** WSL has limited memory (about 3.7 GiB observed); a local cluster must stay lightweight.
- **Decision:** Use a fresh disposable Kind cluster for local integration tests, with ingress-nginx on NodePort 30080. Do not run a monitoring stack alongside it. Delete the cluster when finished.
- **Consequences:** No fake Kubernetes adapter for acceptance testing; local cluster is created and torn down on demand.

## ADR-003: Defer Azure SKU and region selection

- **Date:** 2026-12-20
- **Status:** Accepted
- **Context:** Subscription capacity and pricing vary; the previous trial credit has expired.
- **Decision:** Terraform takes VM size and region as required variables without assumed defaults. Availability and cost are checked immediately before any provisioning, and only with explicit approval.
- **Consequences:** No stale SKU assumptions; provisioning always starts with a fresh cost/availability check.

## ADR-004: Short-lived Azure testing with immediate teardown

- **Date:** 2026-12-20
- **Status:** Accepted
- **Decision:** Azure is provisioned only after explicit approval, used for a bounded test session, and torn down immediately afterwards. Verify resource group deletion and check for leftover billable resources.
- **Consequences:** Cost exposure is minimized; no long-running personal demo environment is implied.

## ADR-005: `POST /api/environments` returns 202 with references

- **Date:** 2026-12-20
- **Status:** Accepted
- **Context:** Provisioning is asynchronous and performed by the worker.
- **Decision:** Respond `202 Accepted` with a `Location` header and a body containing `environment` and `operation` references (id, kind, status).
- **Consequences:** Clients poll the environment; the contract reflects the real asynchronous workflow.

## ADR-006: Defer Prometheus and Grafana

- **Date:** 2026-12-20
- **Status:** Accepted
- **Decision:** Build the `/metrics` endpoint and metric definitions with the core platform, but install Prometheus/Grafana only after the core works and VM resources are assessed.
- **Consequences:** Core acceptance does not depend on monitoring; monitoring remains optional and lightweight.

## ADR-007: Single operator credential authentication

- **Date:** 2026-12-20
- **Status:** Accepted
- **Context:** A reasonable initial authentication approach is required; OIDC is out of scope for this project.
- **Decision:** Use one operator credential (hashed at rest in configuration/Secret) exchanged for an HttpOnly, SameSite=Strict cookie session. Login endpoint is rate-limited.
- **Consequences:** No per-user identities or per-user authorization. This limitation is documented. OIDC is explicitly not planned.

## ADR-008: Worker is the sole Kubernetes writer

- **Date:** 2026-12-20
- **Status:** Accepted
- **Context:** API requests, expiration and retries can race if multiple components mutate Kubernetes.
- **Decision:** API enqueues operations; the worker performs every Kubernetes mutation. API performs read-only status/events/logs queries.
- **Consequences:** Single place for retries, leases, ownership checks and error categorization.

## ADR-009: Angular standalone dashboard with a custom design system

- **Date:** 2026-12-21
- **Status:** Accepted
- **Context:** The operator console needs to present real asynchronous environment state, live Kubernetes reads and audit activity without adding a heavy frontend dependency tree.
- **Decision:** Use Angular 22 standalone components, lazy feature routes, signals, typed `HttpClient` and functional guards/interceptor in a workspace under `frontend/cloudcrate-dashboard`. Use a custom CSS token design system and inline SVG icons instead of a third-party UI or icon library. Run Node 22 through the repository Docker wrapper and test with Vitest and jsdom.
- **Consequences:** The UI remains small and consistent with the server's 202/ProblemDetails contract; no local Node installation is required; production serving by unprivileged nginx and browser-level smoke testing are completed with the Phase 6 Docker workflow.

## ADR-010: Local Compose topology with an opt-in Kind overlay

- **Date:** 2026-12-21
- **Status:** Accepted
- **Context:** Local development needs reproducible non-root images, a working full-stack smoke path and optional live Kubernetes integration without making a cluster mandatory for every run.
- **Decision:** Provide a base `compose.yaml` for PostgreSQL, API, worker and the nginx dashboard, limited to loopback-published ports. Use multi-stage images with pinned .NET 10 and Node 22 build stages and non-root runtime users. Gate worker startup on API health because both apply database initialization, and persist API DataProtection keys in a named local volume. Keep Kubernetes credentials out of the base stack via an opt-in `compose.kind.yaml` overlay generated by `scripts/kind-up.sh`; provide `scripts/smoke-local.sh` as the repeatable acceptance check.
- **Consequences:** The base stack runs without a cluster and reports Kubernetes `NotConfigured`; Kind integration is one command away and remains disposable. The local defaults use a known development operator key and unencrypted DataProtection volume, so they are explicitly local-only; production deployment will supply secrets and persistent encrypted key storage.

## ADR-011: Bundle fonts and disable critical CSS inlining for strict CSP

- **Date:** 2026-12-21
- **Status:** Accepted
- **Context:** Angular's production critical-CSS optimization deferred the stylesheet using a `media="print"` link and an inline script. The dashboard's CSP (`script-src 'self'`) blocked that inline script, leaving the app unstyled in the nginx image even though local unit tests passed.
- **Decision:** Bundle Inter Variable and JetBrains Mono Variable locally through `@fontsource-variable`, disable `optimization.styles.inlineCritical` in the production build so the stylesheet is loaded directly, keep `script-src 'self'` without `unsafe-inline`, and make `scripts/smoke-local.sh` fail if the stylesheet is print-deferred or missing from the served page.
- **Consequences:** Consistent typography without external font requests; a small critical-CSS performance tradeoff in exchange for a strict script CSP and a regression test that catches unstyled production builds.

## ADR-012: Single-VM Azure Terraform with restricted management access

- **Date:** 2026-12-21
- **Status:** Accepted
- **Context:** Phase 7 needs reproducible Azure infrastructure for a short-lived single-node kubeadm test environment without risking accidental provisioning or broad management exposure.
- **Decision:** Use one Ubuntu 24.04 LTS VM in a dedicated resource group with a VNet/subnet, static Standard public IP, managed OS disk and NSG. Require `location`, `vm_size`, an SSH public key and `admin_source_address_prefixes`; restrict SSH and port 6443 to those CIDRs and open only 80/443 publicly. Keep state/plans/tfvars git-ignored, validate offline with `terraform init -backend=false` and `terraform validate`, and document availability/cost checks plus teardown verification in `docs/terraform.md`.
- **Consequences:** Understandable, disposable infrastructure with no default region/SKU assumption and no password or private-key handling in Terraform. The deployment remains single-node without high availability; Terraform only creates infrastructure, leaving kubeadm and workload deployment to Phases 8–9.

## ADR-013: Ansible role with pinned containerd, kubeadm and Calico

- **Date:** 2026-12-21
- **Status:** Accepted
- **Context:** Phase 8 needs a reproducible way to turn the approved Ubuntu VM into a working single-node Kubernetes cluster before workload deployment, with NetworkPolicy enforcement required by per-environment isolation.
- **Decision:** Use one idempotent builtins-only Ansible role (`ansible/roles/kubeadm`) with an ignored inventory. Install containerd from Docker's Ubuntu repository with systemd cgroups and configure Kubernetes packages pinned to `1.34.0` (matching Kind) from `pkgs.k8s.io`. Initialize with the `kubeadm.k8s.io/v1beta4` API, include the VM public IP in API certificate SANs, remove the single-node control-plane taint, install checksum-pinned Calico `v3.33.1` raw manifests for networking/NetworkPolicy, and verify node/CoreDNS readiness.
- **Consequences:** Reproducible cluster bootstrap with no external Ansible collections and safe re-runs that skip re-initialization once `admin.conf` exists. The playbook does not deploy ingress-nginx or CloudCrate (Phase 9) and is single-node only; version overrides require resetting/recreating a test cluster. Offline validation covers syntax, rendered kubeadm configuration and schema validation without touching Azure.


## ADR-014: Helm chart with split API/worker identities and host-based ingress

- **Date:** 2026-12-22
- **Status:** Accepted
- **Context:** Phase 9 must deploy the platform reproducibly onto local Kind and the single-node kubeadm cluster while preserving the worker-only mutation rule, strict non-root containers and the existing dashboard proxy/runtime contracts.
- **Decision:** Ship one `helm/cloudcrate` chart with API, worker, dashboard and optional PostgreSQL 17 StatefulSet, fixed Service names `api`/`dashboard`/`postgres` required by nginx and environment URLs, separate read-only API and write-capable worker ServiceAccounts/ClusterRoles, ConfigMap plus Secret/existing-Secret injection, persistent DataProtection/PostgreSQL claims, and an ingress-nginx host-based Ingress using nip.io base domains. Provide ingress-nginx values for Kind (NodePort 30080, admission disabled) and kubeadm (hostNetwork 80/443), and verify the chart offline with `scripts/verify-helm.sh`.
- **Consequences:** One release per namespace; the worker ClusterRole is cluster-scoped because environment namespaces are dynamic, with ownership checks in the gateway. Production deployments must supply `secrets.existingSecret`, image tags, build metadata and a StorageClass/provisioner; chart defaults are development-only. TLS, monitoring, platform NetworkPolicy and real sample-app catalog images remain later work.


## ADR-015: GitHub Actions CI with GHCR publishing and manual protected deployment

- **Date:** 2026-12-22
- **Status:** Accepted
- **Context:** Phase 10 needs repeatable validation, published container images for an approved Azure/kubeadm test cluster and a deployment path that does not risk accidental Azure provisioning or unapproved rollouts.
- **Decision:** Split automation into `ci.yml` (tests, Helm/workflow checks, offline Terraform/Ansible validation and non-pushing image builds), `publish-images.yml` (linux/amd64 GHCR pushes for API/worker/dashboard on `main`, release tags or manual dispatch using `GITHUB_TOKEN` with branch/tag/SHA/latest tags) and `deploy.yml` (manual `workflow_dispatch` under protected `azure-test` environment that deploys ingress-nginx and `helm/cloudcrate` to an already-provisioned cluster using kubeconfig/application Secrets). Add `scripts/verify-ci.sh` for offline policy and embedded-shell syntax validation.
- **Consequences:** Deployments remain explicit and approval-gated; no Azure credentials or provisioning commands live in GitHub Actions. The deployment workflow needs network access to the restricted Kubernetes API (self-hosted runner option for admin-CIDR-constrained NSGs), GHCR package visibility or pull Secrets, and an existing StorageClass/provisioner. No automatic deploy-on-push, Azure provisioning, image signing or automatic rollback is implied.


## ADR-016: Phase 11 security hardening and monitoring deferral

- **Date:** 2026-12-22
- **Status:** Accepted
- **Context:** Phase 11 reviewed authentication, Kubernetes isolation, Helm defaults, CI/CD supply chain, infrastructure controls and monitoring. The host has about 3.7 GiB RAM and no Azure VM headroom has been measured, so adding Prometheus/Grafana now would compete with the platform for resources.
- **Decision:** Pin all external GitHub Actions to full commit SHAs and enforce it in `verify-ci.sh`/`verify-security.sh`; partition login rate limiting per client IP with bounded forwarded-header processing; make cookie `SecurePolicy` configurable (`SameAsRequest`/`Always`/`None`); add offline security checks to CI; document accepted risks (namespace-wide environment NetworkPolicy ingress for hostNetwork ingress-nginx compatibility, development Helm secret defaults, HTTP-only/nip.io URLs, single operator identity, cluster-scoped worker RBAC, no image signing/SBOM/scanning). Defer Prometheus/Grafana and the `/metrics` endpoint; use `/health`, `/ready`, Kubernetes probes, `/api/info`, logs and activity history as baseline observability.
- **Consequences:** Supply-chain and login/cookie controls are stronger and regression-checked offline. The API must remain internal behind nginx/ClusterIP because forwarded headers are trusted with `ForwardLimit = 1`. Monitoring remains a documented gap to revisit after VM sizing; TLS, narrowed environment NetworkPolicy ingress, fail-closed Helm secret defaults and image signing/scanning remain future work.


## ADR-017: Automatic deployment after manual Azure provisioning

- **Date:** 2026-12-23
- **Status:** Accepted; supersedes the no-automatic-push-deployment consequence of ADR-015. The provisioning consequence is superseded by ADR-018.
- **Context:** Azure resources are intentionally not always running, but once an approved cluster is provisioned, deployments to it should follow `main` without manual dispatch. GitHub Actions must still never provision or destroy Azure infrastructure.
- **Decision:** On pushes to `main`, `ci.yml` runs all checks, calls `publish-images.yml` as a reusable workflow only after every CI job succeeds, then calls `deploy.yml` only when repository variable `CLOUDRATE_AUTO_DEPLOY_ENABLED=true`. `deploy.yml` supports both `workflow_call` and manual `workflow_dispatch`, resolves configuration from inputs or repository variables (`CLOUDRATE_DASHBOARD_HOST`, `CLOUDRATE_ENVIRONMENT_BASE_DOMAIN`, `CLOUDRATE_DEPLOY_RUNNER`, and optional namespace/release/scheme/port/registry), defaults the image tag to `sha-<short-sha>`, and keeps the `azure-test` environment. Direct `v*.*.*` tag and manual publishing still publish images without automatic deployment. Update `verify-ci.sh` to enforce the CI -> publish -> gated deploy chain and the absence of Azure provisioning commands.
- **Consequences:** Provisioning Azure remains a manual prerequisite. Once a cluster exists and secrets/variables/runner access are configured, pushing to `main` deploys automatically with an immutable commit tag. If Azure is deleted or the kubeconfig is stale, automatic deployment fails until the cluster is provisioned again; leaving `CLOUDRATE_AUTO_DEPLOY_ENABLED` unset/false skips deployment safely. Required reviewers on `azure-test` turn automatic runs into approval-gated runs. No Azure credentials or provisioning commands are added to the CI/deploy chain; provisioning is added separately in ADR-018.


## ADR-018: Manual GitHub OIDC provisioning with automatic Ansible

- **Date:** 2026-12-24
- **Status:** Accepted; supersedes the no-Azure-provisioning-in-GitHub-Actions consequence of ADR-015/ADR-017
- **Context:** An approved provisioning session should apply Terraform and then configure the VM with Ansible without a separate manual step, while avoiding stored Azure secrets, accidental push/PR provisioning, automatic destruction and any Azure work from CI or deployment. The repository still has no live Azure environment, so workflow files can be authored and documented without executing cloud operations.
- **Decision:** Add `.github/workflows/azure-provision.yml`, triggered only by `workflow_dispatch` under the protected `azure-provision` environment, with `contents: read` and `id-token: write` permissions, concurrency group `azure-provision`, and Azure OIDC federation (`ARM_USE_OIDC=true` with client/tenant/subscription IDs; no client secret). Add `backend "azurerm" {}` to `terraform/versions.tf` and pass remote state settings with `-backend-config` from environment variables/secrets. The workflow derives the SSH public key from `AZURE_SSH_PRIVATE_KEY`, scans the host key, runs Terraform `fmt`, `init`, `validate`, `plan` and `apply`, reads the public IP and resource group outputs, installs Ansible, generates temporary `0600` inventory/SSH files, runs `ansible-playbook site.yml`, fetches the admin kubeconfig and verifies `kubectl get nodes`. It appends the runner egress `/32` to the supplied admin CIDRs for the run. Update `scripts/verify-ci.sh` and documentation to enforce manual-only OIDC provisioning, Terraform-before-Ansible ordering, pinned actions and the absence of Azure client secrets, while keeping CI and deployment free of provisioning.
- **Consequences:** Provisioning is one approval-gated dispatch that applies infrastructure and configures kubeadm automatically. One-time setup requires an Azure Storage remote-state backend, an app registration with an Azure RBAC role, and a federated credential whose subject uses the `azure-provision` environment, plus environment secrets/variables. Terraform state moves out of local files into access-controlled remote storage. There is no destroy workflow; teardown remains an explicit approved operation. GitHub-hosted provisioning runner egress is ephemeral, so later automatic deployment still needs a reachable self-hosted/custom runner or an explicit NSG/CIDR update.
