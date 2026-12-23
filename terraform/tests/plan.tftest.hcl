mock_provider "azurerm" {}

run "creates_restricted_single_vm_stack" {
  command = plan

  variables {
    location                      = "eastus"
    vm_size                       = "Standard_B2s"
    ssh_public_key                = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl test@example"
    admin_source_address_prefixes = ["203.0.113.10/32"]
  }

  assert {
    condition     = azurerm_resource_group.this.name == "cloudcrate-rg"
    error_message = "The resource group should use the default name prefix."
  }

  assert {
    condition     = azurerm_linux_virtual_machine.this.size == "Standard_B2s"
    error_message = "The VM should use the required vm_size input."
  }

  assert {
    condition     = azurerm_linux_virtual_machine.this.disable_password_authentication == true
    error_message = "Password authentication must be disabled."
  }

  assert {
    condition     = azurerm_linux_virtual_machine.this.source_image_reference[0].offer == "ubuntu-24_04-lts"
    error_message = "The VM should use Ubuntu 24.04 LTS."
  }

  assert {
    condition = alltrue([
      for name in ["AllowSshFromAdmin", "AllowKubernetesApiFromAdmin"] :
      contains(
        [
          for rule in azurerm_network_security_group.this.security_rule :
          rule.source_address_prefixes
          if rule.name == name
        ],
        toset(["203.0.113.10/32"]),
      )
    ])
    error_message = "SSH and the Kubernetes API must be restricted to the approved admin CIDRs."
  }

  assert {
    condition = alltrue([
      for name in ["AllowHttpFromInternet", "AllowHttpsFromInternet"] :
      contains(
        [
          for rule in azurerm_network_security_group.this.security_rule :
          rule.source_address_prefix
          if rule.name == name
        ],
        "Internet",
      )
    ])
    error_message = "Only HTTP and HTTPS ingress rules should be public."
  }
}

run "rejects_world_open_admin_access" {
  command = plan

  variables {
    location                      = "eastus"
    vm_size                       = "Standard_B2s"
    ssh_public_key                = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl test@example"
    admin_source_address_prefixes = ["0.0.0.0/0"]
  }

  expect_failures = [var.admin_source_address_prefixes]
}

run "rejects_private_key_material_in_public_key_input" {
  command = plan

  variables {
    location                      = "eastus"
    vm_size                       = "Standard_B2s"
    ssh_public_key                = "-----BEGIN OPENSSH PRIVATE KEY-----"
    admin_source_address_prefixes = ["203.0.113.10/32"]
  }

  expect_failures = [var.ssh_public_key]
}
