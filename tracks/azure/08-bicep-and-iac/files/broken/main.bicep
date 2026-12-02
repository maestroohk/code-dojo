// The order service's infrastructure. The pipeline's "bicep lint" gate fails, and the build fails too.
@allowed([ 'dev', 'prod' ])
param env string
param location string = resourceGroup().location
param owner string = 'team-shop'

@secure()
param sqlAdminPassword string

module invoices 'modules/storage.bicep' = {
  name: 'storage-invoices'
  params: {
    name: 'stshopinvoices${env}'
    location: 'westeurope'
    skuName: env == 'prod' ? 'Standard_ZRS' : 'Standard_LRS'
  }
}

module shards 'modules/shards.bicep' = {
  name: 'order-shards'
  params: {
    location: location
    env: env
  }
}

output invoicesEndpoint string = invoices.outputs.blobEndpoint
output adminPassword string = sqlAdminPassword
