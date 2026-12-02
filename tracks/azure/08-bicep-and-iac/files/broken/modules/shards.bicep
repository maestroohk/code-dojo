// One storage account per order shard. There are three shards: eu1, eu2 and eu3.
param location string
param env string

var shards = [ 'eu1', 'eu2', 'eu3' ]

resource shard 'Microsoft.Storage/storageAccounts@2024-01-01' = [for i in range(0, length(shards) + 1): {
  name: 'stshop${shards[i]}${env}'
  location: location
  kind: 'StorageV2'
  sku: { name: 'Standard_ZRS' }
  properties: {
    allowBlobPublicAccess: false
    allowSharedKeyAccess: false
    minimumTlsVersion: 'TLS1_2'
  }
}]

output names array = [for i in range(0, length(shards)): shard[i].name]
