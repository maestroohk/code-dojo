# Boss, step 3: release 1.5.0 of the API as a 10% canary on Container Apps. The artefact is
# `az containerapp revision list -n ca-shop-api -g rg-shop-prod -o json`, the Bicep is in ~/infra/main.bicep.
. "$DOJO_FILES/lib.sh"
mkdir -p ~/incident
cat > ~/incident/revisions.json <<'EOF'
[
  { "name": "ca-shop-api--v141", "properties": { "active": false, "createdTime": "2026-10-28T09:12:44Z", "healthState": "None", "replicas": 0, "trafficWeight": 0, "template": { "containers": [ { "image": "crshop.azurecr.io/shop-api:1.4.1" } ] } } },
  { "name": "ca-shop-api--v142", "properties": { "active": true, "createdTime": "2026-11-12T14:03:10Z", "healthState": "Healthy", "replicas": 3, "trafficWeight": 100, "template": { "containers": [ { "image": "crshop.azurecr.io/shop-api:1.4.2" } ] } } }
]
EOF
infra canary.bicep main.bicep
