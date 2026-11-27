// Two storage accounts for the shop, copied and pasted. Replace this with the module in modules/storage.bicep.
param location string = resourceGroup().location

resource invoices 'Microsoft.Storage/storageAccounts@2024-01-01' = {
  name: 'stshopinvoicesdev'
  location: location
  kind: 'StorageV2'
  sku: { name: 'Standard_LRS' }
  properties: { allowBlobPublicAccess: false, minimumTlsVersion: 'TLS1_2' }
}

resource exports 'Microsoft.Storage/storageAccounts@2024-01-01' = {
  name: 'stshopexportsdev'
  location: location
  kind: 'StorageV2'
  sku: { name: 'Standard_LRS' }
  properties: { allowBlobPublicAccess: true, minimumTlsVersion: 'TLS1_0' }
}
