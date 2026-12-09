# Lesson 3: things no ref and no reflog points to.
#   STAGE=1 (default)  `git stash clear` threw away three stashes; one of them was a day of work
#   STAGE=2            a file was staged (twice) but never committed, then `git reset --hard` removed it
. "$DOJO_FILES/lib.sh"
cloned_parcel 12
note main "$(git rev-parse main)"

if [ "${STAGE:-1}" = 1 ]; then
  sed -i 's/^    row = load_zones()\[zone\]/    row = load_zones()[zone]\n    print("DEBUG row", row)/' parcel/rates.py
  tick; git stash push -q -m "debug prints"
  write parcel/customs.py 'NON_EU = {"NO", "CH", "UK", "US", "CA", "JP", "AU"}' '' '' 'def needs_form(zone, value_cents):' \
    '    """CN22 under 425 euros, CN23 above; nothing inside the EU."""' '    if zone not in NON_EU:' '        return None' \
    '    return "CN22" if value_cents < 42500 else "CN23"'
  write tests/test_customs.py 'import unittest' '' 'from parcel.customs import needs_form' '' '' 'class CustomsTests(unittest.TestCase):' \
    '    def test_eu_needs_nothing(self):' '        self.assertIsNone(needs_form("NL", 10000))' '' \
    '    def test_small_parcel_to_norway(self):' '        self.assertEqual(needs_form("NO", 10000), "CN22")'
  tick; git stash push -q -u -m "customs form draft"
  note customs "$(git rev-parse stash@{0})"
  echo "TODO: ask Lena about Saturday delivery" >> docs/zones.md
  tick; git stash push -q -m "note to self"
  git stash clear
else
  write docs/returns-policy.md "# Returns" "" "Customers can return a parcel within 30 days."
  git add docs/returns-policy.md
  write docs/returns-policy.md "# Returns" "" "Customers can return a parcel within 30 days." "The return label is free inside the Netherlands and costs 3.95 elsewhere." \
    "" "## Refunds" "" "Refunds are paid within 5 working days after the parcel arrives at the returns desk."
  git add docs/returns-policy.md
  note policy "$(git rev-parse :docs/returns-policy.md)"
  echo "- Returns policy" >> CHANGELOG.md
  git reset -q --hard
fi
