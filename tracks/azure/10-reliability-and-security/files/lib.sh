# Shared helpers for this module's scenarios (sourced by the other scripts here). They run as root in the learner's
# home, in a container with the real Azure CLI and Bicep and no network (so no subscription: Bicep files compile and
# lint for real, `dojo-arm FILE` shows the compiled resources, and the exports in ~/review are shaped like real
# `az security assessment list` and `az policy state list` output, with example names and fake ids).
set -e -o pipefail

# Private notes for the checks, outside the learner's home.
note() { mkdir -p /opt/dojo/state; printf '%s\n' "$2" > "/opt/dojo/state/$1"; chmod 644 "/opt/dojo/state/$1"; }

# infra FILE [AS] : copy a file from this module's files/ folder into ~/infra (as AS, default its own name)
infra() { mkdir -p ~/infra; cp "$DOJO_FILES/$1" ~/infra/"${2:-$(basename "$1")}"; }

mkdir -p ~/answers
echo "dojo: setting up the scenario..."
