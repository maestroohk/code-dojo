// The shop's documents account (invoices, exports). Deployed with: az deployment group create -g rg-shop-prod -f main.bicep
param location string = resourceGroup().location

resource docs 'Microsoft.Storage/storageAccounts@2024-01-01' = {
  name: 'stshopdocs'
  location: location
  kind: 'StorageV2'
  sku: { name: 'Standard_LRS' }
  properties: {
    accessTier: 'Hot'
    allowBlobPublicAccess: true
    allowSharedKeyAccess: true
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
  }
}

resource blobs 'Microsoft.Storage/storageAccounts/blobServices@2024-01-01' = {
  parent: docs
  name: 'default'
}

resource invoices 'Microsoft.Storage/storageAccounts/blobServices/containers@2024-01-01' = {
  parent: blobs
  name: 'invoices'
  properties: { publicAccess: 'None' }
}
