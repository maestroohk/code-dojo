# Boss, step 1: after a slot swap, production talks to the staging database. The artefacts are what
# `az webapp config appsettings list` printed for both slots, and the app's slotConfigNames.
. "$DOJO_FILES/lib.sh"
mkdir -p ~/incident
host='sql-shop-prod.database.windows.net'
cat > ~/incident/appsettings-production.json <<EOF
[
  { "name": "ASPNETCORE_ENVIRONMENT", "slotSetting": true, "value": "Production" },
  { "name": "Features__NewCheckout", "slotSetting": false, "value": "true" },
  { "name": "Shop__Database", "slotSetting": false, "value": "Server=tcp:$host;Database=shopdb-staging;Authentication=Active Directory Default" },
  { "name": "APPLICATIONINSIGHTS_CONNECTION_STRING", "slotSetting": true, "value": "InstrumentationKey=00000000-0000-0000-0000-000000000001;IngestionEndpoint=https://westeurope-5.in.applicationinsights.azure.com/" }
]
EOF
cat > ~/incident/appsettings-staging.json <<EOF
[
  { "name": "ASPNETCORE_ENVIRONMENT", "slotSetting": true, "value": "Staging" },
  { "name": "Features__NewCheckout", "slotSetting": false, "value": "false" },
  { "name": "Shop__Database", "slotSetting": false, "value": "Server=tcp:$host;Database=shopdb;Authentication=Active Directory Default" },
  { "name": "APPLICATIONINSIGHTS_CONNECTION_STRING", "slotSetting": true, "value": "InstrumentationKey=00000000-0000-0000-0000-000000000002;IngestionEndpoint=https://westeurope-5.in.applicationinsights.azure.com/" }
]
EOF
cat > ~/incident/timeline.txt <<'EOF'
09:58  az webapp deployment slot swap -g rg-shop-prod -n app-shop-api --slot staging --target-slot production
10:01  swap completed
10:07  support: "orders placed since 10:00 are missing from the back office"
10:12  back office reads shopdb; the new orders are in shopdb-staging
EOF
infra swap.bicep main.bicep
