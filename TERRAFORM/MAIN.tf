terraform {
  required_version = ">= 1.5.0"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 4.0, >= 4.81.0"
    }
  }
}

provider "azurerm" {
  features {}
}

variable "group_postfix" {
  description = "Lowercase deployment suffix, for example a class date such as 1208."
  type        = string

  validation {
    condition     = can(regex("^[a-z0-9]{1,10}$", var.group_postfix))
    error_message = "group_postfix must contain 1-10 lowercase letters or digits."
  }
}

variable "location" {
  description = "Azure region for the classroom environment."
  type        = string
  default     = "japaneast"
}

variable "app_service_sku" {
  description = "Linux App Service Plan SKU."
  type        = string
  default     = "S1"

  validation {
    condition     = contains(["S1", "P0v3", "P1v3"], var.app_service_sku)
    error_message = "app_service_sku must be S1, P0v3, or P1v3."
  }
}

variable "enable_aks" {
  description = "Create the optional one-node AKS classroom demo."
  type        = bool
  default     = false
}

variable "enable_data_plane" {
  description = "Run the PowerShell data-plane, deployment, and telemetry warm-up hooks."
  type        = bool
  default     = true
}

variable "alert_email" {
  description = "Optional email receiver for the 5xx action group. Leave empty to disable email notifications."
  type        = string
  default     = ""
}

locals {
  group_name       = "AZ400-${var.group_postfix}"
  group_name_lower = lower(local.group_name)
  postfix_lower    = lower(var.group_postfix)
  random_str       = "ops"

  storage_account_name          = "staz400${local.postfix_lower}${local.random_str}"
  storage_container_name        = "attachments"
  products_table_name           = "products"
  orders_table_name             = "orders"
  app_configuration_name        = "appcs-az400-${local.postfix_lower}-${local.random_str}"
  key_vault_name                = "kv-az400-${local.postfix_lower}-${local.random_str}"
  key_vault_secret_name         = "OrderOps-DemoSecret"
  container_registry_name       = "acraz400${local.postfix_lower}${local.random_str}"
  app_service_plan_name         = "asp-az400-${local.postfix_lower}-${local.random_str}"
  web_app_name                  = "az400-orderops-${local.postfix_lower}-${local.random_str}"
  log_analytics_workspace_name  = "law-az400-${local.postfix_lower}-${local.random_str}"
  application_insights_name     = "appi-az400-${local.postfix_lower}-${local.random_str}"
  action_group_name             = "ag-az400-${local.postfix_lower}-${local.random_str}"
  http_5xx_alert_name           = "alert-az400-http5xx-${local.postfix_lower}"
  kubernetes_cluster_name       = "aks-az400-${local.postfix_lower}-${local.random_str}"
  kubernetes_cluster_dns_prefix = "az400-${local.postfix_lower}-${local.random_str}"

  default_tags = {
    environment     = local.group_name
    SecurityControl = "Ignore"
  }
}

data "azurerm_client_config" "current" {}

resource "azurerm_resource_group" "az400" {
  name     = local.group_name
  location = var.location
  tags     = local.default_tags
}
