# Boss, step 3: the staging pipeline needs to sign in as the deploy identity too.
. "$DOJO_FILES/lib.sh"
mkdir -p ~/incident
cat > ~/incident/ticket.txt <<'EOF'
SHOP-2291  Staging deploys fail at "Azure Login"
  Error: AADSTS700213: No matching federated identity record found for presented assertion subject
  'repo:contoso/shop:environment:staging'. Check your federated identity credential Subject, Audience and Issuer
  against the presented assertion.
  Identity: id-shop-deploy (resource group rg-shop-prod). It already trusts environment:production.
  Please add staging. No client secrets.
EOF
