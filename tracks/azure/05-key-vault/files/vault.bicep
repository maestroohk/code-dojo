// The shop's production vault, as it was first written in 2023. Deployed with: az deployment group create -g rg-shop-prod -f main.bicep
param location string = resourceGroup().location

@description('Object id of the platform team group')
param platformGroupObjectId string = '22222222-2222-2222-2222-222222222222'

resource kv 'Microsoft.KeyVault/vaults@2024-11-01' = {
  name: 'kv-shop-prod'
  location: location
  properties: {
    tenantId: tenant().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: false
    enableSoftDelete: true
    softDeleteRetentionInDays: 7
    accessPolicies: [
      {
        tenantId: tenant().tenantId
        objectId: platformGroupObjectId
        permissions: { secrets: [ 'all' ], keys: [ 'all' ], certificates: [ 'all' ] }
      }
    ]
  }
}
