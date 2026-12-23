locals {
  tags = merge(
    {
      project    = "CloudCrate"
      managed_by = "terraform"
      lifecycle  = "ephemeral"
    },
    var.tags,
  )
}

resource "azurerm_resource_group" "this" {
  name     = "${var.name_prefix}-rg"
  location = var.location
  tags     = local.tags
}
