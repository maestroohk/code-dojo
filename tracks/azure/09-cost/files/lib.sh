# Shared helpers for this module's scenarios (sourced by the other scripts here). They run as root in the learner's
# home, in a container with the real Azure CLI and Bicep and no network (so no subscription: the cost export in
# ~/exports is shaped like a Cost Management FOCUS export, with example names and example prices).
set -e -o pipefail

# Private notes for the checks, outside the learner's home.
note() { mkdir -p /opt/dojo/state; printf '%s\n' "$2" > "/opt/dojo/state/$1"; chmod 644 "/opt/dojo/state/$1"; }

# infra FILE [AS] : copy a file from this module's files/ folder into ~/infra (as AS, default its own name)
infra() { mkdir -p ~/infra; cp "$DOJO_FILES/$1" ~/infra/"${2:-$(basename "$1")}"; }

# costs : write the November cost export to ~/exports/costs-2026-11.csv
costs() { mkdir -p ~/exports; python3 "$DOJO_FILES/costdata.py" > ~/exports/costs-2026-11.csv; }

mkdir -p ~/answers
echo "dojo: setting up the scenario..."
