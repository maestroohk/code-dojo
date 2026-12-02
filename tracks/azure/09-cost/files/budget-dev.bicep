// A monthly budget for the dev resource group. Deployed with:
//   az deployment group create -g rg-shop-dev -f budget.bicep
// Budgets never stop anything: they send alerts. Cost data arrives with a delay of several hours.
param contactEmails array = [
  'shop-team@contoso.com'
]

@description('Resource id of the action group that pages the team')
param actionGroupId string

resource budget 'Microsoft.Consumption/budgets@2023-11-01' = {
  name: 'budget-shop-dev'
  properties: {
    category: 'Cost'
    amount: 300
    timeGrain: 'Monthly'
    timePeriod: {
      startDate: '2026-12-01'
    }
    notifications: {
      actual100: {
        enabled: true
        operator: 'GreaterThan'
        threshold: 100
        thresholdType: 'Actual'
        contactEmails: contactEmails
      }
    }
  }
}
