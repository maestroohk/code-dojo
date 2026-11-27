// Alerts for the shop's vault. The workspace receives kv-shop-prod's audit log (AzureDiagnostics).
param location string = resourceGroup().location

resource law 'Microsoft.OperationalInsights/workspaces@2023-09-01' existing = {
  name: 'log-shop-prod'
}

resource oncall 'Microsoft.Insights/actionGroups@2023-01-01' = {
  name: 'ag-shop-oncall'
  location: 'global'
  properties: {
    groupShortName: 'shoponcall'
    enabled: true
    emailReceivers: [
      { name: 'shop-oncall', emailAddress: 'shop-oncall@example.com', useCommonAlertSchema: true }
    ]
  }
}

output workspaceId string = law.id
output location string = location
