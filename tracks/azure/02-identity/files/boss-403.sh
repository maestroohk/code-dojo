# Boss, step 1: the API was rebuilt in a DR drill and now gets 403 from the vault. The error from the app's log, and
# the vault's role assignments as `az role assignment list --scope <vault> --include-inherited -o json` printed them.
. "$DOJO_FILES/lib.sh"
mkdir -p ~/incident
S=/subscriptions/00000000-0000-0000-0000-000000000000
KV=$S/resourceGroups/rg-shop-prod/providers/Microsoft.KeyVault/vaults/kv-shop-prod
cat > ~/incident/app-error.txt <<EOF
2026-11-30T07:42:13Z fail: Shop.Api.Startup[0]
      Azure.RequestFailedException: Caller is not authorized to perform action on resource.
      If role assignments, deny assignments or role definitions were changed recently, please observe propagation time.
      Caller: appid=5d1e0c7a-0000-4000-8000-0000000000a1;oid=9b3f2e11-0000-4000-8000-0000000000b2;iss=https://sts.windows.net/11111111-1111-1111-1111-111111111111/
      Action: 'Microsoft.KeyVault/vaults/secrets/getSecret/action'
      Resource: '$(echo "$KV" | tr 'A-Z' 'a-z')/secrets/paymentsapikey'
      Assignment: (not found)
      DenyAssignmentId: null
      DecisionReason: null
      Vault: kv-shop-prod;location=westeurope
      Status: 403 (Forbidden)
      ErrorCode: Forbidden
      Content: {"error":{"code":"Forbidden","message":"Caller is not authorized to perform action on resource. ...","innererror":{"code":"ForbiddenByRbac"}}}
EOF
cat > ~/incident/assignments.json <<EOF
[
  {
    "id": "$KV/providers/Microsoft.Authorization/roleAssignments/0d7a1c55-1111-4000-8000-000000000001",
    "principalId": "4c8e9a02-0000-4000-8000-0000000000c3",
    "principalName": "",
    "principalType": "ServicePrincipal",
    "roleDefinitionId": "$S/providers/Microsoft.Authorization/roleDefinitions/4633458b-17de-408a-b874-0445c86b69e6",
    "roleDefinitionName": "Key Vault Secrets User",
    "scope": "$KV"
  },
  {
    "id": "$KV/providers/Microsoft.Authorization/roleAssignments/0d7a1c55-1111-4000-8000-000000000002",
    "principalId": "9b3f2e11-0000-4000-8000-0000000000b2",
    "principalName": "5d1e0c7a-0000-4000-8000-0000000000a1",
    "principalType": "ServicePrincipal",
    "roleDefinitionId": "$S/providers/Microsoft.Authorization/roleDefinitions/21090545-7ca7-4776-b22c-e363652d74d2",
    "roleDefinitionName": "Key Vault Reader",
    "scope": "$KV"
  },
  {
    "id": "$S/resourceGroups/rg-shop-prod/providers/Microsoft.Authorization/roleAssignments/0d7a1c55-1111-4000-8000-000000000003",
    "principalId": "7a00d3c4-0000-4000-8000-0000000000d4",
    "principalName": "grp-shop-oncall",
    "principalType": "Group",
    "roleDefinitionId": "$S/providers/Microsoft.Authorization/roleDefinitions/acdd72a7-3385-48ef-bd42-f606fba81ae7",
    "roleDefinitionName": "Reader",
    "scope": "$S/resourceGroups/rg-shop-prod"
  }
]
EOF
