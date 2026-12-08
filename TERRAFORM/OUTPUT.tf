output "resource_group_name" {
  description = "Resource group containing the Northwind OrderOps backup stack."
  value       = azurerm_resource_group.az400.name
}

output "location" {
  description = "Azure region used by the deployment."
  value       = azurerm_resource_group.az400.location
}

output "app_service_name" {
  description = "Production App Service resource name."
  value       = azurerm_linux_web_app.orderops.name
}

output "production_url" {
  description = "Northwind OrderOps production slot URL."
  value       = "https://${azurerm_linux_web_app.orderops.default_hostname}"
}

output "staging_url" {
  description = "Northwind OrderOps staging slot URL."
  value       = "https://${azurerm_linux_web_app_slot.staging.default_hostname}"
}

output "canary_url" {
  description = "Northwind OrderOps canary slot URL."
  value       = "https://${azurerm_linux_web_app_slot.canary.default_hostname}"
}

output "storage_account_name" {
  description = "Storage account holding attachments, products, and orders."
  value       = azurerm_storage_account.orderops.name
}

output "storage_blob_endpoint" {
  description = "Blob endpoint for the OrderOps attachment container."
  value       = azurerm_storage_account.orderops.primary_blob_endpoint
}

output "storage_table_endpoint" {
  description = "Table endpoint for the OrderOps products and orders tables."
  value       = azurerm_storage_account.orderops.primary_table_endpoint
}

output "storage_container_name" {
  description = "Blob container used by the OrderOps application."
  value       = azurerm_storage_container.attachments.name
}

output "products_table_name" {
  description = "Products table name."
  value       = azurerm_storage_table.products.name
}

output "orders_table_name" {
  description = "Orders table name."
  value       = azurerm_storage_table.orders.name
}

output "app_configuration_name" {
  description = "Azure App Configuration store name."
  value       = azurerm_app_configuration.orderops.name
}

output "app_configuration_endpoint" {
  description = "Azure App Configuration endpoint."
  value       = azurerm_app_configuration.orderops.endpoint
}

output "key_vault_name" {
  description = "Key Vault used by the Key Vault reference classroom demo."
  value       = azurerm_key_vault.orderops.name
}

output "key_vault_uri" {
  description = "Key Vault URI."
  value       = azurerm_key_vault.orderops.vault_uri
}

output "container_registry_login_server" {
  description = "Azure Container Registry login server."
  value       = azurerm_container_registry.orderops.login_server
}

output "log_analytics_workspace_name" {
  description = "Log Analytics workspace receiving diagnostics and App Insights telemetry."
  value       = azurerm_log_analytics_workspace.orderops.name
}

output "application_insights_name" {
  description = "Workspace-based Application Insights component."
  value       = azurerm_application_insights.orderops.name
}

output "aks_cluster_name" {
  description = "Optional AKS cluster name, or null when enable_aks is false."
  value       = var.enable_aks ? azurerm_kubernetes_cluster.orderops[0].name : null
}
