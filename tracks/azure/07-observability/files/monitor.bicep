// Monitoring for the shop API, as it was set up years ago. Application Insights is the old classic kind (no
// workspace), the app is wired with an instrumentation key, and nobody can see who reads the vault.
param location string = resourceGroup().location

resource law 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'log-shop-prod'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
  }
}

resource appi 'Microsoft.Insights/components@2020-02-02' = {
  name: 'appi-shop-prod'
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
  }
}

resource kv 'Microsoft.KeyVault/vaults@2024-11-01' existing = {
  name: 'kv-shop-prod'
}

resource plan 'Microsoft.Web/serverfarms@2024-04-01' existing = {
  name: 'asp-shop-prod'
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
      appSettings: [
        { name: 'APPINSIGHTS_INSTRUMENTATIONKEY', value: appi.properties.InstrumentationKey }
      ]
    }
  }
}

output vaultName string = kv.name
