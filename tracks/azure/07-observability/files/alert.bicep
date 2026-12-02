// An alert for failing orders, half written. The action group (who gets told) exists; the rule does not use it.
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

resource ordersFailing 'Microsoft.Insights/scheduledQueryRules@2023-12-01' = {
  name: 'alert-orders-failing'
  location: location
  properties: {
    displayName: 'POST /orders is failing'
    severity: 3
    enabled: true
    scopes: [ law.id ]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT5M'
    criteria: {
      allOf: [
        {
          query: 'AppRequests | where Name == "GET /health"'
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: 0
          failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 }
        }
      ]
    }
  }
}
