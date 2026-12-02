# Shared helpers for this module's scenarios (sourced by the other scripts here). They run as root in the learner's
# home, in a container with the real Azure CLI, Bicep and Azurite, and no network (so no subscription: the exports in
# ~/exports are what `az ... -o json` printed on a real one, with example names and ids).
set -e -o pipefail
. /usr/local/lib/dojo/azurite.env

# Private notes for the checks, outside the learner's home.
note() { mkdir -p /opt/dojo/state; printf '%s\n' "$2" > "/opt/dojo/state/$1"; chmod 644 "/opt/dojo/state/$1"; }

# export NAME : write one of the sample exports (data.py) to ~/exports/NAME.json
export_json() { mkdir -p ~/exports; python3 "$DOJO_FILES/data.py" "$1" > ~/exports/"$1".json; }

mkdir -p ~/answers
echo "dojo: setting up the scenario..."
