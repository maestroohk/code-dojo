// The shop on Azure: everything for one environment, in one resource group.
// Deploy: az stack group create -g rg-shop-prod -n stack-shop-prod -f main.bicep -p main.bicepparam (see ~/shop/deploy.sh)
@description('Region for every regional resource')
param location string = resourceGroup().location

@description('Which environment this is: names and settings follow it')
@allowed([
  'dev'
  'prod'
])
param env string

@description('Tags for every resource: finance allocates cost by costCenter')
param tags object

var vaultName = 'kv-shop-${env}'

resource id 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-shop-${env}'
  location: location
  tags: tags
}

module monitoring 'modules/monitoring.bicep' = {
  name: 'monitoring'
  params: {
    location: location
    tags: tags
    env: env
  }
}

module app 'modules/app.bicep' = {
  name: 'app'
  params: {
    location: location
    tags: tags
    env: env
    identityId: id.id
    identityClientId: id.properties.clientId
    appInsightsConnectionString: monitoring.outputs.appInsightsConnectionString
    vaultName: vaultName
  }
}

module vault 'modules/vault.bicep' = {
  name: 'vault'
  params: {
    location: location
    tags: tags
    name: vaultName
    readerPrincipalId: id.properties.principalId
  }
}

output identityClientId string = id.properties.clientId
output appHostName string = app.outputs.defaultHostName
