# The "shop" monorepo on origin (/srv/git/shop.git): four areas, 40-odd commits, heavy assets, release tags,
# a submodule (vendor/zonedata, its own origin), a commit-msg hook in .githooks, and a token that was committed
# and "removed" again. SCEN chooses what the learner starts with:
#   clone (default)  nothing local: the learner clones
#   ci               ~/ci is a --depth 1 clone, as a build agent made it
#   sub              ~/shop is a plain clone without its submodule; zonedata has a newer release v2
#   full             ~/shop is a plain, complete clone (submodule initialised)
. "$DOJO_FILES/lib.sh"
. "$DOJO_FILES/probe.sh"

# ---- the submodule's own repository
fresh_repo /opt/dojo/zonedata
write zones.csv "code,name,base_cents,per_kg_cents" "NL,Netherlands,495,90" "BE,Belgium,595,110" "DE,Germany,695,120"
write README.md "# zonedata" "" "Shipping zones, maintained by the logistics team. Released as tags v1, v2, ..."
commit "Zone data, May 2026" "Aiko Tanaka"
tick; git tag -a v1 -m "zonedata v1"
publish zonedata
note zonedata-v1 "$(git rev-parse HEAD)"

# ---- the monorepo
fresh_repo /opt/dojo/seed
write README.md "# shop" "" "Everything the web shop runs on. Areas: services/parcel, services/billing, web, docs." "" \
  "Commit subjects start with a ticket: PARCEL-123: ..., BILL-45: ..., WEB-7: ..., DOCS-3: ..."
write .gitignore "__pycache__/" "*.pyc" ".env"
write .githooks/commit-msg '#!/bin/sh' '# Subjects start with a ticket id. Merges and reverts are exempt.' 'subject=$(head -n 1 "$1")' \
  'case "$subject" in "Merge "*|"Revert "*|"Reapply "*) exit 0 ;; esac' \
  'if ! printf "%s\n" "$subject" | grep -Eq "^(PARCEL|BILL|WEB|DOCS)-[0-9]+: "; then' \
  '  echo "commit-msg: the subject must start with a ticket, for example PARCEL-123: Fix the rate table" >&2' '  exit 1' 'fi'
chmod +x .githooks/commit-msg
commit "DOCS-1: Start the shop repository" "Lena Fischer"

write services/parcel/README.md "# parcel" "" "Quotes shipping prices."
write services/parcel/parcel/__init__.py ''
write services/parcel/parcel/rates.py 'import csv' 'import pathlib' '' 'ZONES = pathlib.Path(__file__).parents[3] / "vendor" / "zonedata" / "zones.csv"' '' '' \
  'def rate(zone, grams):' '    with ZONES.open() as f:' '        row = {r["code"]: r for r in csv.DictReader(f)}[zone]' \
  '    return int(row["base_cents"]) + int(row["per_kg_cents"]) * -(-grams // 1000)'
write services/parcel/tests/__init__.py ''
write services/parcel/tests/test_rates.py 'import unittest' '' 'from parcel.rates import rate' '' '' 'class RateTests(unittest.TestCase):' \
  '    def test_one_kilo(self):' '        self.assertEqual(rate("NL", 1000), 585)'
printf 'test:\n\tpython3 -m unittest discover -q -s tests -t .\n\n.PHONY: test\n' > services/parcel/Makefile
commit "PARCEL-101: Add the rate function" "Priya Shah"
git submodule -q add /srv/git/zonedata.git vendor/zonedata 2> /dev/null
commit "PARCEL-102: Take zone data from the logistics team's repository" "Priya Shah"

write services/billing/README.md "# billing" "" "Invoices and payment callbacks."
write services/billing/billing/invoice.py 'def total(lines):' '    return sum(qty * cents for qty, cents in lines)'
commit "BILL-11: Start the billing service" "Sam Okafor"
write web/index.html '<!doctype html>' '<title>Shop</title>' '<h1>Shop</h1>'
commit "WEB-1: Start the storefront" "Marco Rossi"

n=0
area_commit() {   # area_commit: the next small commit in one of the four areas, by the next teammate
  n=$((n + 1))
  local who="${TEAM[$(( n % ${#TEAM[@]} ))]}"
  case $(( n % 4 )) in
    0) echo "- Parcel note $n" >> services/parcel/README.md; commit "PARCEL-$((102 + n)): Document rate rule $n" "$who" ;;
    1) echo "def rule_$n(cents):    return cents + $n" >> services/billing/billing/invoice.py; commit "BILL-$((11 + n)): Add invoice rule $n" "$who" ;;
    2) mkdir -p web/assets; head -c 150000 /dev/urandom | base64 > "web/assets/hero-$n.b64"
       commit "WEB-$((1 + n)): Add hero image $n" "$who" ;;
    3) write "docs/note-$n.md" "# Note $n" "" "Decision record $n."; commit "DOCS-$((1 + n)): Record decision $n" "$who" ;;
  esac
}
for i in 1 2 3 4 5 6 7 8 9 10; do area_commit; done
tick; git tag -a v2026.05 -m "Release 2026.05"

# the leak: a token typed into a settings file. The value is a made-up placeholder, not a credential of any real service.
write services/billing/billing/settings.py 'PAYMENT_URL = "https://pay.example.com/v2"' 'API_TOKEN = "dojo-fake-token-not-real-0000"'
commit "BILL-31: Add billing settings" "Sam Okafor"
note leak "$(git rev-parse HEAD)"
for i in 1 2 3 4 5 6; do area_commit; done
tick; git tag -a v2026.06 -m "Release 2026.06"
git branch release/2026.06
for i in 1 2 3; do area_commit; done
write services/billing/billing/settings.py 'import os' '' 'PAYMENT_URL = "https://pay.example.com/v2"' 'API_TOKEN = os.environ["BILLING_API_TOKEN"]'
commit "BILL-40: Read the billing token from the environment" "Sam Okafor"
note unleak "$(git rev-parse HEAD)"
for i in 1 2 3 4 5 6 7; do area_commit; done
tick; git tag -a v2026.07 -m "Release 2026.07"
for i in 1 2 3 4; do area_commit; done
publish shop
note main "$(git rev-parse main)"
note describe "$(git describe main)"

case "${SCEN:-clone}" in
  ci)
    git clone -q --depth 1 file:///srv/git/shop.git ~/ci ;;
  sub)
    ( cd /opt/dojo/zonedata
      echo "FR,France,795,130" >> zones.csv
      commit "Zone data, June 2026: France" "Aiko Tanaka"
      tick; git tag -a v2 -m "zonedata v2"
      git push -q origin main v2
      git rev-parse HEAD > /opt/dojo/state/zonedata-v2 )
    chmod 644 /opt/dojo/state/zonedata-v2
    git clone -q /srv/git/shop.git ~/shop ;;
  full)
    git clone -q --recurse-submodules /srv/git/shop.git ~/shop 2> /dev/null ;;
esac
