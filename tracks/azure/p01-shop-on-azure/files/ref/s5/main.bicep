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

@description('Display name of the Microsoft Entra group that administers SQL')
param sqlAdminGroupName string

@description('Object id of that group')
param sqlAdminGroupObjectId string

@description('Monthly budget for the resource group, in the billing currency')
param monthlyBudget int

@description('First day of the first budget month, for example 2026-12-01')
param budgetStartDate string

@description('Who gets the budget alerts')
param budgetContacts array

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

resource afd 'Microsoft.Cdn/profiles@2024-02-01' = {
  name: 'afd-shop-${env}'
  location: 'global'
  tags: tags
  sku: { name: 'Premium_AzureFrontDoor' }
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
    sqlServerName: sql.outputs.serverName
    appSubnetId: network.outputs.appSubnetId
    frontDoorId: afd.properties.frontDoorId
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

module sql 'modules/sql.bicep' = {
  name: 'sql'
  params: {
    location: location
    tags: tags
    env: env
    adminGroupName: sqlAdminGroupName
    adminGroupObjectId: sqlAdminGroupObjectId
  }
}

module network 'modules/network.bicep' = {
  name: 'network'
  params: {
    location: location
    tags: tags
    env: env
    vaultId: vault.outputs.id
    sqlServerId: sql.outputs.serverId
  }
}

module edge 'modules/edge.bicep' = {
  name: 'edge'
  params: {
    tags: tags
    env: env
    profileName: afd.name
    appHostName: app.outputs.defaultHostName
  }
}

module guardrails 'modules/guardrails.bicep' = {
  name: 'guardrails'
  params: {
    vaultName: vault.outputs.name
    sqlServerName: sql.outputs.serverName
    monthlyBudget: monthlyBudget
    budgetStartDate: budgetStartDate
    budgetContacts: budgetContacts
  }
}

output identityClientId string = id.properties.clientId
output appHostName string = app.outputs.defaultHostName
output frontDoorHostName string = edge.outputs.endpointHostName
