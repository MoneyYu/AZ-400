targetScope = 'subscription'

@description('Postfix for the dedicated AZ400-ESHOP resource group.')
@minLength(2)
@maxLength(30)
param groupPostfix string

@description('Azure region for the resource group and its resources.')
param location string = deployment().location

@description('Create an AKS cluster in addition to the always-present container registry.')
param enableAks bool = false

@description('App Service plan SKU. Slots require Standard or higher.')
@allowed([
  'S1'
  'P0v3'
  'P1v3'
])
param appServiceSku string = 'S1'

@description('Optional extra tags. SecurityControl is always set to Ignore.')
param tags object = {}

@description('Optional existing storage connection string; blank uses the dedicated account.')
@secure()
param storageConnectionString string = ''

var defaultTags = union(tags, {
  environment: 'az400-classroom'
  SecurityControl: 'Ignore'
})

resource demoResourceGroup 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: 'AZ400-ESHOP-${groupPostfix}'
  location: location
  tags: defaultTags
}

module environment 'resources.bicep' = {
  name: 'contoso-eshop'
  scope: demoResourceGroup
  params: {
    location: location
    enableAks: enableAks
    appServiceSku: appServiceSku
    tags: defaultTags
    storageConnectionString: storageConnectionString
  }
}

output resourceGroup string = demoResourceGroup.name
output productionUrl string = environment.outputs.productionUrl
output stagingUrl string = environment.outputs.stagingUrl
output canaryUrl string = environment.outputs.canaryUrl
output acrLoginServer string = environment.outputs.acrLoginServer
output acrName string = environment.outputs.acrName
output storageAccountName string = environment.outputs.storageAccountName
output appConfigurationName string = environment.outputs.appConfigurationName
output appConfigurationEndpoint string = environment.outputs.appConfigurationEndpoint
output appInsightsName string = environment.outputs.appInsightsName
output aksName string? = environment.outputs.?aksName
