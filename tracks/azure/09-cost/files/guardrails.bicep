// Cost guardrails for rg-shop-prod (the boss). Deployed with:
//   az deployment group create -g rg-shop-prod -f guardrails.bicep
param location string = resourceGroup().location
param contactEmails array = [
  'shop-oncall@contoso.com'
]

resource oncall 'Microsoft.Insights/actionGroups@2023-01-01' existing = {
  name: 'ag-shop-oncall'
}

// The workspace the shop's App Insights writes to. Ingestion is billed per GB.
resource log 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'log-shop-prod'
  location: location
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
  }
}
