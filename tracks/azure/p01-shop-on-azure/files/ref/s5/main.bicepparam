using 'main.bicep'

param env = 'prod'
param location = 'westeurope'
param tags = {
  app: 'shop'
  env: 'prod'
  costCenter: '4410'
  owner: 'team-shop'
}
param sqlAdminGroupName = 'grp-shop-sql-admins'
param sqlAdminGroupObjectId = '00000000-0000-0000-0000-000000000000'
param monthlyBudget = 400
param budgetStartDate = '2026-12-01'
param budgetContacts = [
  'shop-team@contoso.com'
]
