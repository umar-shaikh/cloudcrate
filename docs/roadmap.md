# Implementation Roadmap and Progress

The approved plan is delivered in phases. Update this file at the end of each phase.

## Status

| Phase | Scope | Status |
|---|---|---|
| 0 | Requirements, architecture and implementation plan | Complete (approved 2026-12-20) |
| 1 | Repository setup and development environment | Complete |
| 2 | Database schema and backend foundations | Complete |
| 3 | Environment lifecycle and Kubernetes integration | Complete |
| 4 | Background worker and automatic cleanup | Complete |
| 5 | Angular dashboard and application catalog | Complete |
| 6 | Docker and local development workflow | Complete (2026-12-21) |
| 7 | Terraform Azure infrastructure (no apply without approval) | Complete (2026-12-21; validated only, nothing provisioned) |
| 8 | Ansible and kubeadm cluster installation | Complete (2026-12-21; validated offline, no VM contacted) |
| 9 | Kubernetes manifests and Helm deployment | Complete (2026-12-22; validated in disposable local Kind cluster, nothing provisioned in Azure) |
| 10 | GitHub Actions CI/CD | Complete (2026-12-22; offline workflow validation, no GitHub Actions/Azure run) |
| 11 | Security review; monitoring only if resources permit | Complete (2026-12-22; monitoring deferred) |
| 12 | Self-healing and failure-testing demonstrations | Not started |
| 13 | Final documentation and portfolio presentation | Not started |

## Phase 1 deliverables

- Repository directory structure and `.gitignore` protection for build output, dependencies, secrets, Terraform state and local cluster files.
- `.editorconfig`, `global.json` pinned to .NET SDK 10.0.405, `Directory.Build.props`.
- `CloudCrate.sln` with projects: Domain, Application, Infrastructure, Api, Worker, with project references.
- Dockerized .NET wrapper (`scripts/dotnet.sh`) so no local .NET SDK is needed.
- Read-only environment check (`scripts/verify-env.sh`).
- Documentation skeleton and decision log.

## Phase 1 verification

```bash
./scripts/dotnet.sh build CloudCrate.sln
./scripts/verify-env.sh
git status --short
```

Acceptance criteria:

- Solution restores and builds with warnings as errors inside `mcr.microsoft.com/dotnet/sdk:10.0`.
- SDK version selected matches `global.json`.
- Generated build output remains untracked and is ignored by git.
- No credentials, state files or Azure resources are created.

## Phase 1 result

Completed 2026-12-20.

- `./scripts/dotnet.sh --version` reported `10.0.405` (matches `global.json`), using `mcr.microsoft.com/dotnet/sdk:10.0` with no local .NET SDK.
- `./scripts/dotnet.sh build CloudCrate.sln` succeeded with 0 warnings and 0 errors; all five projects built for `net10.0`.
- `bin/` and `obj/` output is ignored by git.
- Warnings-as-errors was validated: the first build failed on CA1848 in the worker skeleton and was fixed using a `[LoggerMessage]` source-generated log method.
- `./scripts/verify-env.sh` confirmed Docker daemon reachable, Kind/Terraform/kubectl/Helm/Ansible/az/git present. Node/npm are absent and optional (Docker/Node image is canonical for frontend builds).
- The stale `kind-umar-cluster` kubeconfig context was not used and no cluster was started in Phase 1.
- No Azure resources were provisioned and no Terraform commands were run.

## Phase 2 deliverables

- Domain model: applications, application versions, environments, provisioning operations, activity logs, lifecycle status/transition rules, error categories and operation kinds.
- EF Core 10 model with snake_case naming, PostgreSQL jsonb details, `xmin` concurrency token, partial unique index allowing environment name reuse only after soft deletion, and partial unique index for one active operation per environment.
- Initial EF migration (`20261220221648_InitialCreate`) with migration/design-time factory.
- Idempotent startup database initializer using a PostgreSQL advisory lock, migration application and deterministic catalog seeding (`sample-app` versions `1.0.0` default and `1.1.0`).
- Application abstractions and services for environment URLs, namespace naming, catalog options, platform limits, PBKDF2-SHA256 operator key hashing and read-query contracts.
- PostgreSQL-backed read query services for environment list/detail, application catalog, activity filtering/pagination and dashboard summaries computed from real database state.
- API foundation: cookie authentication with single operator credential, login rate limiting, ProblemDetails errors with stable `code` extensions, JSON enum serialization, OpenAPI in Development.
- Read/health endpoints: `/health`, `/ready`, `/api/auth/login`, `/api/auth/logout`, `/api/auth/me`, `/api/applications`, `/api/applications/{id}`, `/api/environments`, `/api/environments/{id}`, `/api/dashboard`, `/api/activity`, `/api/info`.
- Creation/mutation endpoints intentionally deferred to Phase 3; `POST /api/environments` will return `202 Accepted` with environment and operation references.
- Developer scripts: `scripts/hash-operator-key.sh`, `scripts/test-backend.sh` (disposable PostgreSQL 17 container), root `dotnet-tools.json` with `dotnet-ef 10.0.16`.
- Unit tests for naming, URLs, key hashing and lifecycle; integration tests covering auth, seeded catalog, environment queries, dashboard, activity, info, health/readiness and database uniqueness semantics.

## Phase 2 verification

```bash
./scripts/dotnet.sh build CloudCrate.sln
./scripts/test-backend.sh
```

Acceptance criteria:

- Solution builds for `net10.0` with warnings as errors.
- EF migration applies cleanly to PostgreSQL.
- Unit and PostgreSQL-backed integration tests pass.
- Protected endpoints require authentication and return ProblemDetails; seeded catalog and real database query results are returned.
- No Azure resources are provisioned and no Terraform commands are run.

## Phase 2 result

Completed 2026-12-20.

- `./scripts/dotnet.sh build CloudCrate.sln` succeeded with 0 warnings and 0 errors.
- `./scripts/test-backend.sh` succeeded: 36 unit tests passed and 14 integration tests passed against a disposable `postgres:17-alpine` container.
- Initial migration applied cleanly during startup initialization; catalog seeding and name-reuse partial index behavior were exercised by integration tests.
- Analyzer fixes during the phase included CA1859, CA1311, CA1861 and CA1707 (test method naming), plus explicit EF Core `10.0.16` references to align Npgsql dependencies.
- Test-only configuration overrides are applied as environment variables before host startup because minimal-API configuration is read during service registration.
- No Azure resources were provisioned and no Terraform commands were run.

## Phase 3 deliverables

- Lifecycle command service with validated create, delete, restart, redeploy and extend operations; unique namespace allocation; one active operation per environment; activity logging and unique-constraint conflict handling.
- Domain operation lease methods (`Start`, `RenewLease`, `Complete`, `Fail`, `Cancel`) with retry scheduling and environment application-version changes limited to allowed states.
- Kubernetes options, desired-environment spec planning and a typed resource factory for ownership labels, restricted Pod Security labels, namespace limits/quota, network policy, config map, secure deployment with probes and resources, service and ingress.
- `IKubernetesGateway` implementation using `KubernetesClient 21.0.41`: health check, idempotent apply/replace, ownership-checked namespace deletion, deployment restart annotation, and bounded live reads for resources, events and pod logs with graceful degradation and request timeouts.
- API environment lifecycle endpoints: `POST /api/environments`, `DELETE /api/environments/{id}`, `POST .../restart`, `POST .../redeploy`, `POST .../extend`, plus live read endpoints `GET .../resources`, `/events` and `/logs`.
- `/api/info` Kubernetes component status (`NotConfigured`, `Available`, `Unavailable`), default lifetime configuration and documented request/error contract in `docs/api.md`.
- Unit tests for operation leasing, environment version changes, spec planning, resource manifests, and gateway unconfigured/invalid-kubeconfig fallback; integration tests for lifecycle commands and Kubernetes read endpoints backed by a fake gateway that fails if the API attempts a mutation.

## Phase 3 verification

```bash
./scripts/dotnet.sh build CloudCrate.sln
./scripts/test-backend.sh
```

Acceptance criteria:

- Solution builds for `net10.0` with warnings as errors.
- Lifecycle commands validate input, persist operations/activity, enforce one active operation per environment and return the documented HTTP statuses and ProblemDetails codes.
- Kubernetes manifest templates encode ownership, quotas, network isolation, restricted security contexts, probes and resource limits.
- API endpoints never mutate Kubernetes directly; live read endpoints return gateway data or graceful `clusterReachable: false` responses.
- Unit and PostgreSQL-backed integration tests pass.
- No Azure resources are provisioned and no Terraform commands are run.

## Phase 3 result

Completed 2026-12-20.

- `./scripts/dotnet.sh build CloudCrate.sln` succeeded with 0 warnings and 0 errors.
- `./scripts/test-backend.sh` succeeded: 46 unit tests passed and 18 integration tests passed against a disposable `postgres:17-alpine` container.
- Lifecycle integration tests exercised create, extend, restart, redeploy, delete, conflict handling, validation failures, operation persistence and activity logging.
- Kubernetes read endpoints were verified with a fake gateway that throws if the API attempts cluster mutations; actual gateway fallback behavior was unit-tested for unconfigured and invalid kubeconfig states.
- Resource factory tests verified deployment security/probes/resources, ownership labels/annotations, namespace Pod Security labels, network policy isolation, quota/limit range and service/ingress consistency.
- Analyzer fixes during the phase included CA1000 (moved command factories off generic types), CA1001 (gateway disposal), CA1859 (concrete client type) and duplicate alias cleanup.
- No live Kubernetes cluster was contacted in this phase; queued cluster mutations are executed by the Phase 4 worker. No Azure resources were provisioned and no Terraform commands were run.


## Phase 4 deliverables

- Configurable worker options (`CloudCrate:Worker`) for polling intervals, operation leases, retry limits/backoff, readiness and cleanup timeouts, expiration scanning and reconciliation.
- `OperationProcessor` that claims due or lease-expired `ProvisioningOperation` rows with PostgreSQL `FOR UPDATE SKIP LOCKED` locking, renews leases while waiting, and completes or fails operations atomically.
- Provision, redeploy, restart and delete execution through the typed Kubernetes gateway; readiness waits verify namespace, deployment generation/replicas, service, ingress and the expected pod image, while deletion waits for the namespace to reach `Missing`.
- Retryable Kubernetes API and cleanup failures retry with exponential backoff up to `MaxOperationAttempts`; ownership, configuration and readiness-timeout failures fail without retrying.
- Cleanup failures keep environments in `Deleting`, record `lastError`/`lastErrorCategory`, and add a terminal `CleanupFailed` activity; successful cleanup clears errors and adds `CleanupSucceeded`.
- Expiration processing marks due environments `Expired`, enqueues a `Delete` operation and records `Expired` activity while skipping environments with active operations.
- Reconciliation marks `Ready` environments `Failed` when expected resources are unhealthy or missing, skips unreachable clusters, and records `BecameUnhealthy`/`ProvisioningFailed` activity.
- Worker startup applies database initialization/migrations and runs hosted loops for operation processing, expiration and reconciliation.
- Unit test for environment cleanup-failure recording; integration tests for worker provisioning, retries, terminal failures, redeploy image waiting, restart, deletion waiting, cleanup failure visibility, ownership failure, expiry selection, reconciliation and stale-lease recovery.

## Phase 4 verification

```bash
./scripts/dotnet.sh build CloudCrate.sln
./scripts/test-backend.sh
```

Acceptance criteria:

- The solution builds for `net10.0` with warnings as errors.
- Workers claim queued operations safely, renew leases, recover stale leases and record terminal failures accurately.
- Environments expire and clean up automatically; cleanup errors remain visible while deleting and reconcile correctly after retry.
- No Azure resources are provisioned and no Terraform commands are run.

## Phase 4 result

Completed 2026-12-21.

- `./scripts/dotnet.sh build CloudCrate.sln` succeeded with 0 warnings and 0 errors.
- `./scripts/test-backend.sh` succeeded: 47 unit tests passed and 29 integration tests passed against a disposable `postgres:17-alpine` container.
- Worker integration tests exercised PostgreSQL operation claiming, lease recovery, transient retries, terminal failures, cleanup retries, expiration selection, live reconciliation, and readiness/deletion polling through deterministic fake gateways.
- Raw SQL claim/recovery and reconciliation pagination queries were verified against PostgreSQL.
- Worker host startup was smoke-tested against a disposable PostgreSQL container: the migration applied and the operation, expiration and reconciliation loops all started.
- The API's fake gateway still fails on any attempted Kubernetes mutation; all cluster writes remain confined to the worker.
- No live Kubernetes cluster was contacted and no Azure resources were provisioned or Terraform commands run.

## Phase 5 deliverables

- Angular 22 standalone workspace in `frontend/cloudcrate-dashboard` with strict TypeScript, lazy routes, signals, typed `HttpClient`, Vitest with jsdom and an npm lockfile.
- Dockerized Node 22 wrapper (`scripts/node.sh`) with a host-owned npm cache, dev-server proxy to `http://localhost:5000`, `.nvmrc`, custom SVG favicon and project README.
- Typed frontend models and `CloudCrateApi` client covering auth, dashboard, catalog, environments, live Kubernetes resources/events/logs, activity and platform info; RFC 7807 ProblemDetails extraction with stable error codes.
- Cookie-session authentication: shared `AuthState`, cached session probing in `AuthService`, authenticated/guest route guards and an HTTP interceptor that sends credentials and redirects to login on 401 responses outside login/probe calls.
- Authenticated shell with responsive navigation, logout and operator context, plus pages for login, dashboard, environments list/create/detail, application catalog, activity, system status and 404.
- Environment detail supports polling lifecycle/active-operation state, read-only live resources/events/logs tabs and restart/redeploy/extend/delete confirmations with visible errors and notices.
- Environment creation applies API-provided limits, supports catalog deploy-link preselection, previews workload settings and navigates to the new environment after the `202` response.
- Custom global design system and responsive CSS with focus states, skeletons, alerts, empty states, status/severity pills and accessible labels; no third-party UI or icon library.
- Vitest tests for API query construction and `202` handling, ProblemDetails parsing, auth state/service/guards/interceptor, pipes, dashboard rendering/error state and environment creation.

## Phase 5 verification

```bash
./scripts/node.sh npm run build
./scripts/node.sh npm test -- --watch=false
```

Acceptance criteria:

- Production Angular build succeeds with no errors or budget warnings.
- The dashboard covers login, operational overview, environment lifecycle flows, catalog, activity and system information using the real API contract.
- Authentication/session handling redirects correctly on expiry and never stores credentials in browser storage.
- Unit tests pass headlessly inside `node:22-alpine` without a local Node installation or browser.
- No Azure resources are provisioned and no Terraform commands are run.

## Phase 5 result

Completed 2026-12-21.

- `./scripts/node.sh npm run build` succeeded without errors or budget warnings; initial bundle is approximately 326 kB raw (86 kB estimated transfer) with feature routes emitted as lazy chunks and global styles at about 34 kB raw.
- `./scripts/node.sh npm test -- --watch=false` succeeded: 31 tests passed across 7 files using Vitest with jsdom inside Docker.
- `./scripts/node.sh npx prettier --check "src/**/*.{ts,html,css}" README.md proxy.conf.json angular.json` passes.
- Frontend models were reconciled against the Phase 4 API DTOs, enum values, ProblemDetails responses and live Kubernetes read contracts.
- Browser-level end-to-end interaction and production nginx serving are deferred to the Phase 6 Docker/local workflow; no live Azure infrastructure or Terraform commands were used.

## Phase 6 deliverables

- Multi-stage backend images: `docker/api.Dockerfile` (SDK 10 build to ASP.NET 10 runtime, `curl` healthcheck, non-root UID 1654, DataProtection key directory) and `docker/worker.Dockerfile` (SDK 10 build to runtime 10, non-root UID 1654, Kerberos runtime libraries).
- Multi-stage dashboard image: Node 22 build to `nginxinc/nginx-unprivileged:1.29-alpine`, with `nginx.conf` SPA fallback, `/api/` proxy to `http://api:8080`, `/health`, gzip, cache and security/CSP headers.
- Repository and frontend `.dockerignore` files to keep build contexts small and exclude local outputs/secrets.
- `compose.yaml` local stack with PostgreSQL 17 healthcheck and named volume, API, worker and dashboard services, loopback-only published ports, health-gated dependencies, local development operator configuration, worker polling overrides and persistent API DataProtection keys.
- `.env.example` documenting optional overrides and the disposable Kind workflow.
- `compose.kind.yaml` opt-in overlay with read-only container kubeconfig mounts; `scripts/kind-up.sh` and `scripts/kind-down.sh` for a disposable Kind cluster with API server access from host and containers.
- Repeatable `scripts/smoke-local.sh` covering dashboard static/SPA serving, health endpoints, unauthenticated ProblemDetails, login cookie flags, authenticated API endpoints and logout.
- `.gitignore` protection for `.cloudcrate/` state; README, architecture, runbook, security and ADR-010 documentation updates.

## Phase 6 verification

```bash
docker compose config --quiet
docker compose -f compose.yaml -f compose.kind.yaml config --quiet
docker compose build
docker compose up -d --wait
./scripts/smoke-local.sh
./scripts/kind-up.sh
docker compose -f compose.yaml -f compose.kind.yaml up -d --wait
# Authenticate and check GET /api/info reports kubernetes.status as Available.
./scripts/kind-down.sh
docker compose down -v
```

Acceptance criteria:

- All images build without warnings-as-errors failures and run as non-root users.
- The non-Kubernetes local stack becomes healthy, serves the dashboard through nginx and passes the full smoke check.
- No secrets are committed to git; local defaults are clearly development-only and host ports bind to loopback.
- The optional Kind workflow works end-to-end for API/worker connectivity and is fully disposable.
- No Azure resources are provisioned and no Terraform commands are run.

## Phase 6 result

Completed 2026-12-21.

- `docker compose build` initially exposed that the backend image build context omitted `.editorconfig`, causing Release analyzer CA1861 failures in generated EF migrations; copying `.editorconfig` into both backend build stages fixed it. The worker image also needed `libgssapi-krb5-2` to remove Npgsql optional Kerberos library load errors, and the worker now waits for the healthy API because both processes initialize/migrate the database on startup.
- `docker compose up -d --wait` brought up PostgreSQL, API, worker and dashboard as healthy services. Runtime inspection confirmed UIDs 1654 (`app`) for API/worker and 101 (`nginx`) for the dashboard.
- `./scripts/smoke-local.sh` passed: dashboard root and SPA fallback return HTML, dashboard `/health` returns `ok`, API `/health` returns `Healthy`, unauthenticated `/api/dashboard` returns ProblemDetails 401, login sets an HttpOnly SameSite=Strict `cloudcrate.session` cookie, authenticated `/api/auth/me`, `/api/info`, `/api/dashboard`, `/api/environments` and `/api/applications` succeed, and logout ends the session.
- Kind v0.30.0 created a disposable `cloudcrate-dev` cluster (Kubernetes v1.34.0). The kind configuration binds the API server for container access and adds `127.0.0.1`, `localhost` and `host.docker.internal` to certificate SANs; the first attempt failed host TLS verification until all SANs were included.
- The Kind overlay mounted the container kubeconfig read-only and authenticated successfully; `/api/info` reported `kubernetes.status: Available` and worker logs showed all loops started without Kubernetes errors.
- Full image-based environment provisioning in Kind was not exercised because the seeded catalog uses a placeholder registry image; lifecycle behavior remains covered by PostgreSQL-backed backend tests with deterministic gateways.
- Test resources were cleaned up with `kind-down.sh` and `docker compose down -v`. No Azure resources were provisioned and no Terraform commands were run.

## Phase 7 deliverables

- Terraform configuration under `terraform/` for one short-lived Ubuntu 24.04 LTS VM test environment: resource group, VNet/subnet, subnet NSG association, network security group, static Standard public IP, network interface and SSH-key-only Linux VM.
- Required variables for `location`, `vm_size`, `ssh_public_key` and `admin_source_address_prefixes` with no region, SKU, credential or open-management defaults; validation rules for prefixes, VM size, SSH key format, admin CIDRs, disk settings and network ranges.
- Network security group rules restricting SSH (22) and Kubernetes API (6443) to the administrator CIDRs and allowing only HTTP (80) and HTTPS (443) from the internet.
- Provider/version constraints (`hashicorp/azurerm ~> 4.0`), committed `.terraform.lock.hcl`, git-ignored local state/plans/tfvars and an example variables file with placeholders.
- Offline Terraform mock-provider tests (`terraform/tests/plan.tftest.hcl`) verifying the single-VM plan, restricted SSH/API CIDRs, public-only HTTP/HTTPS and rejection of `0.0.0.0/0` or private-key input.
- Outputs for resource group, VM name, public/private IP and SSH command; Azure resource overview in `docs/azure.md`; validation, availability/cost check, approval-gated plan/apply and teardown verification in `docs/terraform.md`.
- Updated README, architecture, security, cost, decision log (ADR-012), roadmap and `scripts/verify-env.sh` messaging references.

## Phase 7 verification

```bash
terraform -chdir=terraform fmt -recursive -check
terraform -chdir=terraform init -backend=false -input=false
terraform -chdir=terraform validate
terraform -chdir=terraform test
git status --short
```

Acceptance criteria:

- Terraform configuration is formatted and validates without contacting Azure.
- Region and VM size are required with no defaults; administrator access and SSH use explicit approved inputs.
- Only public SSH keys are supplied; state, plans and variable files remain ignored by git.
- Cost/teardown procedures are documented; no secrets or credentials are committed.
- No Azure resources are provisioned and no `terraform plan` or `terraform apply` is run.

## Phase 7 result

Completed 2026-12-21.

- Added the complete Azure Terraform scaffold in `terraform/` with provider constraints, variables, resource group, networking/NSG, public IP/NIC, compute, outputs and placeholder tfvars example.
- `terraform fmt -recursive -check` passed; `terraform init -backend=false` selected `hashicorp/azurerm` v4.81.0 and generated the lock file; `terraform validate` succeeded.
- `terraform test` passed all 3 mock-provider plan tests: the restricted single-VM plan, rejection of world-open admin CIDRs, and rejection of private-key material in the public-key input.
- Requirement validation also rejects `0.0.0.0/0`/`::/0` administrator ranges so SSH/API access cannot be opened to the internet accidentally, in addition to allowing only valid CIDRs.
- Added `docs/terraform.md` and `docs/azure.md` covering inputs, offline validation, preflight availability/cost checks, approval-gated plan/apply, outputs and exact teardown/leftover-resource verification.
- No `terraform plan` or `terraform apply` was run, no Azure credentials were used, and no Azure resources were provisioned.

## Phase 8 deliverables

- `ansible/` playbook (`site.yml`), `ansible.cfg`, git-ignored inventory example and a builtins-only `kubeadm` role split into prerequisites, packages, containerd, control-plane, network and verify task files.
- Host prerequisites: Ubuntu 22.04+ / x86_64 or aarch64 assertion, swap disabled at runtime and in `/etc/fstab`, `overlay`/`br_netfilter` modules, bridge/forward sysctls.
- Packages: Docker Ubuntu apt key/repository for `containerd.io`; `pkgs.k8s.io` key/repository for pinned and held `kubelet`, `kubeadm` and `kubectl` `1.34.0-1.1`.
- Containerd configuration generated from defaults with `SystemdCgroup = true` and the Kubernetes pause image, plus service enable/restart handlers.
- `kubeadm.k8s.io/v1beta4` init template with private-IP advertise address, public-IP API certificate SAN, pod/service CIDRs, cluster name, systemd kubelet cgroup driver, admin kubeconfigs (`0600`) and single-node control-plane taint removal.
- Checksum-pinned Calico `v3.33.1` manifest download/apply, Calico/node/CoreDNS readiness waits and final Ready/untainted node verification tasks.
- `docs/cluster.md` covering inventory setup, offline validation, execution, kubeconfig access, variables, verification and reset/teardown; README, architecture, security and ADR-013 updates.

## Phase 8 verification

```bash
cd ansible
ansible-playbook -i inventory.example.ini --syntax-check site.yml
cd ..
./scripts/verify-env.sh
git status --short
```

Additional offline checks performed during implementation:

```bash
# Render the kubeadm template with representative inventory/facts.
# Validate the rendered YAML with a matching kubeadm v1.34.0 binary.
kubeadm-v1.34.0 config validate --config rendered-kubeadm-config.yaml
```

Acceptance criteria:

- Playbook and role parse without syntax errors and require no external collection dependencies.
- Rendered kubeadm configuration validates against `kubeadm v1.34.0` and includes the public API SAN.
- Containerd systemd cgroup and pause-image transformations render correctly.
- Calico manifest is pinned by release and SHA-256 checksum; inventory and private keys remain ignored.
- No live VM or Azure resources are contacted or provisioned in this phase.

## Phase 8 result

Completed 2026-12-21.

- Added the Ansible control plane role and inventory example; `ansible-playbook -i inventory.example.ini --syntax-check site.yml` passed.
- Rendered `kubeadm-config.yaml.j2` with representative facts and validated it with the official `kubeadm v1.34.0` binary (`kubeadm config validate` returned `ok`); verified it contains private IP, public IP and extra SAN handling.
- Verified the containerd transformation expression changes `SystemdCgroup` to `true` and replaces the pause image with `registry.k8s.io/pause:3.10`.
- Downloaded and verified the pinned Calico `v3.33.1` manifest SHA-256 checksum; documented the release/checksum coupling.
- Updated README, architecture, security, decisions and runbook-related documentation; no Azure VM was contacted, no live cluster was created and no Azure resources were provisioned.


## Phase 9 deliverables

- Complete Helm chart under `helm/cloudcrate/` (`Chart.yaml`, `values.yaml`, `.helmignore`, helpers and templates) deploying API, worker, dashboard, optional PostgreSQL 17 StatefulSet, fixed Services, ConfigMap, Secret/existing-Secret support, DataProtection and PostgreSQL PVCs, Ingress and NOTES.
- Split ServiceAccounts and ClusterRoles/ClusterRoleBindings for read-only API access and worker environment namespace/resource management; `rbac.create=false` supports pre-existing identities.
- Non-root security contexts and read-only root filesystems for API, worker, dashboard and PostgreSQL; probes, resource defaults, `Recreate` strategy for the DataProtection claim, and `pg_isready` wait init containers to prevent startup crashes before PostgreSQL is ready.
- Configurable environment URL/nip.io base domain, catalog image registry, worker/platform/auth/kubernetes settings, image repositories/tags, build metadata, persistence, ingress and optional external database mode.
- ingress-nginx installation values for disposable Kind (NodePort 30080, no admission webhooks) and kubeadm hostNetwork 80/443, plus `scripts/kind-up.sh` host port 30080 mapping.
- Repeatable offline verification script `scripts/verify-helm.sh` covering lint, default/existing-secret/external-database/minimal renders, ports/names, security contexts, probes, init containers, RBAC verbs, selectors, ingress and persistence.
- Deployment guide `docs/kubernetes.md` with Kind and kubeadm/Azure workflows, Secret creation, storage caveats, verification, upgrades/rollback, teardown and remaining limitations; updated README, architecture, security, cluster/runbook docs and ADR-014.

## Phase 9 verification

```bash
./scripts/verify-helm.sh
helm lint helm/cloudcrate --strict
helm template cloudcrate helm/cloudcrate --namespace cloudcrate >/dev/null
# Disposable Kind validation:
./scripts/kind-up.sh
# load local images; install ingress-nginx values-kind.yaml; install helm/cloudcrate
export KUBECONFIG="$PWD/.cloudcrate/kind-kubeconfig"
kubectl -n cloudcrate get pods,pvc,ingress
curl --resolve cloudcrate.127.0.0.1.nip.io:30080:127.0.0.1 \
  http://cloudcrate.127.0.0.1.nip.io:30080/health
# Sign in, then verify /api/info reports Database and Kubernetes Available.
```

Acceptance criteria:

- Chart lints strictly and renders cleanly for default, existing-Secret, external-database and minimal configurations.
- Deployed workloads become Ready in Kind; API/worker/dashboard/PostgreSQL pods run non-root; PVCs bind; ingress serves the dashboard and API.
- API identity has read-only Kubernetes access; worker identity can create/update/delete environment resources and enforce ownership.
- Secrets, storage and production differences are documented; no Azure resources are provisioned or Terraform commands run.

## Phase 9 result

Completed 2026-12-22.

- `./scripts/verify-helm.sh` passed (including `helm lint --strict` and rendered manifest assertions), and `helm/cloudcrate` installed/upgraded as release `cloudcrate` in a disposable local Kind cluster (Kubernetes v1.34.0).
- All four CloudCrate deployments/StatefulSet ran Ready: `cloudcrate-api`, `cloudcrate-worker`, `cloudcrate-dashboard` and `cloudcrate-postgres-0`; API and worker had zero restarts after the PostgreSQL wait init containers were added. Both PostgreSQL and DataProtection PVCs were Bound via Kind's `standard` StorageClass.
- `ingress-nginx` chart 4.15.1 controller served the dashboard at `http://cloudcrate.127.0.0.1.nip.io:30080`; `/health` returned `ok`, the root page returned the Angular shell with strict security headers, login with the development operator key succeeded, and `/api/info` reported both Database and Kubernetes components Available.
- `kubectl auth can-i --as=...` checks verified the API ServiceAccount can read namespaces/pods/logs/services/events/deployments/ingresses but cannot create namespaces/deployments, while the worker ServiceAccount can create/update/delete namespaces and apply environment workload resources.
- End-to-end worker provisioning was exercised through the API: `POST /api/environments` returned `202`, the worker created a namespace with CloudCrate ownership labels and restricted Pod Security labels, Deployment, Service, ConfigMap, Ingress, ResourceQuota, LimitRange and NetworkPolicy. The operation reached its expected readiness-timeout failure because the seeded catalog image `ghcr.io/your-org/cloudcrate-sample-app:1.0.0` is a placeholder and returned `ImagePullBackOff`; `DELETE /api/environments/{id}` enqueued and completed namespace cleanup, with the environment marked Deleted. Populating `sample-app/` and publishing matching images remains for a later phase.
- The ingress-nginx Helm release status in the slow local test environment was left `failed` after an initial timeout even though its controller pod was Running; rerunning the upgrade reconciles it. No Azure resources were provisioned and no Terraform commands were run.


## Phase 10 deliverables

- `.github/workflows/ci.yml`: least-privilege CI on push to `main`, pull requests and manual dispatch with backend containerized unit/integration tests, frontend tests/build/format check, Helm/workflow verification, offline Terraform validation/mock tests, Ansible syntax check and non-pushing Buildx image builds for API/worker/dashboard.
- `.github/workflows/publish-images.yml`: GHCR image publishing for `linux/amd64` API, worker and dashboard images on `main`, `v*.*.*` tags and manual dispatch, with branch/tag/SHA/`latest` metadata tags, build cache and `contents: read`/`packages: write` permissions using `GITHUB_TOKEN`.
- `.github/workflows/deploy.yml`: manual, protected-environment (`azure-test`) Helm deployment to an existing cluster; decodes a kubeconfig Secret, creates namespace/application Secret idempotently, optionally creates a GHCR pull Secret, installs/upgrades ingress-nginx with `values-kubeadm.yaml`, deploys `helm/cloudcrate` with existing Secret and GHCR image tags, and waits for rollouts. It performs no Terraform/Azure provisioning.
- `scripts/verify-ci.sh`: offline workflow-policy and embedded-shell syntax validation covering workflow inventory, triggers, explicit permissions, required jobs/commands/matrix coverage, no `pull_request_target`, no write in CI, publish push policy, manual protected deploy policy and no Azure provisioning commands.
- `docs/ci-cd.md`: pipeline overview, GHCR naming/tags, environment approval and secret setup, deployment inputs/network requirements, rollback/redeploy, local equivalents, security notes and remaining limitations; README, architecture, security, runbook, decisions (ADR-015) updates.

## Phase 10 verification

```bash
./scripts/verify-ci.sh
./scripts/verify-helm.sh
# All workflow YAML is parsed by verify-ci.sh with PyYAML.
git status --short
```

Acceptance criteria:

- Workflows parse and use explicit least-privilege permissions; embedded shell blocks have valid syntax.
- CI covers backend, frontend, Helm, infrastructure and Ansible validation plus image build checks without external credentials.
- Image publishing is restricted to trusted pushes/manual dispatch and uses immutable SHA tags plus branch/release tags on GHCR.
- Deployment is manual, approval-gated, uses existing Secrets and never provisions Azure infrastructure.
- No Azure resources are provisioned, no Terraform apply is run and no GitHub Actions run is triggered during local validation.

## Phase 10 result

Completed 2026-12-22.

- Added CI, GHCR image publishing and manual protected deployment workflows under `.github/workflows/`; removed the workflow placeholder.
- Added `scripts/verify-ci.sh`, which parses all workflows with PyYAML, validates triggers/permissions/jobs/commands/matrix policies, rejects `pull_request_target` and Azure provisioning commands, and runs `bash -n` on all embedded shell blocks after replacing GitHub expression placeholders.
- `./scripts/verify-ci.sh` and `./scripts/verify-helm.sh` passed locally; all workflow YAML parsed and shell blocks validated. The backend/frontend/Terraform/Ansible commands in CI mirror the checks already validated in Phases 2–9 rather than duplicating long-running local test runs in this phase.
- No GitHub Actions run was executed, no images were pushed, no Azure resources were provisioned and no Terraform apply was run.
- The deployment workflow intentionally requires an already-provisioned cluster, a kubeconfig Secret, protected environment approval and network reachability to the Kubernetes API; a self-hosted runner option is provided for restricted NSG administrator CIDRs. Seeded sample-app catalog images remain placeholders.

## Phase 11 deliverables

- Security review covering API auth/cookies/rate limiting, Kubernetes RBAC/ownership/workload manifests, Helm defaults, container/nginx hardening, Terraform NSG rules, Ansible bootstrap and GitHub Actions supply chain; findings recorded in `docs/security-review.md`.
- Pinned all external GitHub Actions to full 40-character commit SHAs with version comments; `scripts/verify-ci.sh` now rejects unpinned actions and requires `./scripts/verify-security.sh` in the CI Helm job.
- Added `scripts/verify-security.sh` for offline checks of workflow pinning/permissions, secret/state ignore rules, non-root images, nginx headers/CSP, API cookie/rate-limit/forwarded-header controls, controller authorization, environment workload hardening, Helm controls, Terraform NSG restrictions, Ansible checksum pinning and private-key material.
- Hardened login rate limiting to partition per client IP and added bounded forwarded-header processing (`ForwardLimit = 1`, cleared known networks/proxies) so nginx-appended client addresses are used while keeping the API internal.
- Added configurable `CloudCrate:Auth:CookieSecurePolicy` (`SameAsRequest`/`Always`/`None`) with appsettings, Helm values/ConfigMap and production TLS guidance.
- Added an integration test covering per-client-IP rate-limit partitioning, `429 rate_limited` ProblemDetails and `Secure`/`HttpOnly`/`SameSite=Strict` cookie flags.
- Broadened `.gitignore` to ignore `*.tfvars`; updated `docs/security.md`, `docs/security-review.md`, `docs/ci-cd.md`, `docs/kubernetes.md`, `docs/architecture.md`, `docs/runbook.md`, README and ADR-016.
- Monitoring decision: defer Prometheus/Grafana and `/metrics` because the host has about 3.7 GiB RAM and no VM headroom was measured; baseline observability remains `/health`, `/ready`, Kubernetes probes, `/api/info`, logs and activity history.

## Phase 11 verification

```bash
./scripts/test-backend.sh
./scripts/verify-ci.sh
./scripts/verify-helm.sh
./scripts/verify-security.sh
```

Acceptance criteria:

- Security findings are documented with severity, status and remediation or accepted-risk rationale.
- External actions are pinned to immutable commit SHAs and enforced by offline checks.
- Login rate limiting is per client IP, cookie Secure policy is configurable, and tests cover the behavior.
- Offline security, workflow, Helm and backend checks pass.
- No Azure resources are provisioned, no Terraform apply is run and no GitHub Actions run is triggered.

## Phase 11 result

Completed 2026-12-22.

- `./scripts/test-backend.sh` passed: **47 unit tests** and **30 integration tests**, including the new rate-limit/cookie-policy test.
- `./scripts/verify-ci.sh`, `./scripts/verify-helm.sh` and `./scripts/verify-security.sh` passed.
- Fixed findings: mutable action tags (now full-SHA pinned), global login limiter (now per-client-IP partitioned with bounded forwarded headers), and hardcoded cookie Secure policy (now configurable).
- Accepted/deferred risks documented in `docs/security-review.md`: namespace-wide environment NetworkPolicy ingress (hostNetwork ingress-nginx compatibility), development Helm secret defaults, HTTP-only/nip.io URLs, single operator identity, cluster-scoped worker RBAC, no image signing/SBOM/scanning, and deferred monitoring/`/metrics`.
- No Azure resources were provisioned, no Terraform apply was run and no GitHub Actions run was triggered.

## Sample application completion

Completed 2026-12-23.

- Implemented the .NET 10 minimal API reference workload in `sample-app/` (`/healthz`, `/readyz`, `/api/info`, `/`), reading the platform-injected application/environment ConfigMap values.
- Added `sample-app/Dockerfile` with a pinned multi-stage .NET 10 build, non-root `$APP_UID` runtime, `APP_VERSION` build metadata and `DOTNET_EnableDiagnostics=0`; `scripts/build-sample-app.sh` builds the catalog's `1.0.0` and `1.1.0` tags.
- Added `sample-app` to CI container-image validation and added a `publish-sample-app` publishing job for GHCR version tags `cloudcrate-sample-app:1.0.0` and `:1.1.0`; updated `verify-ci.sh`, `verify-security.sh` and deployment/CI documentation.
- Verified locally only: built both images, loaded them into a disposable Kind cluster, created environments for versions `1.0.0` and `1.1.0` through the API, waited for `Ready`, confirmed the worker-created namespace/resources, non-root read-only pod, ingress health/readiness/info/page responses and matching application version, then deleted both environments and confirmed namespace cleanup and `Deleted` status.
- `./scripts/verify-ci.sh`, `./scripts/verify-helm.sh` and `./scripts/verify-security.sh` passed. No Azure resources were provisioned, no Terraform commands were run and no GitHub Actions run was triggered.
