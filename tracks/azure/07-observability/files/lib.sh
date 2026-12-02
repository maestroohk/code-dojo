# Shared helpers for this module's scenarios (sourced by the other scripts here). They run as root in the learner's
# home, in a container with the real Azure CLI and Bicep, and `kql`: a small interpreter for the subset of KQL these
# lessons teach, over sample Log Analytics tables (now() is fixed at 2026-11-20 10:00 UTC). No network, no workspace.
set -e -o pipefail

# Private notes for the checks, outside the learner's home.
note() { mkdir -p /opt/dojo/state; printf '%s\n' "$2" > "/opt/dojo/state/$1"; chmod 644 "/opt/dojo/state/$1"; }

# expect NAME QUERY : keep the reference query and its result (CSV) for the checks, in /opt/dojo/state/NAME.{kql,csv}
expect() {
  mkdir -p /opt/dojo/state
  printf '%s\n' "$2" > "/opt/dojo/state/$1.kql"
  kql -f "/opt/dojo/state/$1.kql" --csv > "/opt/dojo/state/$1.csv"
  chmod 644 "/opt/dojo/state/$1.kql" "/opt/dojo/state/$1.csv"
}

# infra FILE [AS] : copy a file from this module's files/ folder into ~/infra
infra() { mkdir -p ~/infra; cp "$DOJO_FILES/$1" ~/infra/"${2:-$(basename "$1")}"; }

mkdir -p ~/answers ~/queries
echo "dojo: setting up the scenario..."
