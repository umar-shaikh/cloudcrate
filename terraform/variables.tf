variable "location" {
  description = "Azure region for the deployment. Required because availability and pricing change; confirm both immediately before provisioning."
  type        = string
  nullable    = false

  validation {
    condition     = length(trimspace(var.location)) > 0
    error_message = "location must be a non-empty Azure region name."
  }
}

variable "vm_size" {
  description = "Azure VM SKU for the single-node cluster. Required because availability and pricing change; confirm both immediately before provisioning."
  type        = string
  nullable    = false

  validation {
    condition     = can(regex("^Standard_[A-Za-z0-9_]+$", var.vm_size))
    error_message = "vm_size must be an Azure Standard VM size such as Standard_B2s."
  }
}

variable "ssh_public_key" {
  description = "SSH public key (not a private key) installed for admin_username."
  type        = string
  nullable    = false

  validation {
    condition = can(regex(
      "^(ssh-ed25519|ssh-rsa|ecdsa-sha2-nistp(256|384|521))\\s+[A-Za-z0-9+/=]+(\\s+.*)?$",
      trimspace(var.ssh_public_key)
    ))
    error_message = "ssh_public_key must be a single-line OpenSSH public key beginning with ssh-ed25519, ssh-rsa or ecdsa-sha2-nistp256/384/521."
  }
}

variable "admin_source_address_prefixes" {
  description = "CIDR ranges allowed to reach SSH (22) and the Kubernetes API (6443). Use <your-public-ip>/32 for a single administrator address."
  type        = list(string)
  nullable    = false

  validation {
    condition = length(var.admin_source_address_prefixes) > 0 && alltrue([
      for prefix in var.admin_source_address_prefixes :
      can(cidrhost(prefix, 0)) && !can(regex("/0+$", prefix))
    ])
    error_message = "admin_source_address_prefixes must contain at least one valid IP CIDR and must not allow 0.0.0.0/0 or ::/0; use your public IP /32."
  }
}

variable "name_prefix" {
  description = "Prefix for the resource group and all Azure resource names."
  type        = string
  default     = "cloudcrate"

  validation {
    condition     = can(regex("^[a-z][a-z0-9-]{1,18}[a-z0-9]$", var.name_prefix))
    error_message = "name_prefix must be 3-20 lowercase letters, digits or hyphens, starting with a letter and ending with a letter or digit."
  }
}

variable "admin_username" {
  description = "SSH administrator username on the Ubuntu VM."
  type        = string
  default     = "cloudcrate"

  validation {
    condition = (
      can(regex("^[a-z][a-z0-9_-]{1,31}$", var.admin_username)) &&
      !contains(["admin", "administrator", "root", "guest", "test", "user"], lower(var.admin_username))
    )
    error_message = "admin_username must be 2-32 lowercase letters, digits, underscores or hyphens, start with a letter and not be a reserved Azure username."
  }
}

variable "os_disk_size_gb" {
  description = "OS disk size in GiB for the Ubuntu VM."
  type        = number
  default     = 64
  nullable    = false

  validation {
    condition     = var.os_disk_size_gb >= 30 && var.os_disk_size_gb <= 1024 && floor(var.os_disk_size_gb) == var.os_disk_size_gb
    error_message = "os_disk_size_gb must be a whole number between 30 and 1024."
  }
}

variable "os_disk_type" {
  description = "Managed disk storage type for the OS disk."
  type        = string
  default     = "StandardSSD_LRS"
  nullable    = false

  validation {
    condition     = contains(["Standard_LRS", "StandardSSD_LRS", "Premium_LRS"], var.os_disk_type)
    error_message = "os_disk_type must be Standard_LRS, StandardSSD_LRS or Premium_LRS."
  }
}

variable "vnet_address_space" {
  description = "Address space for the CloudCrate virtual network."
  type        = list(string)
  default     = ["10.10.0.0/16"]

  validation {
    condition     = length(var.vnet_address_space) > 0 && alltrue([for cidr in var.vnet_address_space : can(cidrhost(cidr, 0))])
    error_message = "vnet_address_space must contain at least one valid CIDR."
  }
}

variable "subnet_address_prefixes" {
  description = "Address prefixes for the VM subnet, which must fit inside vnet_address_space."
  type        = list(string)
  default     = ["10.10.1.0/24"]

  validation {
    condition     = length(var.subnet_address_prefixes) > 0 && alltrue([for cidr in var.subnet_address_prefixes : can(cidrhost(cidr, 0))])
    error_message = "subnet_address_prefixes must contain at least one valid CIDR."
  }
}

variable "tags" {
  description = "Additional tags merged into the default CloudCrate tags."
  type        = map(string)
  default     = {}
}
