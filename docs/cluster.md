# Kubernetes Cluster Installation (Ansible + kubeadm)

> Status: playbook and role complete. They were used to configure the temporary Azure test VM into a single-node kubeadm cluster, and that VM was destroyed afterward. The manual `Provision Azure cluster` workflow now runs this playbook automatically after Terraform apply; local invocation remains available for manual/fallback operations.

## Scope

The `ansible/` playbook configures the single Ubuntu 24.04 LTS VM created by Terraform into a single-node kubeadm control plane ready for workloads and ingress:

- disables active and persistent swap;
- loads `overlay` and `br_netfilter` kernel modules and configures the required bridge/forwarding sysctls;
- installs `containerd.io` from Docker's Ubuntu repository with systemd cgroups and the Kubernetes pause image;
- installs pinned `kubelet`, `kubeadm` and `kubectl` packages from `pkgs.k8s.io`, then holds them;
- initializes a `kubeadm.k8s.io/v1beta4` control plane with Kubernetes `v1.34.0`, pod subnet `10.244.0.0/16`, service subnet `10.96.0.0/16` and cluster DNS domain `cluster.local`;
- includes both the VM's private IP and `ansible_host` (its public Azure IP) in the API server certificate SANs so remote kubectl works through the restricted NSG;
- installs root and admin-user kubeconfigs with `0600` permissions;
- removes the single-node control-plane taint so application workloads can schedule;
- installs pinned Calico `v3.33.1` with SHA-256 verification for networking and NetworkPolicy enforcement;
- waits for Calico, node `Ready` and CoreDNS, then verifies the node is untainted.

The role does not install ingress-nginx, CloudCrate, monitoring or TLS/cert-manager; ingress-nginx and CloudCrate deployment are covered by [kubernetes.md](kubernetes.md). Single-node Kubernetes has no high availability, and the cluster has no default dynamic StorageClass until a provisioner is installed.

## Prerequisites

- Terraform has been applied only after explicit approval, producing an Ubuntu 24.04 VM and public IP. The recommended path is the manual `Provision Azure cluster` workflow (`.github/workflows/azure-provision.yml`), which applies Terraform and then automatically runs this playbook with a temporary inventory and SSH key; see [ci-cd.md](ci-cd.md) and [terraform.md](terraform.md).
- Your SSH public key was configured in Terraform; the matching private key is available locally (or in the `azure-provision` environment secret for the workflow) and is never committed.
- The NSG allows SSH (22) and Kubernetes API (6443) only from your administrator CIDR, and 80/443 for ingress-nginx/CloudCrate. The provisioning workflow temporarily appends its runner egress `/32` while it runs.
- `ansible` is installed (verified by `./scripts/verify-env.sh`) for local runs.
- You can SSH to the VM as the configured admin user (default `cloudcrate`).

## Configure the inventory

```bash
cd ansible
cp inventory.example.ini inventory.ini
```

Edit `inventory.ini` and replace the public IP placeholder and private-key path. `inventory.ini` is git-ignored. Verify SSH host-key acceptance first:

```bash
ssh -i ~/.ssh/your-key cloudcrate@<vm-public-ip> true
```

## Validate offline

```bash
ansible-playbook -i inventory.example.ini --syntax-check site.yml
```

For a stronger local check without touching a VM, render `roles/kubeadm/templates/kubeadm-config.yaml.j2` and run it through a matching `kubeadm config validate --config <file>` binary.

## Run against the approved VM

For the provisioning workflow this step is automatic after Terraform `apply`: the workflow writes a temporary `0600` inventory from the Terraform public IP, scans the host key, and runs the command below. For a local manual run:

```bash
ansible-playbook site.yml
```

Useful options:

```bash
ansible-playbook site.yml --check
ansible-playbook site.yml --diff
```

`--check` is supported for configuration previews but the playbook performs commands and service operations that cannot be fully simulated; a normal run is required for a new host. Re-running `site.yml` is safe: initialization is skipped when `/etc/kubernetes/admin.conf` exists, package versions are held, and Calico apply is idempotent.

## Verify the cluster

On the VM (or through SSH):

```bash
sudo kubectl --kubeconfig /etc/kubernetes/admin.conf get nodes -o wide
sudo kubectl --kubeconfig /etc/kubernetes/admin.conf get pods -A
sudo kubectl --kubeconfig /etc/kubernetes/admin.conf -n kube-system get daemonset calico-node
```

The node should be `Ready`, untainted, CoreDNS running, and Calico ready.

### Local kubectl access

Copy the admin kubeconfig to your workstation over SSH, restrict its permissions, and point it at the public IP (which is included in the API server certificate SANs):

```bash
scp -i ~/.ssh/your-key cloudcrate@<vm-public-ip>:/home/cloudcrate/.kube/config ~/.kube/cloudcrate.yaml
chmod 600 ~/.kube/cloudcrate.yaml
kubectl --kubeconfig ~/.kube/cloudcrate.yaml config set-cluster cloudcrate --server=https://<vm-public-ip>:6443
kubectl --kubeconfig ~/.kube/cloudcrate.yaml get nodes
```

The kubeconfig contains client credentials; keep it out of git (`.kube/` and `kubeconfig*` are ignored) and delete it when the test VM is torn down.

## Role variables

Override defaults in `inventory.ini` or a playbook variable file:

| Variable | Default | Purpose |
|---|---|---|
| `kubernetes_version` | `1.34.0` | Kubernetes package and `kubeadm init` version; matches the local Kind version |
| `kubernetes_package_version` | `{{ kubernetes_version }}-1.1` | Exact Debian package version held by apt |
| `cluster_name` | `cloudcrate` | kubeadm cluster and kubeconfig context name |
| `pod_subnet` | `10.244.0.0/16` | Pod CIDR handed to Calico |
| `service_subnet` | `10.96.0.0/16` | Kubernetes service CIDR |
| `cluster_dns_domain` | `cluster.local` | Cluster DNS domain |
| `kubernetes_api_server_cert_sans` | `[]` | Extra API certificate SANs (private IP and `ansible_host` are added automatically) |
| `kubernetes_admin_user` | `ansible_user` | User receiving `/home/<user>/.kube/config` |
| `calico_version` | `v3.33.1` | Pinned Calico release |
| `calico_manifest_checksum` | `sha256:3368e628...` | Manifest integrity check; update together with `calico_version` |

Changing `kubernetes_version` after initialization does not upgrade an existing cluster; this phase creates a fresh test cluster. Reset or recreate the test VM to change versions. If overriding `calico_version`, update `calico_manifest_checksum` to the matching manifest's SHA-256.

## Reset or recover a failed run

Only on a disposable test VM. These commands are destructive:

```bash
sudo kubeadm reset -f
sudo rm -rf /etc/cni/net.d /var/lib/cni /var/lib/etcd /etc/kubernetes
```

Then run `ansible-playbook site.yml` again. If only the ignore-related ingress/routing is wrong, fix the Terraform NSG or variables rather than assuming the host role failed. For permanent teardown, follow [terraform.md](terraform.md) to delete the Azure resource group and verify no leftovers.

The temporary Azure VM used for this role was destroyed after testing.
