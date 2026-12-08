using './main.bicep'

param namePrefix = 'nwops'
param skuName = 'S1'
param deployStagingSlot = true
param enableDiagnosticsInProduction = false

param tags = {
  environment: 'az400-classroom'
  SecurityControl: 'Ignore'
}

// Secrets are read from the environment of the shell that runs the deployment, never from this file.
// Empty values keep the app in local mode (files under App_Data, flags from featureflags.local.json).
param storageConnectionString = readEnvironmentVariable('ORDEROPS_STORAGE_CONNECTION_STRING', '')
param appConfigurationConnectionString = readEnvironmentVariable('ORDEROPS_APPCONFIG_CONNECTION_STRING', '')
param demoSecretUri = readEnvironmentVariable('ORDEROPS_DEMO_SECRET_URI', '')
