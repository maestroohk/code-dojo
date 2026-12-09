# Lessons 2 and 3: a maintained release branch.
#   STAGE=1 (default)  release/1.5 has v1.5.0 and v1.5.1; main has three fixes in a row, the first already backported
#   STAGE=2            the backport is done (v1.5.2), main has moved on to v1.6.0 and v1.6.1; a bug sits in some releases
. "$DOJO_FILES/lib.sh"
parcel_repo /opt/dojo/seed
grow 6
tick; git tag -a v1.5.0 -m "Release 1.5.0"
git branch release/1.5
grow 4

fix_negative() {
  sed -i 's/^    row = load_zones()\[zone\]/    if grams < 0:\n        raise ValueError("negative weight")\n    row = load_zones()[zone]/' parcel/rates.py
  printf '\n    def test_negative_weight(self):\n        with self.assertRaises(ValueError):\n            rate("NL", -1)\n' >> tests/test_rates.py
}
fix_negative
commit "Refuse negative weights" "Priya Shah"
note fix-a "$(git rev-parse HEAD)"
# ... which was backported the same day, and released as 1.5.1
git switch -q release/1.5
tick; as "Priya Shah" cherry-pick -x "$(cat /opt/dojo/state/fix-a)" > /dev/null
tick; git tag -a v1.5.1 -m "Release 1.5.1"
git switch -q main

sed -i 's/^    row = load_zones()\[zone\]/    row = load_zones()[zone.strip()]/' parcel/rates.py
printf '\n    def test_spaces_around_zone(self):\n        self.assertEqual(rate(" NL ", 1000), 585)\n' >> tests/test_rates.py
commit "Strip spaces from zone codes" "Marco Rossi"
note fix-b "$(git rev-parse HEAD)"
sed -i 's/^    row = load_zones()\[zone.strip()\]/    if grams > 30000:\n        raise ValueError("over 30 kg")\n    row = load_zones()[zone.strip()]/' parcel/rates.py
printf '\n    def test_too_heavy(self):\n        with self.assertRaises(ValueError):\n            rate("NL", 30001)\n' >> tests/test_rates.py
commit "Refuse weights over 30 kg" "Aiko Tanaka"
note fix-c "$(git rev-parse HEAD)"
grow 5

if [ "${STAGE:-1}" = 2 ]; then
  git switch -q release/1.5
  tick; as "Lena Fischer" cherry-pick -x "$(cat /opt/dojo/state/fix-b)" "$(cat /opt/dojo/state/fix-c)" > /dev/null
  tick; git tag -a v1.5.2 -m "Release 1.5.2"
  git switch -q main
  grow 2
  sed -i 's/^    return (net \* (100 + VAT_PERCENT) + 50) \/\/ 100/    return round(net * (100 + VAT_PERCENT) \/ 100)/' parcel/quote.py
  commit "Simplify the VAT rounding" "Sam Okafor"
  note bug "$(git rev-parse HEAD)"
  grow 3
  tick; git tag -a v1.6.0 -m "Release 1.6.0"
  git branch release/1.6
  grow 4
  git switch -q release/1.6
  sed -i 's/Quotes shipping prices for the web shop\./Quotes shipping prices for the web shop (release 1.6)./' README.md
  commit "Note the release line in the README" "Lena Fischer"
  tick; git tag -a v1.6.1 -m "Release 1.6.1"
  git switch -q main
  sed -i 's/^    return round(net \* (100 + VAT_PERCENT) \/ 100)/    return (net * (100 + VAT_PERCENT) + 50) \/\/ 100/' parcel/quote.py
  write tests/test_vat.py 'import unittest' '' 'from parcel.quote import with_vat' '' '' 'class VatTests(unittest.TestCase):' \
    '    def test_half_a_cent_rounds_up(self):' '        self.assertEqual(with_vat(1250), 1513)'
  commit "Round VAT half up again" "Priya Shah"
  note fix "$(git rev-parse HEAD)"
  grow 3
  tick; git tag -a v1.7.0 -m "Release 1.7.0"
  grow 4
fi
git switch -q main
clone_for_learner
git branch -q --track release/1.5 origin/release/1.5
[ "${STAGE:-1}" = 1 ] || git branch -q --track release/1.6 origin/release/1.6
note main "$(git rev-parse main)"
note release "$(git rev-parse release/1.5)"
[ "${STAGE:-1}" = 1 ] || note release16 "$(git rev-parse release/1.6)"
