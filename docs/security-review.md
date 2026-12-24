# Security Review

> Status: completed 2026-12-22. This review covered the application, Kubernetes manifests, Helm chart, CI/CD workflows, Terraform/Ansible configuration and local development topology. The review itself did not provision Azure resources or trigger a GitHub Actions run.

## Scope and method

- Manual review of API authentication/authorization, cookie and proxy handling, input validation, Kubernetes RBAC/ownership checks, environment workload manifests, Helm defaults, container images, nginx headers, Terraform NSG rules, Ansible bootstrap and GitHub Actions workflows.
- Automated checks added in `scripts/verify-security.sh` and integrated into the CI Helm job; existing backend, Helm and workflow checks were rerun.
- Findings are classified as **Fixed**, **Accepted risk** (documented with rationale and future mitigation) or **Deferred** (out of scope for this review).

## Findings and remediation

| ID | Severity | Finding | Status | Resolution / rationale |
|---|---|---|---|---|
| SR-01 | Medium | GitHub Actions used mutable major-version tags, allowing upstream tag movement to change executed code. | **Fixed** | All external actions in `.github/workflows/*.yml` are pinned to full 40-character commit SHAs with version comments. `scripts/verify-ci.sh` and `scripts/verify-security.sh` reject unpinned actions. |
| SR-02 | Medium | Login rate limiting used one global fixed window, so one client could exhaust the limit for all operators. | **Fixed** | `Program.cs` now uses a per-client-IP partitioned fixed-window limiter (`RateLimitPartition.GetFixedWindowLimiter`). Forwarded headers are processed with `ForwardLimit = 1` and cleared known networks/proxies so the nginx-appended client IP is used. An integration test verifies separate client partitions, `429 rate_limited` responses and the `Secure` cookie policy. |
| SR-03 | Medium | Cookie `SecurePolicy` was hardcoded to `SameAsRequest`, with no way to require HTTPS cookies behind TLS termination. | **Fixed** | Added `CloudCrate:Auth:CookieSecurePolicy` (`SameAsRequest`, `Always`, `None`), defaulting to `SameAsRequest` for local HTTP. The Helm chart and appsettings expose it; production TLS deployments should set `Always`. The integration test verifies `Secure`, `HttpOnly` and `SameSite=Strict` with `Always`. |
| SR-04 | Medium | Environment NetworkPolicies allow ingress to the application port from any namespace, so pods in another namespace could connect directly to an environment pod. | **Accepted risk** | Environment namespaces remain restricted Pod Security, non-root/read-only, no service-account token, egress DNS-only, and externally reachable only through ingress-nginx. Restricting ingress to the ingress-nginx namespace would break the kubeadm `hostNetwork` ingress-nginx topology because host-network traffic does not match a namespace selector. Future hardening: move kubeadm ingress-nginx to a non-host-network topology or add a configurable ingress namespace/peer policy. |
| SR-05 | Medium | Helm chart defaults contain a known development operator key hash and database password. | **Accepted risk** | Defaults are explicitly local-only, documented in `values.yaml`, `NOTES.txt`, `docs/kubernetes.md` and `docs/security.md`; production installs must supply `secrets.existingSecret`. A fail-closed chart guard is a future improvement. |
| SR-06 | Low | Dashboard/environment URLs are HTTP-only and depend on nip.io; no TLS/cert-manager. | **Accepted risk** | Documented limitation for the short-lived test topology. When TLS is added, set `config.environmentUrl.scheme=https`, port `443`, ingress TLS and `config.auth.cookieSecurePolicy=Always`. |
| SR-07 | Low | Images are not signed, no SBOM/vulnerability scan, and base images use tags rather than digests. | **Deferred** | Supply-chain signing/scanning is outside this review's scope; workflows use GHCR with `GITHUB_TOKEN` and least-privilege permissions. Add digest pinning and scanning before a production release. |
| SR-08 | Low | Single shared operator identity; no OIDC or per-user authorization. | **Accepted risk** | Explicit product decision (ADR-007); documented in `docs/security.md`. |
| SR-09 | Low | Worker ClusterRole has cluster-wide namespace/workload permissions. | **Accepted risk** | Required because environment namespaces are dynamic; the gateway verifies CloudCrate ownership labels before mutation/deletion and the API identity remains read-only. |
| SR-10 | Info | API trusts `X-Forwarded-For`/`X-Forwarded-Proto` from the internal proxy with cleared known networks/proxies. | **Accepted risk** | API is exposed only through nginx/ClusterIP (Compose binds loopback; Kubernetes Service is internal). `ForwardLimit = 1` uses the proxy-appended client address. Do not expose the API directly to untrusted networks without configuring trusted proxies. |
| SR-11 | Info | Monitoring stack and `/metrics` endpoint are not implemented. | **Deferred** | The host has about 3.7 GiB RAM and no VM headroom was measured; Prometheus/Grafana would consume resources needed for the platform. Baseline observability is `/health`, `/ready`, Kubernetes probes, `/api/info`, structured logs and activity history. Revisit `/metrics` and a lightweight stack after VM sizing is measured. |

## Implemented hardening summary

- **Supply chain:** all GitHub Actions pinned to full commit SHAs; `verify-ci.sh` and `verify-security.sh` enforce pinning; no `pull_request_target`; explicit least-privilege permissions. CI and deployment workflows do not provision Azure; a manual-only protected provisioning workflow later added in ADR-018 uses GitHub OIDC without stored Azure client secrets.
- **Authentication:** PBKDF2-SHA256 operator key hash required at startup; per-client-IP login rate limit; `HttpOnly`, `SameSite=Strict` cookie; configurable `SecurePolicy`; forwarded headers limited to one hop.
- **Kubernetes:** API read-only ClusterRole; worker-only mutations with ownership checks; restricted Pod Security labels; non-root/read-only containers; dropped capabilities; `RuntimeDefault` seccomp; no service-account token in environment pods; quota/limit range; default-deny egress with DNS-only allowance.
- **Edge:** nginx-unprivileged dashboard; strict CSP without `unsafe-inline` scripts; frame/MIME/referrer headers; only `/api/` proxied to the API.
- **Infrastructure:** NSG restricts SSH/6443 to administrator CIDRs and exposes only 80/443 publicly; SSH-key-only VM; Terraform state/tfvars/plans ignored; Calico manifest checksum-pinned.
- **Repository hygiene:** `.gitignore` protects `.env`, keys, kubeconfigs, Terraform state and `*.tfvars`; `verify-security.sh` scans for private key material outside test fixtures.

## Verification

```bash
./scripts/test-backend.sh
./scripts/verify-ci.sh
./scripts/verify-helm.sh
./scripts/verify-security.sh
```

Results:

- Backend: **47 unit tests** and **30 integration tests** passed, including the new rate-limit/cookie-policy test.
- Workflow policy and shell syntax: passed.
- Helm lint/render assertions: passed.
- Security control checks: passed.
- The review itself did not provision Azure resources, run Terraform apply or trigger GitHub Actions.

## Remaining limitations

See [security.md](security.md) for the current control summary and accepted limitations. The main open items are TLS/cert-manager, environment NetworkPolicy ingress narrowing, fail-closed Helm secret defaults, image signing/SBOM/scanning, OIDC/per-user authorization, and monitoring/`/metrics`.
