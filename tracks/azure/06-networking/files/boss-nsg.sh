# Boss, step 2: after a hardening change, every call from the app to its private endpoints times out.
. "$DOJO_FILES/lib.sh"
infra nsg-app.bicep
mkdir -p ~/incident
cat > ~/incident/app-log.txt <<'EOF'
2026-11-20T08:02:11Z fail: Azure.Core[0] Request [GET] https://kv-shop-prod.vault.azure.net/secrets/PaymentsApiKey failed: A connection attempt failed because the connected party did not properly respond after a period of time (10.20.2.4:443)
2026-11-20T08:02:41Z fail: Microsoft.EntityFrameworkCore.Database.Connection[20004] An error occurred using the connection to database 'shopdb' on server 'tcp:sql-shop-prod.database.windows.net,1433'. Connection Timeout Expired.
EOF
cat > ~/incident/effective-rules.json <<'EOF'
{
  "value": [
    {
      "association": { "subnet": { "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg-shop-prod/providers/Microsoft.Network/virtualNetworks/vnet-shop-prod/subnets/snet-app" } },
      "networkSecurityGroup": { "id": "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg-shop-prod/providers/Microsoft.Network/networkSecurityGroups/nsg-snet-app" },
      "effectiveSecurityRules": [
        { "name": "securityRules/DenyOutboundAll", "direction": "Outbound", "priority": 200, "access": "Deny", "protocol": "All",
          "sourceAddressPrefix": "0.0.0.0/0", "destinationAddressPrefix": "0.0.0.0/0", "destinationPortRange": "0-65535" },
        { "name": "securityRules/AllowPrivateEndpointsHttps", "direction": "Outbound", "priority": 300, "access": "Allow", "protocol": "Tcp",
          "sourceAddressPrefix": "10.20.1.0/24", "destinationAddressPrefix": "10.20.2.0/24", "destinationPortRange": "443-443" },
        { "name": "securityRules/AllowSqlPrivateEndpoint", "direction": "Outbound", "priority": 310, "access": "Allow", "protocol": "Tcp",
          "sourceAddressPrefix": "10.20.1.0/24", "destinationAddressPrefix": "10.20.2.0/24", "destinationPortRange": "1433-1433" },
        { "name": "defaultSecurityRules/AllowVnetOutBound", "direction": "Outbound", "priority": 65000, "access": "Allow", "protocol": "All",
          "sourceAddressPrefix": "VirtualNetwork", "destinationAddressPrefix": "VirtualNetwork", "destinationPortRange": "0-65535" },
        { "name": "defaultSecurityRules/AllowInternetOutBound", "direction": "Outbound", "priority": 65001, "access": "Allow", "protocol": "All",
          "sourceAddressPrefix": "0.0.0.0/0", "destinationAddressPrefix": "Internet", "destinationPortRange": "0-65535" },
        { "name": "defaultSecurityRules/DenyAllOutBound", "direction": "Outbound", "priority": 65500, "access": "Deny", "protocol": "All",
          "sourceAddressPrefix": "0.0.0.0/0", "destinationAddressPrefix": "0.0.0.0/0", "destinationPortRange": "0-65535" }
      ]
    }
  ]
}
EOF
