// The orders database: Azure SQL with Microsoft Entra-only sign-in, serverless, and no public endpoint.
@description('Region for the server')
param location string

@description('Tags for every resource')
param tags object

@description('Environment name, used in resource names')
param env string

@description('Display name of the Entra group that administers the server')
param adminGroupName string

@description('Object id of that group')
param adminGroupObjectId string

resource server 'Microsoft.Sql/servers@2023-08-01' = {
  name: 'sql-shop-${env}'
  location: location
  tags: tags
  properties: {
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Disabled'
    administrators: {
      administratorType: 'ActiveDirectory'
      azureADOnlyAuthentication: true
      login: adminGroupName
      sid: adminGroupObjectId
      principalType: 'Group'
      tenantId: tenant().tenantId
    }
  }
}

resource db 'Microsoft.Sql/servers/databases@2023-08-01' = {
  parent: server
  name: 'shopdb'
  location: location
  tags: tags
  sku: {
    name: 'GP_S_Gen5'
    tier: 'GeneralPurpose'
    family: 'Gen5'
    capacity: 2
  }
  properties: {
    autoPauseDelay: 60
  }
}

output serverId string = server.id
output serverName string = server.name
