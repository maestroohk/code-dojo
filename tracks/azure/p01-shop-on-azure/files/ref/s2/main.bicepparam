using 'main.bicep'

param env = 'prod'
param location = 'westeurope'
param tags = {
  app: 'shop'
  env: 'prod'
  costCenter: '4410'
  owner: 'team-shop'
}
