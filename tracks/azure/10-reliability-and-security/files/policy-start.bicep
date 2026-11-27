// A custom policy for the shop's subscription: storage accounts must not accept shared keys.
// Deployed with: az deployment sub create -l westeurope -f policy.bicep
targetScope = 'subscription'

resource noSharedKey 'Microsoft.Authorization/policyDefinitions@2023-04-01' = {
  name: 'storage-no-shared-key'
  properties: {
    displayName: 'Storage accounts must not allow shared key access'
    description: 'Shared keys are master keys: a leaked key (or a SAS signed with it) gives full access. Use Microsoft Entra ID.'
    policyType: 'Custom'
    mode: 'Indexed'
    metadata: {
      category: 'Storage'
    }
    policyRule: {
      if: {
        allOf: [
          {
            field: 'type'
            equals: 'Microsoft.Storage/storageAccounts'
          }
          {
            anyOf: [
              {
                field: 'Microsoft.Storage/storageAccounts/allowSharedKeyAccess'
                exists: 'false'
              }
              {
                field: 'Microsoft.Storage/storageAccounts/allowSharedKeyAccess'
                equals: 'true'
              }
            ]
          }
        ]
      }
      then: {
        effect: 'audit'
      }
    }
  }
}
