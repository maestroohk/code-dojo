// A storage account the platform team's way: no public blob access, TLS 1.2, no shared keys, tagged.
@description('Storage account name: 3-24 lowercase letters and digits, unique in Azure.')
@minLength(3)
@maxLength(24)
param name string

param location string

@allowed([ 'Standard_LRS', 'Standard_ZRS', 'Standard_GZRS' ])
param sku string = 'Standard_ZRS'

param tags object = {}

resource st 'Microsoft.Storage/storageAccounts@2024-01-01' = {
  name: name
  location: location
  kind: 'StorageV2'
  sku: { name: sku }
  tags: tags
  properties: {
    allowBlobPublicAccess: false
    allowSharedKeyAccess: false
    minimumTlsVersion: 'TLS1_2'
  }
}

output id string = st.id
output blobEndpoint string = st.properties.primaryEndpoints.blob
