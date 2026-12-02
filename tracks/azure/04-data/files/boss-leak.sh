# Boss, step 1: a SAS URL for the documents account turned up in a public gist. The SAS is a real account SAS,
# generated here with the Azure CLI (signed with Azurite's key), so the learner can read its fields for real.
. "$DOJO_FILES/lib.sh"
mkdir -p ~/incident
sas=$(az storage account generate-sas --services bfqt --resource-types sco --permissions rwdlacup --expiry 2027-12-31T23:59Z --connection-string "$AZURITE_CONNECTION_STRING" -o tsv)
cat > ~/incident/ticket.md <<EOF
SEC-2231: credential found in a public gist (secret scanning alert)

Found in a gist by "contoso-partner-dev", posted 2026-11-18:

    https://stshopdocs.blob.core.windows.net/?$sas

The storage diagnostic log shows this token's requests since 2026-11-18 signed with key1 of stshopdocs.
Apps on stshopdocs (app-shop-api, func-shop-worker) authenticate with their managed identities.
EOF
