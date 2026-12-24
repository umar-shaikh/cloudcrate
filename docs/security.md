# Security

## Implemented platform controls

- Kubernetes RBAC is split into two identities: the API ServiceAccount has read-only cluster access, while the worker ServiceAccount has cluster-wide namespace/workload permissions because environment namespaces are created dynamically; worker mutations and deletes still verify CloudCrate ownership labels.
- Namespace ownership labels checked before every delete; cleanup never targets unlabelled namespaces.
- ResourceQuota, LimitRange, restricted Pod Security labels and NetworkPolicy per environment.
- Containers run as non-root where practical; read-only root filesystem where supported.
- Input validation; catalog-only images; no arbitrary shell or image execution.
- Single operator credential with hashed secret, per-client-IP rate-limited login and HttpOnly SameSite=Strict cookie with configurable Secure policy.
- No secrets, private keys or Terraform state in git.

## Local development controls

- Backend images run as non-root UID/GID 1654 (`app`); the Angular image runs as unprivileged nginx UID/GID 101.
- Compose binds API and dashboard ports to `127.0.0.1`; PostgreSQL is not published to the host.
- The development operator key (`cloudcrate-dev-key`) and default Compose secrets are local-only defaults and must not be reused in production. `.env` files are git-ignored.
- Kind kubeconfigs are generated under the git-ignored `.cloudcrate/` directory. The directory is owner-only (`700`); the host kubeconfig is `600`. The container-specific copy is `644` only so non-root containers can read the read-only file mount, and it contains admin credentials for the disposable local cluster only.
- The local DataProtection key volume is unencrypted and intended only for local session continuity across container restarts.
- The dashboard nginx configuration sends CSP, frame, MIME-sniffing and referrer headers and proxies only `/api/` to the API service.

## Azure infrastructure controls

- The Terraform configuration requires `location`, `vm_size`, an SSH public key and administrator source CIDRs; SSH (22) and the Kubernetes API (6443) are never exposed to the internet. Only HTTP (80) and HTTPS (443) are open publicly for ingress.
- VM password authentication is disabled; only the supplied public SSH key is installed. No private key is created, supplied to Terraform or stored in state.
- Terraform state, plans and variable files are git-ignored. Offline validation and tests run without Azure credentials. The manual provisioning workflow uses an access-controlled `azurerm` remote state backend instead of local state. The temporary test deployment was destroyed after validation.
- The VM is a single non-HA node for short-lived testing and is torn down immediately after an approved session.

## Kubernetes cluster controls

- The Ansible playbook targets Ubuntu 24.04 over SSH with key authentication; inventory and private keys stay git-ignored. It never opens ports or changes the Azure NSG.
- Swap is disabled on disk and at runtime, required kernel modules/sysctls are applied, containerd uses systemd cgroups, and Kubernetes packages are pinned and held (`v1.34.0`).
- The kubeadm API certificate includes the VM public IP so the admin kubeconfig works through the restricted 6443 rule. Kubeconfigs are `0600`; the Calico manifest is pinned with a SHA-256 checksum.
- The single-node control-plane taint is removed so workloads can schedule. This is a documented single-node tradeoff; the cluster has no high availability.
- Syntax, template rendering and `kubeadm config validate` checks run offline; the temporary Azure VM was destroyed after testing.

## Kubernetes deployment controls

- The Helm chart creates dedicated `cloudcrate-api` and `cloudcrate-worker` ServiceAccounts with separate ClusterRoles/ClusterRoleBindings. The API role has no write verbs; the worker role is cluster-scoped by necessity for dynamic per-environment namespaces, and ownership checks happen in the application gateway before deletion/restart.
- API, worker and dashboard containers run as non-root (UID 1654, 1654 and 101), with read-only root filesystems, `allowPrivilegeEscalation: false`, all capabilities dropped and `RuntimeDefault` seccomp where configured; PostgreSQL runs non-root UID/GID 70.
- Secrets are injected through environment variables from a chart-managed Secret or a pre-created `secrets.existingSecret`; chart defaults contain a clearly documented development-only operator key/password and are not suitable for shared deployments. No Secret values are rendered into ConfigMaps or committed to git.
- The worker's database-wait init container uses the PostgreSQL image only to wait for `pg_isready` before application startup; no database credentials are passed to non-application init processes beyond environment variables needed for the connection probe.
- ingress-nginx terminates HTTP (TLS is not enabled by default) and routes only host-matched dashboard/environment hosts. Environment namespaces retain restricted Pod Security, ResourceQuota, LimitRange and default-deny NetworkPolicy (Calico enforces policy).

## CI/CD controls

- All workflows declare explicit least-privilege `permissions`, use `concurrency` controls, avoid `pull_request_target` and do not expose repository secrets to pull requests.
- CI uses the repository's containerized test paths and offline Terraform/Ansible validation; it runs no Azure login, Terraform apply or cloud provisioning.
- Azure provisioning runs only through the manual `azure-provision.yml` workflow under the protected `azure-provision` environment. It grants `id-token: write` for short-lived GitHub OIDC federation to an Azure app registration with an environment-scoped federated credential, stores no Azure client secret, runs only on `workflow_dispatch`, serializes runs with concurrency, and verifies Terraform-before-Ansible ordering. The temporary SSH key, inventory, known-hosts and kubeconfig are `0600` runner-local files discarded with the job; only Terraform public outputs and a secret-free summary are exposed. There is no destroy workflow.
- Image publishing runs after CI succeeds on `main`, or directly on `v*.*.*` tags and manual dispatch, and requires `packages: write`; it logs in to GHCR with the short-lived `GITHUB_TOKEN`, not a stored registry password.
- Deployment runs automatically after image publishing on `main` only when repository variable `CLOUDRATE_AUTO_DEPLOY_ENABLED=true`, and also supports manual dispatch. It is gated by the protected `azure-test` GitHub environment; remove required reviewers for unattended runs or keep them for approval-gated deployments. Kubeconfig is base64-decoded into a `0600` temporary file; operator key hash, database password and optional external connection string come from environment Secrets and are written to Kubernetes Secrets via `kubectl --dry-run=client | kubectl apply`, not committed.
- The deploy workflow never runs Terraform or Azure provisioning commands; the existing-cluster kubeconfig must grant only the intended deployment scope. Optional GHCR pull credentials are supplied via Secrets and stored as a docker-registry Kubernetes Secret. Automatic deployment uses the exact `sha-<short>` image tag for the triggering commit rather than `latest`.
- All external GitHub Actions are pinned to full 40-character commit SHAs and enforced by `scripts/verify-ci.sh` and `scripts/verify-security.sh`; `verify-ci.sh` also rejects Azure login actions, Azure client secrets and push/pull-request provisioning triggers in the provisioning workflow. Image signing, SBOM and vulnerability scanning are not yet implemented.

## Security review and hardening

- `scripts/verify-security.sh` runs offline checks for pinned Actions, least-privilege workflow permissions, secret/state ignore rules, non-root container images, nginx headers/CSP, API cookie/rate-limit/forwarded-header controls, controller authorization, environment workload hardening, Helm secret/config controls, Terraform NSG restrictions, Ansible checksum pinning and private-key material. It runs in the CI Helm job.
- Login rate limiting is partitioned per client IP; `X-Forwarded-For`/`X-Forwarded-Proto` are processed with `ForwardLimit = 1` and cleared known networks/proxies so the nginx-appended client address is used. The API must remain internal (ClusterIP/loopback), not directly exposed to untrusted networks.
- `CloudCrate:Auth:CookieSecurePolicy` supports `SameAsRequest`, `Always` and `None`; production TLS deployments should set `Always`. The Helm chart exposes `config.auth.cookieSecurePolicy`.
- `.gitignore` now also ignores `*.tfvars` broadly; the security check scans source/config files for private key material (excluding test fixtures).
- Full findings, accepted risks and the monitoring decision are recorded in [security-review.md](security-review.md).

## Known limitations

- Single shared operator identity; no per-user authorisation or OIDC.
- Environment URLs are HTTP-only (no TLS/cert-manager); set `CookieSecurePolicy=Always` when TLS is enabled.
- Environment hostnames depend on nip.io DNS.
- Environment NetworkPolicy ingress currently allows the application port from any namespace; this is an accepted risk because the kubeadm ingress-nginx topology uses `hostNetwork` and cannot be matched by a namespace selector. Future hardening should narrow this to the ingress namespace or move ingress-nginx off host networking.
- Helm chart defaults contain a known development operator key hash and database password; production installs must use `secrets.existingSecret`. A fail-closed chart guard is future work.
- Single-node cluster has no high availability; local-path storage is lost if the node fails.
- No image signing, SBOM or vulnerability scanning; base images are tag-pinned, not digest-pinned.
- Prometheus/Grafana and the `/metrics` endpoint are deferred; baseline observability uses `/health`, `/ready`, Kubernetes probes, `/api/info`, logs and activity history.
