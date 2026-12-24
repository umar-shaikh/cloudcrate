# Azure Terraform Infrastructure

> Status: configuration complete and validated locally. The configuration was applied for a temporary Azure test deployment that has since been destroyed. The `azurerm` remote backend is configured for the manual GitHub Actions provisioning workflow; local state/variable files remain git-ignored. No Azure resources are currently deployed.

The configuration creates a small, single-VM Azure test environment for CloudCrate. It provisions only the base infrastructure needed before Ansible configures kubeadm and the cluster:

- one resource group, virtual network and subnet;
- a network security group restricting SSH (22) and the Kubernetes API (6443) to approved administrator CIDRs, while allowing HTTP (80) and HTTPS (443) for dashboard and environment ingress;
- one static Standard public IP and network interface;
- one Ubuntu 24.04 LTS virtual machine with SSH-key-only authentication.

Terraform does not install Kubernetes, deploy CloudCrate, or create application secrets. The VM has no high availability and is intended for a short-lived test session only.

## Safety rules

- Never run `terraform apply` or provision Azure resources without explicit user approval. Do not run subscription-backed `terraform plan` until an approved provisioning session.
- Confirm region and VM size availability and current pricing immediately before any approved provisioning session.
- Do not assume free-tier eligibility, SKU availability or any monthly cost.
- Keep private SSH keys on the administrator machine. Only the public key is supplied to Terraform; the provisioning workflow writes its temporary key with `0600` permissions and discards it when the job ends.
- `.gitignore` excludes `.terraform/`, local state, plans and `*.tfvars`; do not force-add them. With the configured remote backend, state is stored in an access-controlled Azure Storage container rather than in git.
- The manual `Provision Azure cluster` workflow uses GitHub OIDC and the protected `azure-provision` environment. Do not add Azure client secrets or scheduled/push provisioning triggers.
- Tear down immediately after the approved test session and verify the resource group and billable resources are gone.

## Required inputs

`location` and `vm_size` deliberately have no defaults (ADR-003). The SSH public key and allowed administrator CIDRs are also required so the configuration cannot be applied accidentally with `0.0.0.0/0` SSH access.

| Variable | Required | Purpose |
|---|---|---|
| `location` | Yes | Azure region, chosen after checking availability and price |
| `vm_size` | Yes | Azure `Standard_*` VM SKU, chosen after checking availability and price |
| `ssh_public_key` | Yes | OpenSSH public key installed for the admin user |
| `admin_source_address_prefixes` | Yes | List of CIDRs allowed to reach SSH and port 6443; use `<public-ip>/32` |
| `name_prefix` | No | Resource-name prefix, default `cloudcrate` |
| `admin_username` | No | Ubuntu admin user, default `cloudcrate` |
| `os_disk_size_gb` | No | OS disk size, default `64` GiB |
| `os_disk_type` | No | Disk type, default `StandardSSD_LRS` |
| `vnet_address_space` | No | VNet CIDR, default `["10.10.0.0/16"]` |
| `subnet_address_prefixes` | No | Subnet CIDR, default `["10.10.1.0/24"]` |
| `tags` | No | Additional Azure tags |

## Remote state and manual GitHub OIDC provisioning

`terraform/versions.tf` declares `backend "azurerm" {}` with no embedded storage names. The manual `Provision Azure cluster` workflow (`.github/workflows/azure-provision.yml`) supplies the backend settings at `terraform init` time and uses GitHub OIDC (`ARM_USE_OIDC=true`, `ARM_CLIENT_ID`/`ARM_TENANT_ID`/`ARM_SUBSCRIPTION_ID`, and forwarded `ARM_OIDC_REQUEST_TOKEN`/`ARM_OIDC_REQUEST_URL` from the job's `id-token: write` token request environment) so no Azure client secret is stored in GitHub.

One-time setup before the first workflow run:

1. Create a remote-state resource group, Storage account and container. Keep this separate from the short-lived CloudCrate resource group. State contains infrastructure metadata (not private keys), but it must still be access-controlled.
2. Create an Azure app registration and grant its service principal:
   - permission to create the test resource group, network and VM resources in the intended subscription (for example, tightly scoped Contributor or a custom role); and
   - `Storage Blob Data Contributor` on the remote-state Storage account/container.
3. Add a **federated credential** of type **GitHub Actions environment** named `azure-provision`. Its subject must be `repo:umar-shaikh/cloudcrate:environment:azure-provision`; because the job declares `environment: azure-provision`, the OIDC token uses the environment subject rather than a branch subject. Update the subject if the repository is renamed.
4. Configure the protected `azure-provision` GitHub environment:
   - Secrets: `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `AZURE_SSH_PRIVATE_KEY` (raw unencrypted OpenSSH private key; the workflow derives the matching public key and fails if the key is invalid).
   - Environment or repository variables: `TF_STATE_RESOURCE_GROUP`, `TF_STATE_STORAGE_ACCOUNT`, `TF_STATE_CONTAINER`; optional `TF_STATE_KEY` (default `cloudcrate.tfstate`).
   - Repository variable: optional `CLOUDRATE_PROVISION_RUNNER` (default `ubuntu-latest`); use repository scope so the job's `runs-on` can read it.
   - If using `CLOUDRATE_PROVISION_RUNNER`, ensure the self-hosted runner has Bash, Python 3, OpenSSH client tools (`ssh-keygen`, `ssh-keyscan`, `scp`), `curl` and enough disk for Ansible/Terraform. The workflow installs Python, Terraform, kubectl and `ansible-core==2.20.1` via pinned setup actions.

The workflow is manual-only (`workflow_dispatch`) and serialized with concurrency group `azure-provision`. It accepts `location`, `vm_size` and comma-separated `admin_source_address_prefixes` plus optional `name_prefix` and `admin_username`. Confirm availability and price before dispatch; no region or SKU defaults are supplied. It:

1. Validates required secrets/variables and derives the SSH public key.
2. Determines the runner's public IPv4 address and appends `<runner-ip>/32` to the supplied admin CIDRs for the Terraform NSG, which is required for the runner's SSH/kubectl verification.
3. Runs `terraform fmt -recursive -check`, `terraform init` with `-backend-config` (Azure AD data-plane auth enabled with `use_azuread_auth=true`), `terraform validate`, `terraform plan` and `terraform apply` against remote state.
4. Reads the `public_ip_address` and `resource_group_name` outputs, installs Ansible, scans the VM host key, writes temporary `0600` inventory and SSH key files, and runs `ansible-playbook -i "$ANSIBLE_INVENTORY" site.yml`.
5. Copies the admin kubeconfig to a `0600` temporary file and verifies `kubectl get nodes`; it then discards temporary files and writes a summary without secrets.

There is no destroy workflow. Teardown remains an explicit approved operation using `terraform destroy` with the same backend settings or resource-group deletion, followed by verification. Delete the remote-state blob only when the deployment is permanently finished. A GitHub-hosted provisioning runner's egress address is ephemeral, so later automatic deployment still needs a runner that can reach port 6443 (normally self-hosted) or an explicit NSG/CIDR plan.

## Local validation (no Azure access)

```bash
terraform -chdir=terraform fmt -recursive -check
terraform -chdir=terraform init -backend=false -input=false
terraform -chdir=terraform validate
terraform -chdir=terraform test
```

`terraform init -backend=false` downloads the pinned `hashicorp/azurerm` provider into the git-ignored `terraform/.terraform/` directory and writes `terraform/.terraform.lock.hcl` for version pinning. Validation and mock-provider tests do not authenticate to Azure or create resources. No `terraform.tfvars` is needed for offline validation.

## Availability and cost check (before an approved apply)

Run these read-only Azure CLI checks immediately before requesting approval:

```bash
LOCATION="eastus"            # replace with the chosen region
VM_SIZE="Standard_B2s"       # replace with the chosen SKU

az account show --output table
az vm list-skus --location "$LOCATION" --resource-type virtualMachines --size "$VM_SIZE" --all \
  --query "[].{name:name,zones:zones,restrictions:restrictions}" --output table
az vm list-usage --location "$LOCATION" --output table
```

Confirm the SKU appears without restricting `restrictions`, the subscription has enough regional vCPU/quota, and estimate current compute, OS disk, static public IP and egress costs in the Azure portal pricing calculator before applying.

Inside an approved provisioning session, copy the example and fill in the confirmed values:

```bash
cp terraform/terraform.tfvars.example terraform/terraform.tfvars
# Edit terraform/terraform.tfvars with the confirmed region, SKU, public key and admin /32 CIDR.
```

## Plan and apply (explicit approval required)

Only after the user explicitly approves provisioning. The preferred path is dispatching the manual `Provision Azure cluster` workflow above. For a local CLI fallback, initialize the same remote backend explicitly:

```bash
cd terraform
export TF_STATE_RESOURCE_GROUP="<state-resource-group>"
export TF_STATE_STORAGE_ACCOUNT="<state-storage-account>"
export TF_STATE_CONTAINER="<state-container>"
export TF_STATE_KEY="${TF_STATE_KEY:-cloudcrate.tfstate}"
terraform init -input=false \
  -backend-config="resource_group_name=$TF_STATE_RESOURCE_GROUP" \
  -backend-config="storage_account_name=$TF_STATE_STORAGE_ACCOUNT" \
  -backend-config="container_name=$TF_STATE_CONTAINER" \
  -backend-config="key=$TF_STATE_KEY" \
  -backend-config="use_azuread_auth=true"
terraform plan -out=cloudcrate.tfplan
terraform apply cloudcrate.tfplan
terraform output
```

Local CLI authentication must supply your own Azure credentials; do not use `-backend=false` for an apply with deployed infrastructure unless you intentionally accept local state. The workflow uses OIDC and does not store credentials.

Useful outputs:

- `resource_group_name`
- `vm_name`
- `public_ip_address`
- `private_ip_address`
- `ssh_command`

The configuration opens ports 22 and 6443 only to `admin_source_address_prefixes`; ports 80 and 443 are open to the internet for ingress. Ansible uses the public IP and SSH key to install and configure the single-node kubeadm cluster. The plan file is git-ignored.

## Teardown and verification

Either destroy through Terraform or delete the resource group directly if a partial apply failed. After teardown, verify the resource group no longer exists and no tagged billable resources remain:

```bash
RG="$(terraform -chdir=terraform output -raw resource_group_name)"
terraform -chdir=terraform destroy

az group exists --name "$RG"
az resource list --tag project=CloudCrate \
  --query "[?type=='Microsoft.Network/publicIPAddresses' || type=='Microsoft.Compute/disks' || type=='Microsoft.Network/networkInterfaces'].{name:name,type:type,rg:resourceGroup}" \
  --output table
```

If the resource group still exists, inspect remaining resources and wait for or retry deletion:

```bash
az resource list --resource-group "$RG" --output table
az group delete --name "$RG" --yes --no-wait
```

After verifying deletion, remove local plan files if finished (`rm -f terraform/cloudcrate.tfplan`). With remote state, destroy through the configured backend or delete the resource group and then remove the remote state blob when the deployment is permanently finished. Offline validation and tests do not require Azure credentials.
