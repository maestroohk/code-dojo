// The API, its vault and the invoice storage. Someone "made the 403 go away" with a broad role. Fix the access.
param location string = resourceGroup().location

resource api 'Microsoft.Web/sites@2024-04-01' existing = {
  name: 'app-shop-api'
}

resource kv 'Microsoft.KeyVault/vaults@2024-11-01' = {
  name: 'kv-shop-prod'
  location: location
  properties: {
    tenantId: tenant().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
    enableSoftDelete: true
    enablePurgeProtection: true
  }
}

resource invoices 'Microsoft.Storage/storageAccounts@2024-01-01' = {
  name: 'stshopinvoices'
  location: location
  kind: 'StorageV2'
  sku: { name: 'Standard_ZRS' }
  properties: {
    allowBlobPublicAccess: false
    allowSharedKeyAccess: false
    minimumTlsVersion: 'TLS1_2'
  }
}

// "It got 403, so I gave it Contributor on the resource group." (still 403, and now it can delete the vault)
resource tooBroad 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(resourceGroup().id, 'app-shop-api', 'contributor')
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'b24988ac-6180-42a0-ab88-20f7382dd24c')
    principalId: api.identity.principalId
    principalType: 'ServicePrincipal'
  }
}
