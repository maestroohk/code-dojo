# Shared helpers for this module's scenarios (sourced by the other scripts here). They run as root in the learner's
# home, in a container with the real Azure CLI, Bicep and Azurite (the official storage emulator) and no network.
# AZURITE_CONNECTION_STRING, AZURITE_ACCOUNT_KEY and AZURITE_BLOB are set in every shell of this image.
set -e -o pipefail

# Private notes for the checks, outside the learner's home.
note() { mkdir -p /opt/dojo/state; printf '%s\n' "$2" > "/opt/dojo/state/$1"; chmod 644 "/opt/dojo/state/$1"; }

# infra FILE [AS] : copy a file from this module's files/ folder into ~/infra (as AS, default its own name)
infra() { mkdir -p ~/infra; cp "$DOJO_FILES/$1" ~/infra/"${2:-$(basename "$1")}"; }

# blob CONTAINER NAME TEXT : upload a small blob to Azurite
blob() { printf '%s\n' "$3" > /tmp/dojo-blob; az storage blob upload -c "$1" -n "$2" -f /tmp/dojo-blob --overwrite --no-progress --connection-string "$AZURITE_CONNECTION_STRING" -o none; }

mkdir -p ~/answers
echo "dojo: setting up the scenario..."
