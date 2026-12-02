// Guard rails: nobody deletes the vault or the database by accident, and the team hears about cost before the bill.
@description('Name of the vault to lock')
param vaultName string

@description('Name of the SQL server to lock')
param sqlServerName string

@description('Monthly budget, in the billing currency')
param monthlyBudget int

@description('First day of the first budget month')
param budgetStartDate string

@description('Who gets the alerts')
param budgetContacts array

resource vault 'Microsoft.KeyVault/vaults@2024-11-01' existing = {
  name: vaultName
}

resource sql 'Microsoft.Sql/servers@2023-08-01' existing = {
  name: sqlServerName
}

resource vaultLock 'Microsoft.Authorization/locks@2020-05-01' = {
  name: 'keep-vault'
  scope: vault
  properties: {
    level: 'CanNotDelete'
    notes: 'Production secrets. Remove only through a change request.'
  }
}

resource sqlLock 'Microsoft.Authorization/locks@2020-05-01' = {
  name: 'keep-sql'
  scope: sql
  properties: {
    level: 'CanNotDelete'
    notes: 'Production orders. Remove only through a change request.'
  }
}

resource budget 'Microsoft.Consumption/budgets@2023-05-01' = {
  name: 'budget-shop'
  properties: {
    category: 'Cost'
    amount: monthlyBudget
    timeGrain: 'Monthly'
    timePeriod: { startDate: budgetStartDate }
    notifications: {
      actual80: {
        enabled: true
        operator: 'GreaterThan'
        threshold: 80
        thresholdType: 'Actual'
        contactEmails: budgetContacts
      }
      forecast100: {
        enabled: true
        operator: 'GreaterThan'
        threshold: 100
        thresholdType: 'Forecasted'
        contactEmails: budgetContacts
      }
    }
  }
}
