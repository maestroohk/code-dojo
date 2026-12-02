# Boss, step 1: the app gets 403 ForbiddenByConnection from the vault after the move to a hub-and-spoke network.
# The artefacts are what the on-call engineer collected: the app's nslookup, the zone and link exports, the error.
. "$DOJO_FILES/lib.sh"
SUB=00000000-0000-0000-0000-000000000000
mkdir -p ~/incident
cat > ~/incident/nslookup-from-app.txt <<'EOF'
# az webapp ssh -g rg-shop-prod -n app-shop-api, then:
$ nslookup kv-shop-prod.vault.azure.net
Server:         168.63.129.16
Address:        168.63.129.16#53

Non-authoritative answer:
kv-shop-prod.vault.azure.net    canonical name = kv-shop-prod.privatelink.vaultcore.azure.net.
kv-shop-prod.privatelink.vaultcore.azure.net    canonical name = data-prod-weu.vaultcore.azure.net.
Name:   data-prod-weu.vaultcore.azure.net
Address: 20.61.103.228
EOF
cat > ~/incident/error.json <<'EOF'
{
  "error": {
    "code": "Forbidden",
    "message": "Public network access is disabled and request is not from a trusted service nor via an approved private link.\r\nCaller: appid=6f1c2a7e-0000-4000-8000-000000000001;oid=6f1c2a7e-0000-4000-8000-000000000001;iss=https://sts.windows.net/11111111-1111-1111-1111-111111111111/\r\nVault: kv-shop-prod;location=westeurope",
    "innererror": { "code": "ForbiddenByConnection" }
  }
}
EOF
cat > ~/incident/zones.json <<EOF
[
  { "name": "privatelink.vaultcore.azure.net", "resourceGroup": "rg-hub-dns", "numberOfRecordSets": 4, "numberOfVirtualNetworkLinks": 1,
    "id": "/subscriptions/$SUB/resourceGroups/rg-hub-dns/providers/Microsoft.Network/privateDnsZones/privatelink.vaultcore.azure.net" },
  { "name": "privatelink.database.windows.net", "resourceGroup": "rg-hub-dns", "numberOfRecordSets": 2, "numberOfVirtualNetworkLinks": 2,
    "id": "/subscriptions/$SUB/resourceGroups/rg-hub-dns/providers/Microsoft.Network/privateDnsZones/privatelink.database.windows.net" },
  { "name": "privatelink.blob.core.windows.net", "resourceGroup": "rg-hub-dns", "numberOfRecordSets": 3, "numberOfVirtualNetworkLinks": 2,
    "id": "/subscriptions/$SUB/resourceGroups/rg-hub-dns/providers/Microsoft.Network/privateDnsZones/privatelink.blob.core.windows.net" }
]
EOF
cat > ~/incident/links.json <<EOF
{
  "privatelink.vaultcore.azure.net": [
    { "name": "link-vnet-hub", "registrationEnabled": false, "virtualNetworkLinkState": "Completed",
      "virtualNetwork": { "id": "/subscriptions/$SUB/resourceGroups/rg-hub-net/providers/Microsoft.Network/virtualNetworks/vnet-hub" } }
  ],
  "privatelink.database.windows.net": [
    { "name": "link-vnet-hub", "registrationEnabled": false, "virtualNetworkLinkState": "Completed",
      "virtualNetwork": { "id": "/subscriptions/$SUB/resourceGroups/rg-hub-net/providers/Microsoft.Network/virtualNetworks/vnet-hub" } },
    { "name": "link-vnet-shop-prod", "registrationEnabled": false, "virtualNetworkLinkState": "Completed",
      "virtualNetwork": { "id": "/subscriptions/$SUB/resourceGroups/rg-shop-prod/providers/Microsoft.Network/virtualNetworks/vnet-shop-prod" } }
  ],
  "privatelink.blob.core.windows.net": [
    { "name": "link-vnet-hub", "registrationEnabled": false, "virtualNetworkLinkState": "Completed",
      "virtualNetwork": { "id": "/subscriptions/$SUB/resourceGroups/rg-hub-net/providers/Microsoft.Network/virtualNetworks/vnet-hub" } },
    { "name": "link-vnet-shop-prod", "registrationEnabled": false, "virtualNetworkLinkState": "Completed",
      "virtualNetwork": { "id": "/subscriptions/$SUB/resourceGroups/rg-shop-prod/providers/Microsoft.Network/virtualNetworks/vnet-shop-prod" } }
  ]
}
EOF
cat > ~/incident/vnet-shop-prod.json <<EOF
{ "name": "vnet-shop-prod", "resourceGroup": "rg-shop-prod", "dhcpOptions": { "dnsServers": [] },
  "id": "/subscriptions/$SUB/resourceGroups/rg-shop-prod/providers/Microsoft.Network/virtualNetworks/vnet-shop-prod",
  "addressSpace": { "addressPrefixes": [ "10.20.0.0/16" ] } }
EOF
