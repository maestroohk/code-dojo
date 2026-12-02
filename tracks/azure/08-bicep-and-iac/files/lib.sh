# Shared helpers for this module's scenarios (sourced by the other scripts here). They run as root in the learner's
# home, in a container with the real Azure CLI and Bicep CLI and no network (so no subscription: Bicep compiles and
# lints for real, `dojo-arm FILE` shows the compiled resources, `dojo-azparse SCRIPT` checks az commands).
set -e -o pipefail

# Private notes for the checks, outside the learner's home.
note() { mkdir -p /opt/dojo/state; printf '%s\n' "$2" > "/opt/dojo/state/$1"; chmod 644 "/opt/dojo/state/$1"; }

# repo NAME : copy the folder files/NAME (a small IaC repository) to ~/infra
repo() { rm -rf ~/infra; mkdir -p ~/infra; cp -r "$DOJO_FILES/$1/." ~/infra/; }

mkdir -p ~/answers
echo "dojo: setting up the scenario..."
