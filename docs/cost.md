# Cost and Azure Lifecycle

## Rules

- Develop and validate locally first (Docker Compose and lightweight Kind).
- Never run `terraform apply` or provision Azure resources without explicit user approval. Do not run subscription-backed `terraform plan` until an approved provisioning session.
- Do not assume Azure free-tier eligibility or assume any VM SKU is available.
- Determine VM size and region immediately before provisioning after checking practical availability and current pricing.
- Keep Azure testing short-lived and tear down immediately after the test session.
- Verify resource group deletion and check for leftover public IPs, disks and NICs.

## Cost notes

No SKU or monthly cost is assumed in this document. Before any approved provisioning session, present a concrete estimate covering compute, OS disk, static public IP and egress based on the selected region and VM size at that time. Deallocated VMs may still incur disk and public IP charges, so short-lived tests are torn down entirely rather than merely stopped.

## Terraform status

The Azure Terraform configuration lives in `terraform/`, with the operating guide in [terraform.md](terraform.md). A manual-only GitHub OIDC workflow can apply Terraform and run Ansible after explicit approval, using remote state in Azure Storage. A temporary test deployment was provisioned and later destroyed. Always verify the resource group and tagged resources are gone after teardown.

## Teardown verification

Use the deployment's resource group name from `terraform -chdir=terraform output -raw resource_group_name`:

```bash
RG="$(terraform -chdir=terraform output -raw resource_group_name)"
terraform -chdir=terraform destroy

# Resource group must no longer exist.
az group exists --name "$RG"

# Check for leftover public IPs, disks or NICs carrying the CloudCrate project tag.
az resource list --tag project=CloudCrate \
  --query "[?type=='Microsoft.Network/publicIPAddresses' || type=='Microsoft.Compute/disks' || type=='Microsoft.Network/networkInterfaces'].{name:name,type:type,rg:resourceGroup}" \
  --output table
```

If the resource group still exists, inspect `az resource list --resource-group "$RG" --output table` and complete deletion with `az group delete --name "$RG" --yes --no-wait`. Initialize the remote backend first for Terraform destroy as described in [terraform.md](terraform.md); remove the remote state blob and any local plan files only after deletion is verified and the deployment is finished.
