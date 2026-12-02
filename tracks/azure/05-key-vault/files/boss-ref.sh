# Boss, steps 1 and 2: after the platform team moved app-shop-api to a user-assigned identity, the payment API
# key setting no longer resolves. The artefacts are what az printed; the app's Bicep is ~/infra/main.bicep.
. "$DOJO_FILES/lib.sh"
mkdir -p ~/incident
sub=/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg-shop-prod/providers
cat > ~/incident/appsettings.json <<'EOF'
[
  { "name": "ASPNETCORE_ENVIRONMENT", "slotSetting": true, "value": "Production" },
  { "name": "Payments__ApiKey", "slotSetting": false, "value": "@Microsoft.KeyVault(SecretUri=https://kv-shop-prod.vault.azure.net/secrets/PaymentsApiKey/)" }
]
EOF
cat > ~/incident/configreferences.json <<'EOF'
{
  "value": [
    { "name": "Payments__ApiKey", "properties": {
        "reference": "@Microsoft.KeyVault(SecretUri=https://kv-shop-prod.vault.azure.net/secrets/PaymentsApiKey/)",
        "status": "MSINotEnabled",
        "vaultName": "kv-shop-prod", "secretName": "PaymentsApiKey", "secretVersion": "",
        "identityType": "SystemAssigned",
        "details": "The app does not have a system-assigned managed identity, and keyVaultReferenceIdentity is not set to a user-assigned identity." } }
  ]
}
EOF
cat > ~/incident/identity.json <<EOF
{
  "principalId": null,
  "tenantId": "11111111-1111-1111-1111-111111111111",
  "type": "UserAssigned",
  "userAssignedIdentities": {
    "$sub/Microsoft.ManagedIdentity/userAssignedIdentities/id-shop-api": {
      "clientId": "3c9e1f2a-7b44-4d1e-9a6f-0d2b8c5e7a11",
      "principalId": "8d4f2c61-5a3b-4e7d-b912-6c0a1e9f3b25"
    }
  }
}
EOF
cat > ~/incident/role-assignments.json <<EOF
[
  { "id": "$sub/Microsoft.KeyVault/vaults/kv-shop-prod/providers/Microsoft.Authorization/roleAssignments/5b0e3f7a-1c2d-4e5f-8a9b-0c1d2e3f4a5b",
    "principalId": "e7a91c3d-0f2b-4c6e-8d15-3b9a7f2e6c40", "principalName": "", "principalType": "ServicePrincipal",
    "roleDefinitionName": "Key Vault Secrets User", "scope": "$sub/Microsoft.KeyVault/vaults/kv-shop-prod" },
  { "id": "$sub/Microsoft.KeyVault/vaults/kv-shop-prod/providers/Microsoft.Authorization/roleAssignments/9c8d7e6f-5a4b-4c3d-9e2f-1a0b9c8d7e6f",
    "principalId": "8d4f2c61-5a3b-4e7d-b912-6c0a1e9f3b25", "principalName": "id-shop-api", "principalType": "ServicePrincipal",
    "roleDefinitionName": "Key Vault Reader", "scope": "$sub/Microsoft.KeyVault/vaults/kv-shop-prod" }
]
EOF
cat > ~/incident/notes.md <<'EOF'
- 2026-11-19: platform team removed the system-assigned identity from app-shop-api and attached id-shop-api.
- The first role assignment (principalName empty) belonged to the old system-assigned identity; the portal shows it as "Identity not found".
EOF
infra refapp.bicep main.bicep
