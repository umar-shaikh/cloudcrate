# Azure Terraform Infrastructure

> Status: configuration complete and validated locally. The configuration was applied for a temporary Azure test deployment that has since been destroyed. State and variable files remain local and git-ignored.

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
- Keep private SSH keys on the administrator machine. Only the public key is supplied to Terraform.
- `.gitignore` excludes `.terraform/`, local state, plans and `*.tfvars`; do not force-add them.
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

Only after the user explicitly approves provisioning:

```bash
cd terraform
terraform init -input=false
terraform plan -out=cloudcrate.tfplan
terraform apply cloudcrate.tfplan
terraform output
```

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

After verifying deletion, remove local Terraform state and plan files if the deployment is finished for good (`rm -f terraform/terraform.tfstate* terraform/cloudcrate.tfplan`). Offline validation and tests do not require Azure credentials.
