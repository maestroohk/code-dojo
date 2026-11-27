// app-shop-api with its user-assigned identity, and its access to the vault.
// Deployed with: az deployment group create -g rg-shop-prod -f main.bicep
param location string = resourceGroup().location

var vaultReader = '21090545-7ca7-4776-b22c-e363652d74d2'

resource plan 'Microsoft.Web/serverfarms@2024-04-01' existing = {
  name: 'asp-shop-prod'
}

resource kv 'Microsoft.KeyVault/vaults@2024-11-01' existing = {
  name: 'kv-shop-prod'
}

resource apiId 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-shop-api'
  location: location
}

resource api 'Microsoft.Web/sites@2024-04-01' = {
  name: 'app-shop-api'
  location: location
  kind: 'app,linux'
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${apiId.id}': {} }
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      appSettings: [
        { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
        { name: 'Payments__ApiKey', value: '@Microsoft.KeyVault(SecretUri=${kv.properties.vaultUri}secrets/PaymentsApiKey/)' }
      ]
    }
  }
}

resource apiReadsVault 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(kv.id, apiId.id, vaultReader)
  scope: kv
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', vaultReader)
    principalId: apiId.properties.principalId
    principalType: 'ServicePrincipal'
  }
}
