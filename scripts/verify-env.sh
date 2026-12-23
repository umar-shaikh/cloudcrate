#!/usr/bin/env bash
set -euo pipefail

# Read-only development environment check. Does not install anything or run Docker containers.

check_tool() {
  local name="$1"
  local required_stage="$2"
  if command -v "$name" >/dev/null 2>&1; then
    printf '%-12s present  (%s)\n' "$name" "$required_stage"
  else
    printf '%-12s MISSING  (%s)\n' "$name" "$required_stage"
  fi
}

echo "CloudCrate development environment"
echo "----------------------------------"
check_tool docker "required for backend builds, Compose, images"
check_tool kind "required for disposable local Kubernetes integration"
check_tool node "optional local frontend development (Docker image is canonical)"
check_tool npm "optional local frontend development"
check_tool ansible "used from Phase 8 for VM configuration; run only on an approved VM"
check_tool terraform "validated offline from Phase 7; plan/apply only with approval"
check_tool kubectl "required for Kubernetes operations"
check_tool helm "required for CloudCrate and ingress chart deployment"
check_tool az "required before Azure provisioning (explicit approval only)"
check_tool git "required"

if command -v docker >/dev/null 2>&1; then
  if docker info >/dev/null 2>&1; then
    echo "Docker daemon: reachable"
  else
    echo "Docker daemon: NOT reachable"
  fi
fi

echo
echo "No Azure resources are provisioned by this script or any Phase 1 script."
