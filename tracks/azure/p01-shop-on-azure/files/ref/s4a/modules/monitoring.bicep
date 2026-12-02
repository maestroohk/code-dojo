// Logs and telemetry: one Log Analytics workspace, and a workspace-based Application Insights that stores into it.
@description('Region for the resources')
param location string

@description('Tags for every resource')
param tags object

@description('Environment name, used in resource names')
param env string

resource log 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'log-shop-${env}'
  location: location
  tags: tags
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
  }
}

resource appi 'Microsoft.Insights/components@2020-02-02' = {
  name: 'appi-shop-${env}'
  location: location
  tags: tags
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: log.id
    IngestionMode: 'LogAnalytics'
  }
}

output workspaceId string = log.id
output appInsightsConnectionString string = appi.properties.ConnectionString
