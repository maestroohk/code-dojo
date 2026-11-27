// ca-shop-api on Container Apps. Deployed with: az deployment group create -g rg-shop-prod -f main.bicep
param location string = resourceGroup().location

resource env 'Microsoft.App/managedEnvironments@2025-01-01' existing = {
  name: 'cae-shop-prod'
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
      revisionSuffix: 'v150'
      containers: [
        { name: 'api', image: 'crshop.azurecr.io/shop-api:1.5.0', resources: { cpu: json('0.5'), memory: '1Gi' } }
      ]
      scale: { minReplicas: 2, maxReplicas: 10 }
    }
  }
}
