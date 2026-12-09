# Lesson 2: a three-commit branch about a weight limit; main got the same limit from a teammate, written differently.
. "$DOJO_FILES/lib.sh"
parcel_repo ~/parcel
grow 9
git switch -q -c feature/weight-limit
sed -i 's/^    row = load_zones()\[zone\]/    if grams > 30000:\n        raise ValueError("parcels are limited to 30 kg")\n    row = load_zones()[zone]/' parcel/rates.py
commit "Add a weight limit of 30 kg"
printf '%s\n' '' 'Parcels heavier than the weight limit are refused.' >> README.md
commit "Explain the weight limit in the README"
sed -i -e 's/grams > 30000/grams > 31500/' -e 's/limited to 30 kg/limited to 31.5 kg/' parcel/rates.py
commit "Raise the weight limit to 31.5 kg"
git switch -q main
grow 2
sed -i 's/^import pathlib/import pathlib\n\nMAX_GRAMS = 30000/' parcel/rates.py
sed -i 's/^    row = load_zones()\[zone\]/    if grams > MAX_GRAMS:\n        raise ValueError(f"heavier than {MAX_GRAMS} g")\n    row = load_zones()[zone]/' parcel/rates.py
write tests/test_limit.py 'import unittest' '' 'from parcel.rates import rate' '' '' 'class LimitTests(unittest.TestCase):' \
  '    def test_at_the_old_limit(self):' '        self.assertEqual(rate("NL", 30000), 3195)' '' \
  '    def test_over_the_limit(self):' '        with self.assertRaises(ValueError):' '            rate("NL", 30001)'
commit "Reject parcels heavier than 30 kg" "Marco Rossi"
grow 4
note main "$(git rev-parse main)"
git switch -q feature/weight-limit
