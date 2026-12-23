#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

if ! command -v python3 >/dev/null 2>&1; then
  echo "Required tool 'python3' was not found in PATH." >&2
  exit 1
fi

python3 - "$ROOT_DIR" <<'PY'
from __future__ import annotations

import re
import sys
from pathlib import Path

import yaml

root = Path(sys.argv[1])


def fail(message: str) -> None:
    raise SystemExit(f"Security verification failed: {message}")


def read(relative: str) -> str:
    path = root / relative
    if not path.is_file():
        fail(f"missing {relative}")
    return path.read_text()


def require(relative: str, *needles: str) -> str:
    text = read(relative)
    for needle in needles:
        if needle not in text:
            fail(f"{relative} is missing required security control {needle!r}")
    return text


# Supply-chain: every external GitHub Action must be pinned to a full commit SHA.
for workflow in sorted((root / ".github" / "workflows").glob("*.yml")):
    data = yaml.safe_load(workflow.read_text())
    if not isinstance(data, dict):
        fail(f"{workflow.name} did not parse as a mapping")
    if "pull_request_target" in (data.get("on") or {}):
        fail(f"{workflow.name} must not use pull_request_target")
    permissions = data.get("permissions")
    if not isinstance(permissions, dict) or permissions.get("write-all"):
        fail(f"{workflow.name} must declare least-privilege permissions")
    for job_name, job in (data.get("jobs") or {}).items():
        for step in job.get("steps") or []:
            uses = step.get("uses")
            if uses and not re.fullmatch(r"[^@\s]+@[0-9a-f]{40}", uses):
                fail(f"{workflow.name}:{job_name} action {uses!r} is not pinned to a 40-character SHA")

# Repository hygiene: secrets, state, kubeconfigs and inventories stay ignored.
gitignore = read(".gitignore")
for pattern in (
    ".env",
    ".cloudcrate/",
    "*.pem",
    "*.key",
    "*.tfstate",
    "*.tfvars",
    "ansible/inventory.ini",
    "kubeconfig*",
):
    if pattern not in gitignore:
        fail(f".gitignore is missing secret/state protection {pattern!r}")

# Container runtime hardening.
for dockerfile in ("docker/api.Dockerfile", "docker/worker.Dockerfile", "sample-app/Dockerfile"):
    text = require(dockerfile, "USER $APP_UID", "DOTNET_EnableDiagnostics=0")
    if re.search(r"^\s*USER\s+(root|0)\s*$", text, flags=re.M):
        fail(f"{dockerfile} runs as root")
require("frontend/cloudcrate-dashboard/Dockerfile", "nginxinc/nginx-unprivileged")
if re.search(r"^\s*USER\s+(root|0)\s*$", read("frontend/cloudcrate-dashboard/Dockerfile"), flags=re.M):
    fail("dashboard Dockerfile runs as root")

# Dashboard edge security headers and narrow API proxy.
nginx = require(
    "frontend/cloudcrate-dashboard/nginx.conf",
    "server_tokens off;",
    "X-Content-Type-Options",
    "X-Frame-Options",
    "Referrer-Policy",
    "Content-Security-Policy",
    "script-src 'self'",
    "proxy_pass http://api:8080;",
)
if "unsafe-inline" in re.search(r"script-src[^;]*", nginx).group(0):
    fail("dashboard CSP allows unsafe-inline scripts")
if len(re.findall(r"proxy_pass\s+", nginx)) != 1:
    fail("dashboard nginx must proxy only the API upstream")

# API authentication, cookie, proxy and rate-limit controls.
program = require(
    "src/CloudCrate.Api/Program.cs",
    "options.Cookie.HttpOnly = true;",
    "options.Cookie.SameSite = SameSiteMode.Strict;",
    "options.Cookie.SecurePolicy = cookieSecurePolicy;",
    'options.AddPolicy("login"',
    "RateLimitPartition.GetFixedWindowLimiter",
    "app.UseForwardedHeaders();",
    "options.ForwardLimit = 1;",
)
if "AddFixedWindowLimiter" in program:
    fail("login limiter must be partitioned per client IP")
require(
    "src/CloudCrate.Api/Controllers/AuthController.cs",
    '[EnableRateLimiting("login")]',
    "[AllowAnonymous]",
)
for controller in sorted((root / "src" / "CloudCrate.Api" / "Controllers").glob("*.cs")):
    if controller.name == "AuthController.cs":
        continue
    text = controller.read_text()
    if "[Authorize]" not in text or "[AllowAnonymous]" in text:
        fail(f"{controller.name} must be authenticated and must not allow anonymous access")

# Environment workload hardening and ownership boundaries.
factory = require(
    "src/CloudCrate.Infrastructure/Kubernetes/KubernetesResourceFactory.cs",
    '["pod-security.kubernetes.io/enforce"] = "restricted"',
    "AutomountServiceAccountToken = false",
    "RunAsNonRoot = true",
    "AllowPrivilegeEscalation = false",
    "ReadOnlyRootFilesystem = true",
    'Capabilities = new V1Capabilities { Drop = ["ALL"] }',
    "Kind = \"NetworkPolicy\"",
)
if "NamespaceSelector = new V1LabelSelector()" not in factory:
    fail("environment NetworkPolicy ingress selector changed; review the isolation finding")

# Helm chart defaults and controls.
require(
    "helm/cloudcrate/values.yaml",
    "existingSecret:",
    "cookieSecurePolicy: SameAsRequest",
)
require(
    "helm/cloudcrate/templates/secret.yaml",
    "secrets.existingSecret",
    "CloudCrate__Auth__OperatorKeyHash",
)
require(
    "helm/cloudcrate/templates/rbac.yaml",
    "-api-reader",
    "-worker",
)
require(
    "helm/cloudcrate/templates/configmap.yaml",
    "CloudCrate__Auth__CookieSecurePolicy",
)

# Azure NSG and Ansible supply-chain controls.
network = require(
    "terraform/network.tf",
    'name                       = "AllowSshFromAdmin"',
    'name                       = "AllowKubernetesApiFromAdmin"',
    "source_address_prefixes    = var.admin_source_address_prefixes",
    'name                       = "AllowHttpFromInternet"',
    'name                       = "AllowHttpsFromInternet"',
)
if "0.0.0.0/0" in network or "::/0" in network:
    fail("Terraform NSG must not open management ports to the internet")
variables = require("terraform/variables.tf", "0.0.0.0/0", "::/0")
if "must not allow 0.0.0.0/0" not in variables:
    fail("Terraform admin CIDR validation must reject 0.0.0.0/0")
require(
    "ansible/roles/kubeadm/tasks/network.yml",
    'checksum: "{{ calico_manifest_checksum }}"',
)
require("ansible/roles/kubeadm/defaults/main.yml", 'calico_manifest_checksum: "sha256:')

# No private key material committed in source/config files.
excluded_dirs = {".git", "node_modules", "bin", "obj", "dist", ".angular", ".cloudcrate", ".terraform", "tests"}
for path in root.rglob("*"):
    if not path.is_file() or any(part in excluded_dirs for part in path.parts):
        continue
    if path.suffix.lower() in {".png", ".jpg", ".jpeg", ".gif", ".ico", ".woff", ".woff2", ".ttf", ".dll", ".exe", ".zip", ".tgz"}:
        continue
    try:
        content = path.read_text(errors="ignore")
    except OSError:
        continue
    if re.search(r"-----BEGIN [A-Z ]*PRIVATE KEY-----", content):
        fail(f"possible private key material in {path.relative_to(root)}")

print("Security control checks passed.")
PY
