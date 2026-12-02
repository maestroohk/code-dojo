// The identity GitHub Actions deploys with: no client secret, a federated credential instead.
// The deploy job fails with:
//   AADSTS700213: No matching federated identity record found for presented assertion subject
//   'repo:contoso/shop:environment:production'. Check your federated identity credential Subject, Audience and Issuer
//   against the presented assertion.
param location string = resourceGroup().location

resource deployer 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-shop-deploy'
  location: location
}

resource github 'Microsoft.ManagedIdentity/userAssignedIdentities/federatedIdentityCredentials@2023-01-31' = {
  parent: deployer
  name: 'github-shop-main'
  properties: {
    issuer: 'https://token.actions.githubusercontent.com'
    subject: 'repo:contoso/shop:ref:refs/heads/main'
    audiences: [
      'api://AzureADTokenExchange'
    ]
  }
}
