# Boss, step 2: the order worker cannot read its Service Bus connection secret. The reference answer, and the
# identity and vault exports a teammate pasted into the ticket.
. "$DOJO_FILES/lib.sh"
expect denied 'AzureDiagnostics
| where ResourceProvider == "MICROSOFT.KEYVAULT" and ResultSignature == "Forbidden"
| extend Identity = extract("userAssignedIdentities/([^/]+)", 1, identity_claim_xms_mirid_s), Secret = extract("secrets/([^?]+)", 1, requestUri_s)
| summarize Denied = count(), FirstSeen = min(TimeGenerated) by Identity, Secret'
mkdir -p ~/incident
cat > ~/incident/identity.json <<'EOF'
{
  "clientId": "3a7e5c1d-0000-4000-8000-0000000000c1",
  "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourcegroups/rg-shop-prod/providers/Microsoft.ManagedIdentity/userAssignedIdentities/id-shop-worker",
  "location": "westeurope",
  "name": "id-shop-worker",
  "principalId": "9c2b4e8f-0000-4000-8000-0000000000p1",
  "resourceGroup": "rg-shop-prod",
  "tenantId": "11111111-1111-1111-1111-111111111111",
  "type": "Microsoft.ManagedIdentity/userAssignedIdentities"
}
EOF
sed -i 's/0000000000p1/00000000a1b1/' ~/incident/identity.json
cat > ~/incident/vault.json <<'EOF'
{
  "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg-shop-prod/providers/Microsoft.KeyVault/vaults/kv-shop-prod",
  "name": "kv-shop-prod",
  "properties": { "enableRbacAuthorization": true, "publicNetworkAccess": "Disabled", "vaultUri": "https://kv-shop-prod.vault.azure.net/" }
}
EOF
