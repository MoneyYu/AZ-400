param location string
param enableAks bool
param appServiceSku string
param tags object
@secure()
param storageConnectionString string

var suffix = uniqueString(resourceGroup().id)
var webName = 'eshop-web-${suffix}'
var dataReaderRole = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '516239f1-63e1-4d78-a4de-a74fb236a071')
var acrPullRole = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')
var flagNames = [
  'FreeShippingBanner'
  'FlashSaleDiscount'
  'CheckoutV2Experiment'
  'DarkLaunchSimilarItems'
]

resource workspace 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'eshop-law-${suffix}'
  location: location
  tags: tags
  properties: {
    retentionInDays: 30
    sku: {
      name: 'PerGB2018'
    }
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: 'eshop-ai-${suffix}'
  location: location
  kind: 'web'
  tags: tags
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: workspace.id
  }
}

resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: 'eshop${suffix}'
  location: location
  tags: tags
  kind: 'StorageV2'
  sku: {
    name: 'Standard_LRS'
  }
  properties: {
    supportsHttpsTrafficOnly: true
    minimumTlsVersion: 'TLS1_2'
    allowBlobPublicAccess: false
  }
}

resource appConfiguration 'Microsoft.AppConfiguration/configurationStores@2023-03-01' = {
  name: 'eshop-cfg-${suffix}'
  location: location
  tags: tags
  sku: {
    name: 'standard'
  }
  properties: {
    publicNetworkAccess: 'Enabled'
  }
}

resource flagValues 'Microsoft.AppConfiguration/configurationStores/keyValues@2023-03-01' = [for flag in flagNames: {
  parent: appConfiguration
  name: 'FeatureFlags:${flag}'
  properties: {
    contentType: 'text/plain'
    value: 'false'
    tags: tags
  }
}]

resource checkoutTarget 'Microsoft.AppConfiguration/configurationStores/keyValues@2023-03-01' = {
  parent: appConfiguration
  name: 'FeatureTargets:CheckoutV2Experiment:0'
  properties: {
    contentType: 'text/plain'
    value: 'beta'
    tags: tags
  }
}

resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: 'eshop${suffix}'
  location: location
  tags: tags
  sku: {
    name: 'Basic'
  }
  properties: {
    adminUserEnabled: false
  }
}

resource plan 'Microsoft.Web/serverfarms@2024-04-01' = {
  name: 'eshop-plan-${suffix}'
  location: location
  kind: 'linux'
  tags: tags
  sku: {
    name: appServiceSku
  }
  properties: {
    reserved: true
  }
}

var siteConfig = {
  linuxFxVersion: 'DOTNETCORE|10.0'
  alwaysOn: true
  ftpsState: 'Disabled'
  minTlsVersion: '1.2'
  http20Enabled: true
  healthCheckPath: '/health/ready'
}

resource web 'Microsoft.Web/sites@2024-04-01' = {
  name: webName
  location: location
  kind: 'app,linux'
  tags: tags
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    clientAffinityEnabled: false
    siteConfig: siteConfig
  }
}

resource webReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(appConfiguration.id, web.id, dataReaderRole)
  scope: appConfiguration
  properties: {
    roleDefinitionId: dataReaderRole
    principalId: web.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

var defaultStorageConnection = 'DefaultEndpointsProtocol=https;AccountName=${storage.name};AccountKey=${storage.listKeys().keys[0].value};EndpointSuffix=${environment().suffixes.storage}'
var settings = {
  ASPNETCORE_ENVIRONMENT: 'Production'
  APPLICATIONINSIGHTS_CONNECTION_STRING: appInsights.properties.ConnectionString
  WEBSITE_RUN_FROM_PACKAGE: '1'
  SCM_DO_BUILD_DURING_DEPLOYMENT: 'false'
  WEBSITE_SWAP_WARMUP_PING_PATH: '/health/ready'
  WEBSITE_SWAP_WARMUP_PING_STATUSES: '200'
  EShop__Storage__ConnectionString: empty(storageConnectionString) ? defaultStorageConnection : storageConnectionString
  CheckoutExperiment__Enabled: 'false'
  CheckoutExperiment__RunId: 'checkout-q4-demo'
  FeatureFlags__FreeShippingBanner: '@Microsoft.AppConfiguration(Endpoint=${appConfiguration.properties.endpoint}; Key=FeatureFlags:FreeShippingBanner)'
  FeatureFlags__FlashSaleDiscount: '@Microsoft.AppConfiguration(Endpoint=${appConfiguration.properties.endpoint}; Key=FeatureFlags:FlashSaleDiscount)'
  FeatureFlags__CheckoutV2Experiment: '@Microsoft.AppConfiguration(Endpoint=${appConfiguration.properties.endpoint}; Key=FeatureFlags:CheckoutV2Experiment)'
  FeatureFlags__DarkLaunchSimilarItems: '@Microsoft.AppConfiguration(Endpoint=${appConfiguration.properties.endpoint}; Key=FeatureFlags:DarkLaunchSimilarItems)'
  FeatureTargets__CheckoutV2Experiment__0: '@Microsoft.AppConfiguration(Endpoint=${appConfiguration.properties.endpoint}; Key=FeatureTargets:CheckoutV2Experiment:0)'
}

resource webSettings 'Microsoft.Web/sites/config@2024-04-01' = {
  parent: web
  name: 'appsettings'
  properties: union(settings, {
    App__SlotRole: 'production'
    Diagnostics__EnableSimulation: 'false'
  })
  dependsOn: [
    webReader
    flagValues
    checkoutTarget
  ]
}

resource staging 'Microsoft.Web/sites/slots@2024-04-01' = {
  parent: web
  name: 'staging'
  location: location
  kind: 'app,linux'
  tags: tags
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    clientAffinityEnabled: false
    siteConfig: siteConfig
  }
  dependsOn: [
    webSettings
  ]
}

resource stagingReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(appConfiguration.id, staging.id, dataReaderRole)
  scope: appConfiguration
  properties: {
    roleDefinitionId: dataReaderRole
    principalId: staging.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

resource stagingSettings 'Microsoft.Web/sites/slots/config@2024-04-01' = {
  parent: staging
  name: 'appsettings'
  properties: union(settings, {
    App__SlotRole: 'staging'
    Diagnostics__EnableSimulation: 'false'
  })
  dependsOn: [
    stagingReader
    flagValues
    checkoutTarget
  ]
}

resource canary 'Microsoft.Web/sites/slots@2024-04-01' = {
  parent: web
  name: 'canary'
  location: location
  kind: 'app,linux'
  tags: tags
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    clientAffinityEnabled: false
    siteConfig: siteConfig
  }
  dependsOn: [
    stagingSettings
  ]
}

resource canaryReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(appConfiguration.id, canary.id, dataReaderRole)
  scope: appConfiguration
  properties: {
    roleDefinitionId: dataReaderRole
    principalId: canary.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

resource canarySettings 'Microsoft.Web/sites/slots/config@2024-04-01' = {
  parent: canary
  name: 'appsettings'
  properties: union(settings, {
    App__SlotRole: 'canary'
    Diagnostics__EnableSimulation: 'false'
  })
  dependsOn: [
    canaryReader
    flagValues
    checkoutTarget
  ]
}

resource stickySettings 'Microsoft.Web/sites/config@2024-04-01' = {
  parent: web
  name: 'slotConfigNames'
  properties: {
    appSettingNames: [
      'App__SlotRole'
      'Diagnostics__EnableSimulation'
      'CheckoutExperiment__Enabled'
      'CheckoutExperiment__RunId'
      'FeatureFlags__FreeShippingBanner'
      'FeatureFlags__FlashSaleDiscount'
      'FeatureFlags__CheckoutV2Experiment'
      'FeatureFlags__DarkLaunchSimilarItems'
      'FeatureTargets__CheckoutV2Experiment__0'
    ]
  }
  dependsOn: [
    canarySettings
  ]
}

resource aks 'Microsoft.ContainerService/managedClusters@2024-05-01' = if (enableAks) {
  name: 'eshop-aks-${suffix}'
  location: location
  tags: tags
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    dnsPrefix: 'eshop-${suffix}'
    enableRBAC: true
    agentPoolProfiles: [
      {
        name: 'system'
        count: 2
        vmSize: 'Standard_D2s_v3'
        osType: 'Linux'
        mode: 'System'
        type: 'VirtualMachineScaleSets'
      }
    ]
    networkProfile: {
      networkPlugin: 'azure'
    }
  }
}

resource aksPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (enableAks) {
  name: guid(registry.id, aks.id, acrPullRole)
  scope: registry
  properties: {
    roleDefinitionId: acrPullRole
    principalId: aks.properties.identityProfile.kubeletidentity.objectId
    principalType: 'ServicePrincipal'
  }
}

output productionUrl string = 'https://${web.properties.defaultHostName}'
output stagingUrl string = 'https://${staging.properties.defaultHostName}'
output canaryUrl string = 'https://${canary.properties.defaultHostName}'
output acrLoginServer string = registry.properties.loginServer
output acrName string = registry.name
output storageAccountName string = storage.name
output appConfigurationName string = appConfiguration.name
output appConfigurationEndpoint string = appConfiguration.properties.endpoint
output appInsightsName string = appInsights.name
output aksName string? = enableAks ? aks.name : null
