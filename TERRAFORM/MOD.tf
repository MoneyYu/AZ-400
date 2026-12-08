locals {
  common_app_settings = {
    "ASPNETCORE_ENVIRONMENT"                          = "Production"
    "APPLICATIONINSIGHTS_CONNECTION_STRING"           = azurerm_application_insights.orderops.connection_string
    "Demo__Version"                                   = "v1.0.0"
    "OrderOps__ApplicationInsights__ConnectionString" = azurerm_application_insights.orderops.connection_string
    "OrderOps__AppConfiguration__ConnectionString"    = azurerm_app_configuration.orderops.primary_write_key[0].connection_string
    "OrderOps__BlobContainer"                         = local.storage_container_name
    "OrderOps__DemoSecret"                            = "@Microsoft.KeyVault(SecretUri=${azurerm_key_vault.orderops.vault_uri}secrets/${local.key_vault_secret_name})"
    "OrderOps__KeyVault__DemoSecret"                  = "@Microsoft.KeyVault(SecretUri=${azurerm_key_vault.orderops.vault_uri}secrets/${local.key_vault_secret_name})"
    "OrderOps__KeyVault__VaultUri"                    = azurerm_key_vault.orderops.vault_uri
    "OrderOps__OrdersTable"                           = local.orders_table_name
    "OrderOps__ProductsTable"                         = local.products_table_name
    "OrderOps__Storage__ConnectionString"             = azurerm_storage_account.orderops.primary_connection_string
    "SCM_DO_BUILD_DURING_DEPLOYMENT"                  = "false"
    "WEBSITE_RUN_FROM_PACKAGE"                        = "1"
    "WEBSITE_SWAP_WARMUP_PING_PATH"                   = "/health/ready"
    "WEBSITE_SWAP_WARMUP_PING_STATUSES"               = "200"
  }

  production_app_settings = merge(local.common_app_settings, {
    "App__SlotRole"                 = "production"
    "Demo__Version"                 = "v1.0.0"
    "Diagnostics__EnableSimulation" = "false"
  })

  staging_app_settings = merge(local.common_app_settings, {
    "App__SlotRole"                 = "staging"
    "Demo__Version"                 = "v1.1.0"
    "Diagnostics__EnableSimulation" = "true"
  })

  canary_app_settings = merge(local.common_app_settings, {
    "App__SlotRole"                 = "canary"
    "Demo__Version"                 = "v1.1.0"
    "Diagnostics__EnableSimulation" = "true"
  })
}

resource "azurerm_storage_account" "orderops" {
  name                            = local.storage_account_name
  resource_group_name             = azurerm_resource_group.az400.name
  location                        = azurerm_resource_group.az400.location
  account_kind                    = "StorageV2"
  account_tier                    = "Standard"
  account_replication_type        = "LRS"
  shared_access_key_enabled       = true
  allow_nested_items_to_be_public = false
  https_traffic_only_enabled      = true
  min_tls_version                 = "TLS1_2"
  tags                            = local.default_tags
}

resource "azurerm_storage_container" "attachments" {
  name                  = local.storage_container_name
  storage_account_id    = azurerm_storage_account.orderops.id
  container_access_type = "private"
}

resource "azurerm_storage_table" "products" {
  name               = local.products_table_name
  storage_account_id = azurerm_storage_account.orderops.id
}

resource "azurerm_storage_table" "orders" {
  name               = local.orders_table_name
  storage_account_id = azurerm_storage_account.orderops.id
}

resource "azurerm_app_configuration" "orderops" {
  name                       = local.app_configuration_name
  resource_group_name        = azurerm_resource_group.az400.name
  location                   = azurerm_resource_group.az400.location
  sku                        = "standard"
  local_auth_enabled         = true
  public_network_access      = "Enabled"
  purge_protection_enabled   = false
  soft_delete_retention_days = 1
  tags                       = local.default_tags
}

resource "azurerm_key_vault" "orderops" {
  name                          = local.key_vault_name
  resource_group_name           = azurerm_resource_group.az400.name
  location                      = azurerm_resource_group.az400.location
  tenant_id                     = data.azurerm_client_config.current.tenant_id
  sku_name                      = "standard"
  rbac_authorization_enabled    = true
  purge_protection_enabled      = false
  soft_delete_retention_days    = 7
  public_network_access_enabled = true
  tags                          = local.default_tags
}

resource "azurerm_role_assignment" "key_vault_deployer" {
  scope                = azurerm_key_vault.orderops.id
  role_definition_name = "Key Vault Secrets Officer"
  principal_id         = data.azurerm_client_config.current.object_id
}

resource "azurerm_container_registry" "orderops" {
  name                          = local.container_registry_name
  resource_group_name           = azurerm_resource_group.az400.name
  location                      = azurerm_resource_group.az400.location
  sku                           = "Standard"
  admin_enabled                 = false
  public_network_access_enabled = true
  tags                          = local.default_tags
}

resource "azurerm_service_plan" "orderops" {
  name                = local.app_service_plan_name
  resource_group_name = azurerm_resource_group.az400.name
  location            = azurerm_resource_group.az400.location
  os_type             = "Linux"
  sku_name            = var.app_service_sku
  tags                = local.default_tags
}

resource "azurerm_log_analytics_workspace" "orderops" {
  name                = local.log_analytics_workspace_name
  resource_group_name = azurerm_resource_group.az400.name
  location            = azurerm_resource_group.az400.location
  sku                 = "PerGB2018"
  retention_in_days   = 30
  tags                = local.default_tags
}

resource "azurerm_application_insights" "orderops" {
  name                = local.application_insights_name
  resource_group_name = azurerm_resource_group.az400.name
  location            = azurerm_resource_group.az400.location
  workspace_id        = azurerm_log_analytics_workspace.orderops.id
  application_type    = "web"
  tags                = local.default_tags
}

resource "azurerm_linux_web_app" "orderops" {
  name                          = local.web_app_name
  resource_group_name           = azurerm_resource_group.az400.name
  location                      = azurerm_service_plan.orderops.location
  service_plan_id               = azurerm_service_plan.orderops.id
  https_only                    = true
  client_affinity_enabled       = false
  public_network_access_enabled = true
  app_settings                  = local.production_app_settings

  identity {
    type = "SystemAssigned"
  }

  site_config {
    always_on                         = true
    health_check_path                 = "/health/ready"
    health_check_eviction_time_in_min = 5
    http2_enabled                     = true

    application_stack {
      dotnet_version = "10.0"
    }
  }

  sticky_settings {
    app_setting_names = [
      "App__SlotRole",
      "Diagnostics__EnableSimulation",
    ]
  }

  tags = local.default_tags
}

resource "azurerm_linux_web_app_slot" "staging" {
  name                          = "staging"
  app_service_id                = azurerm_linux_web_app.orderops.id
  https_only                    = true
  client_affinity_enabled       = false
  public_network_access_enabled = true
  app_settings                  = local.staging_app_settings

  identity {
    type = "SystemAssigned"
  }

  site_config {
    always_on                         = true
    health_check_path                 = "/health/ready"
    health_check_eviction_time_in_min = 5
    http2_enabled                     = true

    application_stack {
      dotnet_version = "10.0"
    }
  }

  tags = local.default_tags
}

resource "azurerm_linux_web_app_slot" "canary" {
  name                          = "canary"
  app_service_id                = azurerm_linux_web_app.orderops.id
  https_only                    = true
  client_affinity_enabled       = false
  public_network_access_enabled = true
  app_settings                  = local.canary_app_settings

  identity {
    type = "SystemAssigned"
  }

  site_config {
    always_on                         = true
    health_check_path                 = "/health/ready"
    health_check_eviction_time_in_min = 5
    http2_enabled                     = true

    application_stack {
      dotnet_version = "10.0"
    }
  }

  tags = local.default_tags
}

resource "azurerm_role_assignment" "key_vault_web_app" {
  scope                            = azurerm_key_vault.orderops.id
  role_definition_name             = "Key Vault Secrets User"
  principal_id                     = azurerm_linux_web_app.orderops.identity[0].principal_id
  principal_type                   = "ServicePrincipal"
  skip_service_principal_aad_check = true
}

resource "azurerm_role_assignment" "key_vault_staging_slot" {
  scope                            = azurerm_key_vault.orderops.id
  role_definition_name             = "Key Vault Secrets User"
  principal_id                     = azurerm_linux_web_app_slot.staging.identity[0].principal_id
  principal_type                   = "ServicePrincipal"
  skip_service_principal_aad_check = true
}

resource "azurerm_role_assignment" "key_vault_canary_slot" {
  scope                            = azurerm_key_vault.orderops.id
  role_definition_name             = "Key Vault Secrets User"
  principal_id                     = azurerm_linux_web_app_slot.canary.identity[0].principal_id
  principal_type                   = "ServicePrincipal"
  skip_service_principal_aad_check = true
}

resource "azurerm_monitor_diagnostic_setting" "app_slots" {
  for_each = {
    production = azurerm_linux_web_app.orderops.id
    staging    = azurerm_linux_web_app_slot.staging.id
    canary     = azurerm_linux_web_app_slot.canary.id
  }

  name                       = "diag-${each.key}-to-law"
  target_resource_id         = each.value
  log_analytics_workspace_id = azurerm_log_analytics_workspace.orderops.id

  enabled_log {
    category = "AppServiceAppLogs"
  }

  enabled_log {
    category = "AppServiceConsoleLogs"
  }

  enabled_log {
    category = "AppServiceHTTPLogs"
  }

  enabled_log {
    category = "AppServicePlatformLogs"
  }

  enabled_metric {
    category = "AllMetrics"
  }
}

resource "azurerm_monitor_action_group" "orderops" {
  name                = local.action_group_name
  resource_group_name = azurerm_resource_group.az400.name
  short_name          = "az400-5xx"

  dynamic "email_receiver" {
    for_each = trimspace(var.alert_email) == "" ? [] : [trimspace(var.alert_email)]

    content {
      name                    = "trainer"
      email_address           = email_receiver.value
      use_common_alert_schema = true
    }
  }

  tags = local.default_tags
}

resource "azurerm_monitor_metric_alert" "http_5xx" {
  name                = local.http_5xx_alert_name
  resource_group_name = azurerm_resource_group.az400.name
  scopes              = [azurerm_linux_web_app.orderops.id]
  description         = "Northwind OrderOps production returned more than five HTTP 5xx responses in five minutes."
  severity            = 2
  frequency           = "PT1M"
  window_size         = "PT5M"
  enabled             = true
  auto_mitigate       = true

  criteria {
    metric_namespace = "Microsoft.Web/sites"
    metric_name      = "Http5xx"
    aggregation      = "Total"
    operator         = "GreaterThan"
    threshold        = 5
  }

  action {
    action_group_id = azurerm_monitor_action_group.orderops.id
  }

  tags = local.default_tags
}

resource "azurerm_kubernetes_cluster" "orderops" {
  count = var.enable_aks ? 1 : 0

  name                = local.kubernetes_cluster_name
  location            = azurerm_resource_group.az400.location
  resource_group_name = azurerm_resource_group.az400.name
  dns_prefix          = local.kubernetes_cluster_dns_prefix
  sku_tier            = "Free"

  default_node_pool {
    name       = "system"
    node_count = 1
    vm_size    = "Standard_D2s_v3"
  }

  identity {
    type = "SystemAssigned"
  }

  oms_agent {
    log_analytics_workspace_id      = azurerm_log_analytics_workspace.orderops.id
    msi_auth_for_monitoring_enabled = true
  }

  tags = local.default_tags
}

resource "azurerm_role_assignment" "aks_acr_pull" {
  count = var.enable_aks ? 1 : 0

  scope                            = azurerm_container_registry.orderops.id
  role_definition_name             = "AcrPull"
  principal_id                     = azurerm_kubernetes_cluster.orderops[0].kubelet_identity[0].object_id
  skip_service_principal_aad_check = true
}

resource "terraform_data" "seed_orderops_data" {
  count = var.enable_data_plane ? 1 : 0

  triggers_replace = [
    azurerm_storage_account.orderops.id,
    azurerm_app_configuration.orderops.id,
    azurerm_key_vault.orderops.id,
    filesha256("${path.module}/scripts/01-seed-data-plane.ps1"),
  ]

  provisioner "local-exec" {
    command     = "${path.module}/scripts/01-seed-data-plane.ps1"
    interpreter = ["pwsh", "-NoProfile", "-File"]
    working_dir = path.module

    environment = {
      AZ400_RESOURCE_GROUP        = azurerm_resource_group.az400.name
      AZ400_APP_NAME              = azurerm_linux_web_app.orderops.name
      AZ400_STORAGE_ACCOUNT       = azurerm_storage_account.orderops.name
      AZ400_STORAGE_CONTAINER     = azurerm_storage_container.attachments.name
      AZ400_PRODUCTS_TABLE        = azurerm_storage_table.products.name
      AZ400_ORDERS_TABLE          = azurerm_storage_table.orders.name
      AZ400_APP_CONFIGURATION     = azurerm_app_configuration.orderops.name
      AZ400_KEY_VAULT             = azurerm_key_vault.orderops.name
      AZ400_KEY_VAULT_SECRET_NAME = local.key_vault_secret_name
    }
  }

  depends_on = [
    azurerm_role_assignment.key_vault_deployer,
    azurerm_storage_container.attachments,
    azurerm_storage_table.products,
    azurerm_storage_table.orders,
  ]
}

resource "terraform_data" "deploy_orderops_app" {
  count = var.enable_data_plane ? 1 : 0

  triggers_replace = [
    azurerm_linux_web_app.orderops.id,
    azurerm_linux_web_app_slot.staging.id,
    azurerm_linux_web_app_slot.canary.id,
    filesha256("${path.module}/scripts/02-deploy-demo-app.ps1"),
  ]

  provisioner "local-exec" {
    command     = "${path.module}/scripts/02-deploy-demo-app.ps1"
    interpreter = ["pwsh", "-NoProfile", "-File"]
    working_dir = path.module

    environment = {
      AZ400_RESOURCE_GROUP       = azurerm_resource_group.az400.name
      AZ400_APP_NAME             = azurerm_linux_web_app.orderops.name
      AZ400_PRODUCTION_URL       = "https://${azurerm_linux_web_app.orderops.default_hostname}"
      AZ400_STAGING_URL          = "https://${azurerm_linux_web_app_slot.staging.default_hostname}"
      AZ400_CANARY_URL           = "https://${azurerm_linux_web_app_slot.canary.default_hostname}"
      AZ400_DEPLOY_RETRY_COUNT   = "60"
      AZ400_DEPLOY_RETRY_SECONDS = "10"
    }
  }

  depends_on = [
    terraform_data.seed_orderops_data,
    azurerm_role_assignment.key_vault_web_app,
    azurerm_role_assignment.key_vault_staging_slot,
    azurerm_role_assignment.key_vault_canary_slot,
  ]
}

resource "terraform_data" "warm_orderops_telemetry" {
  count = var.enable_data_plane ? 1 : 0

  triggers_replace = [
    terraform_data.deploy_orderops_app[*].id,
    filesha256("${path.module}/scripts/03-warm-telemetry.ps1"),
  ]

  provisioner "local-exec" {
    command     = "${path.module}/scripts/03-warm-telemetry.ps1"
    interpreter = ["pwsh", "-NoProfile", "-File"]
    working_dir = path.module

    environment = {
      AZ400_RESOURCE_GROUP = azurerm_resource_group.az400.name
      AZ400_APP_NAME       = azurerm_linux_web_app.orderops.name
      AZ400_PRODUCTION_URL = "https://${azurerm_linux_web_app.orderops.default_hostname}"
      AZ400_STAGING_URL    = "https://${azurerm_linux_web_app_slot.staging.default_hostname}"
      AZ400_CANARY_URL     = "https://${azurerm_linux_web_app_slot.canary.default_hostname}"
      AZ400_WARM_ROUNDS    = "3"
    }
  }

  depends_on = [terraform_data.deploy_orderops_app]
}
