# Shared helpers for this module's scenarios (sourced by the other scripts here). They run as root in the learner's
# home, in a container with the real Azure CLI and Bicep and no network (so no subscription: Bicep files compile and
# lint for real, and `dojo-arm FILE` shows the compiled resources the checks look at).
set -e -o pipefail

# Private notes for the checks, outside the learner's home.
note() { mkdir -p /opt/dojo/state; printf '%s\n' "$2" > "/opt/dojo/state/$1"; chmod 644 "/opt/dojo/state/$1"; }

# infra FILE... : copy Bicep (or other) files from this module's files/ folder into ~/infra
infra() { mkdir -p ~/infra; for f in "$@"; do cp "$DOJO_FILES/$f" ~/infra/"$(basename "$f")"; done; }

mkdir -p ~/answers
echo "dojo: setting up the scenario..."
