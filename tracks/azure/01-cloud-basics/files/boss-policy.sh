# Boss, step 1: a deployment Azure Policy refused, with the error az printed and the policy assignment behind it.
. "$DOJO_FILES/lib.sh"
mkdir -p ~/incident ~/infra
python3 "$DOJO_FILES/data.py" deny > ~/incident/deploy-error.json
python3 "$DOJO_FILES/data.py" policy > ~/incident/policy-assignment.json
cp "$DOJO_FILES/reports.bicep" ~/infra/main.bicep
cat > ~/infra/main.parameters.json <<'EOF'
{
  "$schema": "https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#",
  "contentVersion": "1.0.0.0",
  "parameters": {
    "name": { "value": "stshopreports" },
    "location": { "value": "eastus" }
  }
}
EOF
