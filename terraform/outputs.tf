output "resource_group_name" {
  description = "Resource group containing every resource created by this configuration."
  value       = azurerm_resource_group.this.name
}

output "vm_name" {
  description = "Name of the Ubuntu virtual machine."
  value       = azurerm_linux_virtual_machine.this.name
}

output "public_ip_address" {
  description = "Public IPv4 address of the VM."
  value       = azurerm_public_ip.this.ip_address
}

output "private_ip_address" {
  description = "Private IPv4 address of the VM network interface."
  value       = azurerm_network_interface.this.private_ip_address
}

output "ssh_command" {
  description = "SSH command using the configured administrator username and public IP."
  value       = "ssh ${var.admin_username}@${azurerm_public_ip.this.ip_address}"
}
