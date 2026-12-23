# Azure Terraform infrastructure

> Status: Terraform configuration is complete. It was used for a temporary Azure test deployment and the resource group was destroyed afterward. No Azure resources are currently deployed.

## Scope

Terraform creates the base Azure infrastructure for one short-lived Ubuntu 24.04 LTS virtual machine:

- resource group, virtual network, subnet and subnet NSG association;
- network security group with inbound rules:
  - TCP 22 (SSH) and TCP 6443 (Kubernetes API) from `admin_source_address_prefixes` only;
  - TCP 80 and TCP 443 from the internet for dashboard and environment ingress;
- static Standard public IP and network interface;
- single Ubuntu 24.04 LTS VM with SSH-key-only authentication and a managed OS disk.

Terraform does not install Kubernetes, deploy CloudCrate, or create application secrets. The VM is intentionally single-node with no high availability. See [terraform.md](terraform.md) for inputs, validation, preflight checks, outputs and teardown verification.

## Operating rules

- `location` and `vm_size` are required variables with no defaults; availability and cost must be checked immediately before provisioning.
- `admin_source_address_prefixes` and `ssh_public_key` are required; SSH and the Kubernetes API are never opened to `0.0.0.0/0`.
- No `terraform plan` or `terraform apply` is run without explicit user approval.
- State, plans and `terraform.tfvars` remain git-ignored; only the provider lock file is tracked.
- No private SSH keys are passed to Terraform or stored in state.
