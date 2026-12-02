// The shop API: a Linux App Service plan, the web app, and a staging slot for safe releases.
@description('Region for the resources')
param location string

@description('Tags for every resource')
param tags object

@description('Environment name, used in resource names')
param env string

@description('Resource id of the user-assigned identity the app runs as')
param identityId string

@description('Client id of that identity, so DefaultAzureCredential picks it')
param identityClientId string

@description('Application Insights connection string')
param appInsightsConnectionString string

@description('Name of the Key Vault the app reads')
param vaultName string

@description('Name of the SQL server the app uses')
param sqlServerName string

@description('Subnet id for VNet integration (outbound traffic into the VNet)')
param appSubnetId string

@description('The Front Door profile id the app accepts traffic from (X-Azure-FDID)')
param frontDoorId string

var vaultUri = 'https://${vaultName}${environment().suffixes.keyvaultDns}/'
var sqlHost = '${sqlServerName}${environment().suffixes.sqlServerHostname}'
var frontDoorOnly = [
  {
    name: 'front-door-only'
    tag: 'ServiceTag'
    ipAddress: 'AzureFrontDoor.Backend'
    action: 'Allow'
    priority: 100
    headers: {
      'x-azure-fdid': [
        frontDoorId
      ]
    }
  }
]

resource plan 'Microsoft.Web/serverfarms@2024-04-01' = {
  name: 'asp-shop-${env}'
  location: location
  tags: tags
  kind: 'linux'
  sku: { name: 'P0v3' }
  properties: { reserved: true }
}

resource app 'Microsoft.Web/sites@2024-04-01' = {
  name: 'app-shop-${env}'
  location: location
  tags: tags
  kind: 'app,linux'
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${identityId}': {} }
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    keyVaultReferenceIdentity: identityId
    virtualNetworkSubnetId: appSubnetId
    vnetRouteAllEnabled: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      minTlsVersion: '1.2'
      ftpsState: 'Disabled'
      alwaysOn: true
      healthCheckPath: '/healthz'
      ipSecurityRestrictionsDefaultAction: 'Deny'
      ipSecurityRestrictions: frontDoorOnly
      appSettings: [
        { name: 'AZURE_CLIENT_ID', value: identityClientId }
        { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: appInsightsConnectionString }
        { name: 'KeyVault__Uri', value: vaultUri }
        { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
        { name: 'Payments__ApiKey', value: '@Microsoft.KeyVault(SecretUri=${vaultUri}secrets/PaymentsApiKey/)' }
        {
          name: 'ConnectionStrings__Shop'
          value: 'Server=tcp:${sqlHost},1433;Database=shopdb;Authentication=Active Directory Managed Identity;User Id=${identityClientId};Encrypt=True'
        }
      ]
    }
  }
}

resource staging 'Microsoft.Web/sites/slots@2024-04-01' = {
  parent: app
  name: 'staging'
  location: location
  tags: tags
  kind: 'app,linux'
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${identityId}': {} }
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    keyVaultReferenceIdentity: identityId
    virtualNetworkSubnetId: appSubnetId
    vnetRouteAllEnabled: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      minTlsVersion: '1.2'
      ftpsState: 'Disabled'
      healthCheckPath: '/healthz'
      ipSecurityRestrictionsDefaultAction: 'Deny'
      ipSecurityRestrictions: frontDoorOnly
      appSettings: [
        { name: 'AZURE_CLIENT_ID', value: identityClientId }
        { name: 'ASPNETCORE_ENVIRONMENT', value: 'Staging' }
      ]
    }
  }
}

// Settings that belong to the slot, not to the code: they stay put when staging and production swap.
resource sticky 'Microsoft.Web/sites/config@2024-04-01' = {
  parent: app
  name: 'slotConfigNames'
  properties: {
    appSettingNames: [
      'ASPNETCORE_ENVIRONMENT'
    ]
  }
}

output appName string = app.name
output defaultHostName string = app.properties.defaultHostName
