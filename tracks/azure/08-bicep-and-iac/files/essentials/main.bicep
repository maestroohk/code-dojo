// The shop's storage account, written as if it were a portal export: everything hard-coded.
resource st 'Microsoft.Storage/storageAccounts@2024-01-01' = {
  name: 'stshopprod'
  location: 'westeurope'
  kind: 'StorageV2'
  sku: { name: 'Standard_LRS' }
  properties: {
    allowBlobPublicAccess: false
    minimumTlsVersion: 'TLS1_2'
  }
}

resource blob 'Microsoft.Storage/storageAccounts/blobServices@2024-01-01' = {
  parent: st
  name: 'default'
}

resource invoices 'Microsoft.Storage/storageAccounts/blobServices/containers@2024-01-01' = {
  parent: blob
  name: 'invoices'
}
