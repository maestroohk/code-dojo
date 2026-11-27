// Data protection for the shop's production data. Deployed with:
//   az deployment group create -g rg-shop-prod -f recover.bicep
param location string = resourceGroup().location

resource kv 'Microsoft.KeyVault/vaults@2024-11-01' = {
  name: 'kv-shop-prod'
  location: location
  properties: {
    tenantId: tenant().tenantId
    sku: {
      family: 'A'
      name: 'standard'
    }
    enableRbacAuthorization: true
    publicNetworkAccess: 'Disabled'
  }
}

resource st 'Microsoft.Storage/storageAccounts@2024-01-01' = {
  name: 'stshopprod'
  location: location
  kind: 'StorageV2'
  sku: {
    name: 'Standard_ZRS'
  }
  properties: {
    allowBlobPublicAccess: false
    allowSharedKeyAccess: false
    minimumTlsVersion: 'TLS1_2'
  }
}

resource sql 'Microsoft.Sql/servers@2023-08-01' existing = {
  name: 'sql-shop-prod'
}

resource db 'Microsoft.Sql/servers/databases@2023-08-01' existing = {
  parent: sql
  name: 'shopdb'
}
