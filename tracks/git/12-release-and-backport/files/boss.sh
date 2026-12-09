# Boss: release day for 1.6.1.
#   STAGE=1 (default)  main has a bad merged pull request (bulk discount) and two fixes that release/1.6 needs
#   STAGE=2            a shared release-notes branch: you amended your commit, Lena pushed on top of the old one
. "$DOJO_FILES/lib.sh"
parcel_repo /opt/dojo/seed
grow 9
for i in 1 2; do zone_pr; done
tick; git tag -a v1.6.0 -m "Release 1.6.0"
git branch release/1.6
zone_pr

# the pull request that has to come out again
git switch -q -c bulk-discount
sed -i 's/^    return int(row\["base_cents"\]) + int(row\["per_kg_cents"\]) \* kilos/    price = int(row["base_cents"]) + int(row["per_kg_cents"]) * kilos\n    if kilos >= 10:\n        price = price * 90 \/\/ 100\n    return price/' parcel/rates.py
commit "Give 10% off from 10 kg" "Sam Okafor"
printf '\n    def test_bulk_discount(self):\n        self.assertEqual(rate("NL", 10000), 1255)\n' >> tests/test_rates.py
commit "Test the bulk discount" "Sam Okafor"
echo "- Bulk discount from 10 kg" >> CHANGELOG.md
commit "Changelog: bulk discount" "Sam Okafor"
merge_pr bulk-discount "Sam Okafor" "Bulk discount"
note merge "$(git rev-parse HEAD)"
note pr "$pr"
zone_pr

# two fixes, straight on main, that the release line needs
sed -i 's/^    row = load_zones()\[zone\]/    row = load_zones()[zone.strip().upper()]/' parcel/rates.py
write tests/test_input.py 'import unittest' '' 'from parcel.rates import rate' '' '' 'class InputTests(unittest.TestCase):' \
  '    def test_lower_case_zone(self):' '        self.assertEqual(rate(" nl ", 1000), 585)'
commit "Accept zone codes in any case, with spaces" "Marco Rossi"
note fix-b "$(git rev-parse HEAD)"
sed -i 's/^    row = load_zones()\[zone.strip().upper()\]/    if grams < 0:\n        raise ValueError("negative weight")\n    row = load_zones()[zone.strip().upper()]/' parcel/rates.py
printf '\n    def test_negative_weight(self):\n        with self.assertRaises(ValueError):\n            rate("NL", -1)\n' >> tests/test_input.py
commit "Refuse negative weights" "Aiko Tanaka"
note fix-c "$(git rev-parse HEAD)"
zone_pr
git switch -q main

if [ "${STAGE:-1}" = 2 ]; then
  git switch -q -c docs/release-notes
  write docs/release-1.6.1.md "# Release 1.6.1" "" "Bug fixes only." "" "## Changes" "" "- Zone codes are accepted in any case" "- Spaces around a zone code are ignored" "- Negative weights are refused"
  commit "Release notes for 1.6.1"
  note old-notes "$(git rev-parse HEAD)"
  git switch -q main
fi
clone_for_learner
git branch -q --track release/1.6 origin/release/1.6
note main "$(git rev-parse main)"
note release "$(git rev-parse release/1.6)"

if [ "${STAGE:-1}" = 2 ]; then
  git switch -q docs/release-notes
  # Lena adds the upgrade notes on top of your commit and pushes
  ( teammate parcel
    git switch -q docs/release-notes
    printf '\n## Upgrading\n\nNo configuration changes. Restart the quote service after deploying.\n' >> docs/release-1.6.1.md
    commit "Release notes: upgrade steps" "Lena Fischer"
    git push -q origin docs/release-notes
    git rev-parse HEAD > /opt/dojo/state/lena )
  chmod 644 /opt/dojo/state/lena
  rm -rf /opt/dojo/mate
  # meanwhile you amended your commit (a line was missing); you have not fetched since
  sed -i 's/^Bug fixes only\.$/Bug fixes only. The bulk discount is not part of this release./' docs/release-1.6.1.md
  tick; git commit -q -a --amend --no-edit
  note amended "$(git rev-parse HEAD)"
fi
