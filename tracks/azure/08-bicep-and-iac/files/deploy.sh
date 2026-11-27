# Lesson 3: a what-if result a teammate pasted into the pull request, and the repo they want to deploy.
. "$DOJO_FILES/lib.sh"
repo modules
cat > ~/infra/main.bicep <<'EOF'
@allowed([ 'dev', 'prod' ])
param env string
param location string = resourceGroup().location

var accounts = [ 'invoices', 'exports' ]

module storage 'modules/storage.bicep' = [for a in accounts: {
  name: 'storage-${a}'
  params: {
    name: 'stshop${a}${env}'
    location: location
    sku: env == 'prod' ? 'Standard_ZRS' : 'Standard_LRS'
  }
}]
EOF
printf "using 'main.bicep'\nparam env = 'prod'\n" > ~/infra/main.prod.bicepparam
cat > ~/infra/whatif.txt <<'EOF'
$ az deployment group what-if -g rg-shop-prod --parameters main.prod.bicepparam --mode Complete
Note: The result may contain false positive predictions (noise).

Resource and property changes are indicated with these symbols:
  - Delete
  + Create
  ~ Modify
  = Nochange
  * Ignore

The deployment will update the following scope:

Scope: /subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg-shop-prod

  ~ Microsoft.Storage/storageAccounts/stshopinvoicesprod [2024-01-01]
    ~ properties.allowSharedKeyAccess: true => false
    ~ sku.name:                        "Standard_LRS" => "Standard_ZRS"

  + Microsoft.Storage/storageAccounts/stshopexportsprod [2024-01-01]

  - Microsoft.KeyVault/vaults/kv-shop-prod
  - Microsoft.Web/sites/app-shop-api

  = Microsoft.Resources/deployments/storage-invoices

Resource changes: 2 to delete, 1 to create, 1 to modify, 1 no change.
EOF
