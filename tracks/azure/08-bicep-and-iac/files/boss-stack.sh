# Boss, step 3: the fixed repo, and the pipeline identity that must stay able to change the stack's resources.
. "$DOJO_FILES/lib.sh"
repo modules
cat > ~/infra/main.bicep <<'EOF'
@allowed([ 'dev', 'prod' ])
param env string
param location string = resourceGroup().location

module invoices 'modules/storage.bicep' = {
  name: 'storage-invoices'
  params: {
    name: 'stshopinvoices${env}'
    location: location
    sku: env == 'prod' ? 'Standard_ZRS' : 'Standard_LRS'
  }
}

output invoicesEndpoint string = invoices.outputs.blobEndpoint
EOF
printf "using 'main.bicep'\nparam env = 'prod'\n" > ~/infra/main.prod.bicepparam
mkdir -p ~/incident
cat > ~/incident/pipeline-identity.json <<'EOF'
{
  "name": "id-shop-deploy",
  "clientId": "5d0c9a1e-0000-4000-8000-0000000000d1",
  "principalId": "8e1f2a3b-0000-4000-8000-0000000000d2",
  "type": "Microsoft.ManagedIdentity/userAssignedIdentities"
}
EOF
