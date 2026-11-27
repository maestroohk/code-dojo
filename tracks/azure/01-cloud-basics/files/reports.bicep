// The reports storage account (boss, step 1). Deployed with:
//   az deployment group create -g rg-shop-prod -f main.bicep -p @main.parameters.json
param name string
param location string

resource reports 'Microsoft.Storage/storageAccounts@2024-01-01' = {
  name: name
  location: location
  kind: 'StorageV2'
  sku: { name: 'Standard_ZRS' }
  properties: {
    allowBlobPublicAccess: false
    minimumTlsVersion: 'TLS1_2'
  }
}
