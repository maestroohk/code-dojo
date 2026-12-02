// app-shop-api with its staging slot. Deployed with: az deployment group create -g rg-shop-prod -f main.bicep
param location string = resourceGroup().location

var sqlHost = 'sql-shop-prod${environment().suffixes.sqlServerHostname}'

resource plan 'Microsoft.Web/serverfarms@2024-04-01' = {
  name: 'asp-shop-prod'
  location: location
  kind: 'linux'
  sku: { name: 'P0v3', capacity: 3 }
  properties: { reserved: true }
}

resource api 'Microsoft.Web/sites@2024-04-01' existing = {
  name: 'app-shop-api'
}

resource staging 'Microsoft.Web/sites/slots@2024-04-01' = {
  parent: api
  name: 'staging'
  location: location
  kind: 'app,linux'
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      healthCheckPath: '/healthz/live'
      appSettings: [
        { name: 'ASPNETCORE_ENVIRONMENT', value: 'Staging' }
        { name: 'Shop__Database', value: 'Server=tcp:${sqlHost};Database=shopdb-staging;Authentication=Active Directory Default' }
      ]
    }
  }
}

resource sticky 'Microsoft.Web/sites/config@2024-04-01' = {
  parent: api
  name: 'slotConfigNames'
  properties: {
    appSettingNames: [ 'ASPNETCORE_ENVIRONMENT', 'APPLICATIONINSIGHTS_CONNECTION_STRING' ]
  }
}
