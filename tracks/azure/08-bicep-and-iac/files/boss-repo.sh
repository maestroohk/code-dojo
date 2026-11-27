# Boss: the order service's broken IaC repository, in ~/infra, with the CI log that failed.
. "$DOJO_FILES/lib.sh"
repo broken
printf "using 'main.bicep'\nparam env = 'prod'\nparam sqlAdminPassword = readEnvironmentVariable('SQL_ADMIN_PASSWORD', '')\n" > ~/infra/main.prod.bicepparam
mkdir -p ~/incident
cat > ~/incident/ci.log <<'EOF'
Run az bicep lint --file infra/main.bicep
WARNING: infra/main.bicep(5,7) : Warning no-unused-params: Parameter "owner" is declared but never used.
WARNING: infra/main.bicep(14,15) : Warning no-hardcoded-location: A resource location should not use a hard-coded string or variable value.
WARNING: infra/main.bicep(28,8) : Warning outputs-should-not-contain-secrets: Outputs should not contain secrets. Found possible secret: secure value 'sqlAdminPassword'
Error: lint warnings are treated as errors in this pipeline (az bicep lint ... || exit 1)
Run az bicep build --file infra/main.bicep
ERROR: infra/main.bicep(15,5) : Error BCP037: The property "skuName" is not allowed on objects of type "params". Permissible properties include "sku", "tags".
Error: Process completed with exit code 1.
EOF
