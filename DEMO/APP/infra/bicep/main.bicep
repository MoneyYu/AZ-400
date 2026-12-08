metadata description = 'Northwind OrderOps teaching sample: Linux App Service plan, web app with an optional staging slot, and Application Insights.'

@description('Prefix of the resource names. Lowercase letters and digits.')
@minLength(3)
@maxLength(12)
param namePrefix string = 'nwops'

@description('Azure region of the resources. The region of the resource group by default.')
param location string = resourceGroup().location

@description('App Service plan SKU. Deployment slots need Standard (S1) or higher.')
@allowed([
  'B1'
  'S1'
  'P0v3'
  'P1v3'
])
param skuName string = 'S1'

@description('Create a staging slot next to the production slot. Needs a SKU that supports slots (not B1).')
param deployStagingSlot bool = true

@description('Allow POST /api/diagnostics/simulate in production. The staging slot always allows it.')
param enableDiagnosticsInProduction bool = false

@description('Azure Storage connection string. Without it the app keeps orders and uploads in local files.')
@secure()
param storageConnectionString string = ''

@description('Azure App Configuration connection string for the feature flags. Without it the app reads featureflags.local.json.')
@secure()
param appConfigurationConnectionString string = ''

@description('URI of a Key Vault secret, e.g. https://<vault>.vault.azure.net/secrets/<name>. Becomes a Key Vault reference plus OrderOps:KeyVault:SecretUri for the version lookup. The web app identity (output webAppPrincipalId) needs Get on secrets.')
param demoSecretUri string = ''

@description('Tags on every resource.')
param tags object = {
  environment: 'az400-classroom'
  SecurityControl: 'Ignore'
}

var suffix = uniqueString(resourceGroup().id)
var webAppName = '${namePrefix}-web-${suffix}'
var runtime = 'DOTNETCORE|10.0'

var sharedSettings = union(
  {
    ASPNETCORE_ENVIRONMENT: 'Production'
    APPLICATIONINSIGHTS_CONNECTION_STRING: appInsights.properties.ConnectionString
    WEBSITE_RUN_FROM_PACKAGE: '1'
    SCM_DO_BUILD_DURING_DEPLOYMENT: 'false'
    WEBSITE_SWAP_WARMUP_PING_PATH: '/health/ready'
    WEBSITE_SWAP_WARMUP_PING_STATUSES: '200'
  },
  empty(storageConnectionString) ? {} : { OrderOps__Storage__ConnectionString: storageConnectionString },
  empty(appConfigurationConnectionString) ? {} : { OrderOps__AppConfiguration__ConnectionString: appConfigurationConnectionString },
  empty(demoSecretUri) ? {} : {
    OrderOps__DemoSecret: '@Microsoft.KeyVault(SecretUri=${demoSecretUri})'
    OrderOps__KeyVault__SecretUri: demoSecretUri
  }
)

// These two stay with the slot when slots are swapped, so the staging label never lands on production.
var stickySettingNames = [
  'App__SlotRole'
  'Diagnostics__EnableSimulation'
]

resource logAnalytics 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: '${namePrefix}-law'
  location: location
  tags: tags
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: '${namePrefix}-appi'
  location: location
  kind: 'web'
  tags: tags
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logAnalytics.id
  }
}

resource plan 'Microsoft.Web/serverfarms@2024-04-01' = {
  name: '${namePrefix}-plan'
  location: location
  kind: 'linux'
  tags: tags
  sku: {
    name: skuName
  }
  properties: {
    reserved: true
  }
}

resource webApp 'Microsoft.Web/sites@2024-04-01' = {
  name: webAppName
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
    siteConfig: {
      linuxFxVersion: runtime
      alwaysOn: true
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
      http20Enabled: true
      healthCheckPath: '/health/ready'
    }
  }
}

resource webAppSettings 'Microsoft.Web/sites/config@2024-04-01' = {
  parent: webApp
  name: 'appsettings'
  properties: union(sharedSettings, {
    App__SlotRole: 'production'
    Diagnostics__EnableSimulation: enableDiagnosticsInProduction ? 'true' : 'false'
  })
}

// App Service handles one change at a time per site, so the slot and the settings of both slots are deployed one after the other.
resource stagingSlot 'Microsoft.Web/sites/slots@2024-04-01' = if (deployStagingSlot) {
  parent: webApp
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
    siteConfig: {
      linuxFxVersion: runtime
      alwaysOn: true
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
      http20Enabled: true
      healthCheckPath: '/health/ready'
    }
  }
  dependsOn: [
    webAppSettings
  ]
}

resource stagingSettings 'Microsoft.Web/sites/slots/config@2024-04-01' = if (deployStagingSlot) {
  parent: stagingSlot
  name: 'appsettings'
  properties: union(sharedSettings, {
    App__SlotRole: 'staging'
    Diagnostics__EnableSimulation: 'true'
  })
}

resource slotConfigNames 'Microsoft.Web/sites/config@2024-04-01' = {
  parent: webApp
  name: 'slotConfigNames'
  properties: {
    appSettingNames: stickySettingNames
  }
  dependsOn: [
    webAppSettings
    stagingSettings
  ]
}

output webAppName string = webApp.name
output webAppUrl string = 'https://${webApp.properties.defaultHostName}'
output stagingUrl string = deployStagingSlot ? 'https://${stagingSlot.?properties.defaultHostName}' : ''
output appInsightsName string = appInsights.name
output webAppPrincipalId string = webApp.identity.principalId
output stagingPrincipalId string = deployStagingSlot ? stagingSlot.?identity.principalId ?? '' : ''
