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
import subprocess
import sys
import tempfile
from pathlib import Path

import yaml

root = Path(sys.argv[1])
workflows_dir = root / ".github" / "workflows"


def fail(message: str) -> None:
    raise SystemExit(f"CI verification failed: {message}")


def load(name: str) -> dict:
    path = workflows_dir / name
    if not path.is_file():
        fail(f"missing workflow {name}")
    try:
        data = yaml.safe_load(path.read_text())
    except yaml.YAMLError as exc:
        fail(f"{name} is not valid YAML: {exc}")
    if not isinstance(data, dict):
        fail(f"{name} did not parse as a mapping")
    return data


def trigger(data: dict) -> dict:
    value = data.get("on", data.get(True))
    if isinstance(value, str):
        return {value: None}
    if isinstance(value, list):
        return {item: None for item in value}
    if isinstance(value, dict):
        return value
    fail("workflow is missing an 'on' trigger")
    raise AssertionError


def jobs(data: dict) -> dict:
    result = data.get("jobs")
    if not isinstance(result, dict) or not result:
        fail("workflow is missing jobs")
    return result


def steps(job: dict) -> list[dict]:
    result = job.get("steps")
    if not isinstance(result, list) or not result:
        fail(f"job {job.get('name', '?')} is missing steps")
    return result


def step_uses(job: dict) -> list[str]:
    return [step["uses"] for step in steps(job) if "uses" in step]


def run_text(job: dict) -> str:
    return "\n".join(step.get("run", "") for step in steps(job))


def find_step(job: dict, marker: str) -> dict:
    for step in steps(job):
        if marker in step.get("name", "") or marker in step.get("uses", ""):
            return step
    fail(f"job {job.get('name', '?')} has no step matching {marker!r}")
    raise AssertionError


expected = {"ci.yml", "publish-images.yml", "deploy.yml"}
actual = {path.name for path in workflows_dir.glob("*.yml")}
if actual != expected:
    fail(f"expected workflows {sorted(expected)}, found {sorted(actual)}")

for path in sorted(workflows_dir.glob("*.yml")):
    data = load(path.name)
    triggers = trigger(data)
    if "pull_request_target" in triggers:
        fail(f"{path.name} must not use pull_request_target")
    permissions = data.get("permissions")
    if not isinstance(permissions, dict):
        fail(f"{path.name} must declare explicit top-level permissions")
    if permissions.get("write-all") or permissions.get("contents") == "write":
        fail(f"{path.name} has overly broad permissions")
    for job_name, job in jobs(data).items():
        if not job.get("runs-on"):
            fail(f"{path.name}:{job_name} is missing runs-on")
        for step in steps(job):
            if "uses" in step and "run" in step:
                fail(f"{path.name}:{job_name} has a step with both uses and run")
            if "uses" not in step and "run" not in step:
                fail(f"{path.name}:{job_name} has a step with neither uses nor run")
            if "uses" in step and not re.fullmatch(r"[^@\s]+@[0-9a-f]{40}", step["uses"]):
                fail(f"{path.name}:{job_name} action {step['uses']!r} must be pinned to a full 40-character commit SHA")
        for script in [step.get("run", "") for step in steps(job)]:
            if not script:
                continue
            sanitized = re.sub(r"\$\{\{.*?\}\}", "placeholder", script, flags=re.S)
            with tempfile.NamedTemporaryFile("w", suffix=".sh", delete=False) as handle:
                handle.write(sanitized)
                temp_path = Path(handle.name)
            try:
                result = subprocess.run(
                    ["bash", "-n", str(temp_path)],
                    text=True,
                    capture_output=True,
                    check=False,
                )
                if result.returncode != 0:
                    fail(f"{path.name}:{job_name} has invalid shell syntax: {result.stderr.strip()}")
            finally:
                temp_path.unlink(missing_ok=True)

# CI workflow
ci = load("ci.yml")
ci_triggers = trigger(ci)
if not {"push", "pull_request", "workflow_dispatch"} <= set(ci_triggers):
    fail("ci.yml must run on push, pull_request and workflow_dispatch")
if ci.get("permissions") != {"contents": "read"}:
    fail("ci.yml must be read-only (contents: read)")
ci_jobs = jobs(ci)
expected_ci_jobs = {
    "backend",
    "frontend",
    "helm",
    "infrastructure",
    "ansible",
    "container-images",
}
if set(ci_jobs) != expected_ci_jobs:
    fail(f"ci.yml jobs are {sorted(ci_jobs)}, expected {sorted(expected_ci_jobs)}")

backend = ci_jobs["backend"]
if "./scripts/test-backend.sh" not in run_text(backend):
    fail("ci.yml backend job must run ./scripts/test-backend.sh")

frontend = ci_jobs["frontend"]
frontend_text = run_text(frontend)
for command in ("npm ci", "npm test -- --watch=false", "npm run build", "npx prettier --check"):
    if command not in frontend_text:
        fail(f"ci.yml frontend job is missing {command!r}")
if not any("setup-node" in use for use in step_uses(frontend)):
    fail("ci.yml frontend job must set up Node.js")
if frontend.get("defaults", {}).get("run", {}).get("working-directory") != "frontend/cloudcrate-dashboard":
    fail("ci.yml frontend job must run in the dashboard workspace")

helm = ci_jobs["helm"]
helm_text = run_text(helm)
for command in ("./scripts/verify-ci.sh", "./scripts/verify-helm.sh", "./scripts/verify-security.sh"):
    if command not in helm_text:
        fail(f"ci.yml helm job is missing {command!r}")
if not any("setup-helm" in use for use in step_uses(helm)):
    fail("ci.yml helm job must set up Helm")

infra = ci_jobs["infrastructure"]
infra_text = run_text(infra)
for command in ("terraform fmt", "terraform init -backend=false", "terraform validate", "terraform test"):
    if command not in infra_text:
        fail(f"ci.yml infrastructure job is missing {command!r}")
if "terraform apply" in infra_text or "az login" in infra_text:
    fail("ci.yml must not apply Terraform or authenticate to Azure")

ansible = ci_jobs["ansible"]
if "--syntax-check site.yml" not in run_text(ansible):
    fail("ci.yml ansible job must syntax-check site.yml")

images = ci_jobs["container-images"]
image_build = find_step(images, "image without publishing")
if "docker/build-push-action" not in image_build.get("uses", ""):
    fail("ci.yml container-images job must use docker/build-push-action")
if image_build.get("with", {}).get("push") is not False:
    fail("ci.yml container-images job must not push images")
matrix = images.get("strategy", {}).get("matrix", {}).get("include", [])
if {entry.get("name") for entry in matrix} != {"api", "worker", "dashboard", "sample-app"}:
    fail("ci.yml container-images matrix must cover api, worker, dashboard and sample-app")

# Publish workflow
publish = load("publish-images.yml")
publish_triggers = trigger(publish)
if "push" not in publish_triggers or "workflow_dispatch" not in publish_triggers:
    fail("publish-images.yml must run on push and workflow_dispatch")
if publish.get("permissions") != {"contents": "read", "packages": "write"}:
    fail("publish-images.yml permissions must be contents: read, packages: write")
publish_job = jobs(publish)["publish"]
publish_uses = step_uses(publish_job)
for action in (
    "docker/login-action",
    "docker/metadata-action",
    "docker/build-push-action",
):
    if not any(action in use for use in publish_uses):
        fail(f"publish-images.yml must use {action}")
publish_text = run_text(publish_job)
if "cloudcrate-${{ matrix.name }}" not in publish_text or "ghcr.io/" not in publish_text:
    fail("publish-images.yml must derive lowercase GHCR image names")
publish_build = find_step(publish_job, "Build and push")
if publish_build.get("with", {}).get("push") is not True:
    fail("publish-images.yml must push images")
if publish_build.get("with", {}).get("platforms") != "linux/amd64":
    fail("publish-images.yml must build linux/amd64 images")
publish_matrix = publish_job.get("strategy", {}).get("matrix", {}).get("include", [])
if {entry.get("name") for entry in publish_matrix} != {"api", "worker", "dashboard"}:
    fail("publish-images.yml matrix must cover api, worker and dashboard")
sample_publish = jobs(publish)["publish-sample-app"]
sample_publish_uses = step_uses(sample_publish)
for action in ("docker/login-action", "docker/build-push-action"):
    if not any(action in use for use in sample_publish_uses):
        fail(f"publish-images.yml sample-app job must use {action}")
sample_publish_text = run_text(sample_publish)
if "cloudcrate-sample-app" not in sample_publish_text or "ghcr.io/" not in sample_publish_text:
    fail("publish-images.yml must derive lowercase sample-app GHCR image names")
sample_publish_build = find_step(sample_publish, "Build and push sample-app")
if sample_publish_build.get("with", {}).get("push") is not True:
    fail("publish-images.yml sample-app job must push images")
if sample_publish_build.get("with", {}).get("platforms") != "linux/amd64":
    fail("publish-images.yml sample-app job must build linux/amd64 images")
if "APP_VERSION=${{ matrix.version }}" not in sample_publish_build.get("with", {}).get("build-args", ""):
    fail("publish-images.yml sample-app job must pass APP_VERSION")
sample_versions = sample_publish.get("strategy", {}).get("matrix", {}).get("version", [])
if set(sample_versions) != {"1.0.0", "1.1.0"}:
    fail("publish-images.yml sample-app matrix must cover catalog versions 1.0.0 and 1.1.0")

# Deploy workflow
deploy = load("deploy.yml")
deploy_triggers = trigger(deploy)
if set(deploy_triggers) != {"workflow_dispatch"}:
    fail("deploy.yml must be manual workflow_dispatch only")
inputs = deploy_triggers.get("workflow_dispatch", {}).get("inputs", {})
for required_input in ("dashboard_host", "environment_base_domain"):
    if not inputs.get(required_input, {}).get("required"):
        fail(f"deploy.yml input {required_input!r} must be required")
deploy_job = jobs(deploy)["deploy"]
if deploy_job.get("environment") != "azure-test":
    fail("deploy.yml must use the protected azure-test environment")
if deploy.get("permissions") != {"contents": "read"}:
    fail("deploy.yml must be read-only")
deploy_uses = step_uses(deploy_job)
if not any("setup-helm" in use for use in deploy_uses):
    fail("deploy.yml must set up Helm")
if not any("setup-kubectl" in use for use in deploy_uses):
    fail("deploy.yml must set up kubectl")
deploy_text = run_text(deploy_job)
for expected_text in (
    "KUBECONFIG_B64",
    "CLOUDRATE_OPERATOR_KEY_HASH",
    "create namespace",
    "create secret generic",
    "helm upgrade --install ingress-nginx",
    "helm upgrade --install \"$RELEASE\" helm/cloudcrate",
    "secrets.existingSecret",
    "images.api.repository",
    "images.dashboard.repository",
):
    if expected_text not in deploy_text:
        fail(f"deploy.yml is missing {expected_text!r}")
for forbidden in ("terraform ", "az login", "az vm", "az group"):
    if forbidden in deploy_text:
        fail(f"deploy.yml must not provision Azure resources ({forbidden!r})")

print("Workflow policy and shell syntax checks passed.")
PY
