// Front Door in front of the API. Customers use https://shop.example.com (Front Door), but the app's own name
// app-shop-api.azurewebsites.net still answers anyone.
param location string = resourceGroup().location

resource afd 'Microsoft.Cdn/profiles@2024-02-01' = {
  name: 'afd-shop'
  location: 'global'
  sku: { name: 'Premium_AzureFrontDoor' }
}

resource plan 'Microsoft.Web/serverfarms@2024-04-01' = {
  name: 'asp-shop-prod'
  location: location
  kind: 'linux'
  sku: { name: 'P0v3' }
  properties: { reserved: true }
}

resource api 'Microsoft.Web/sites@2024-04-01' = {
  name: 'app-shop-api'
  location: location
  kind: 'app,linux'
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      minTlsVersion: '1.2'
      ftpsState: 'Disabled'
    }
  }
}
