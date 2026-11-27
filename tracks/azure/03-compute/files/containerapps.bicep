// The shop's API and order worker on Azure Container Apps. Deployed with: az deployment group create -g rg-shop-prod -f main.bicep
param location string = resourceGroup().location

@secure()
param serviceBusConnection string

resource env 'Microsoft.App/managedEnvironments@2025-01-01' = {
  name: 'cae-shop-prod'
  location: location
  properties: {
    workloadProfiles: [ { name: 'Consumption', workloadProfileType: 'Consumption' } ]
  }
}

resource api 'Microsoft.App/containerApps@2025-01-01' = {
  name: 'ca-shop-api'
  location: location
  properties: {
    environmentId: env.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: { external: true, targetPort: 8080 }
    }
    template: {
      containers: [
        { name: 'api', image: 'crshop.azurecr.io/shop-api:1.4.2', resources: { cpu: json('0.5'), memory: '1Gi' } }
      ]
      scale: { minReplicas: 0, maxReplicas: 1 }
    }
  }
}

resource worker 'Microsoft.App/containerApps@2025-01-01' = {
  name: 'ca-shop-worker'
  location: location
  properties: {
    environmentId: env.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      secrets: [ { name: 'sb-connection', value: serviceBusConnection } ]
    }
    template: {
      containers: [
        { name: 'worker', image: 'crshop.azurecr.io/shop-worker:1.4.2', resources: { cpu: json('0.5'), memory: '1Gi' } }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: 5
        rules: [
          {
            name: 'orders-queue'
            custom: {
              type: 'azure-servicebus'
              metadata: { namespace: 'sb-shop-prod', queueName: 'orders', messageCount: '100' }
              auth: [ { secretRef: 'sb-connection', triggerParameter: 'connection' } ]
            }
          }
        ]
      }
    }
  }
}
