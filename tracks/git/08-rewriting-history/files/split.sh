# Lesson 2, first exercise: an insurance branch whose first commit mixes two unrelated changes.
. "$DOJO_FILES/lib.sh"
page_editor
parcel_repo ~/parcel
grow 15
note main "$(git rev-parse main)"
git switch -q -c feature/insurance
write parcel/insurance.py 'def premium(value_cents):' '    """Insurance costs 1% of the declared value, at least 150 cents."""' '    return max(150, value_cents // 100)'
sed -i 's/^from .rates import rate/from .insurance import premium\nfrom .rates import rate/' parcel/quote.py
sed -i 's/^def quote(zone, grams, express=False):/def quote(zone, grams, express=False, insured_value=0):/' parcel/quote.py
sed -i 's/^    return with_vat(net)/    if insured_value:\n        net += premium(insured_value)\n    return with_vat(net)/' parcel/quote.py
sed -i 's/^    zone, grams = argv\[0\], int(argv\[1\])/    if len(argv) < 2:\n        sys.exit("usage: python3 -m parcel.cli ZONE GRAMS [--express]")\n    zone, grams = argv[0], int(argv[1])/' parcel/cli.py
printf '%s\n' '' 'Run it without arguments to see the usage line.' >> README.md
commit "Add parcel insurance and CLI usage message"
write tests/test_insurance.py 'import unittest' '' 'from parcel.quote import quote' '' '' 'class InsuranceTests(unittest.TestCase):' \
  '    def test_minimum_premium(self):' '        self.assertEqual(quote("NL", 1000, insured_value=5000), 889)' '' \
  '    def test_one_percent(self):' '        self.assertEqual(quote("NL", 1000, insured_value=50000), 1313)'
commit "Test insured quotes"
sed -i 's/^- Quotes for the Netherlands/- Quotes for the Netherlands\n- Optional parcel insurance/' CHANGELOG.md
commit "Mention insurance in the changelog"
note tip-tree "$(git rev-parse 'HEAD^{tree}')"
