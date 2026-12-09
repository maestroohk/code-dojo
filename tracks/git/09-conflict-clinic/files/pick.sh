# Lesson 3: a fix on main lives in a file that does not exist on the release branch (the code moved after the release).
. "$DOJO_FILES/lib.sh"
parcel_repo /opt/dojo/seed
grow 9
tick; git tag -a v1.4.0 -m "Release 1.4.0"
git branch release/1.4
grow 3
write parcel/vat.py 'VAT_PERCENT = 21' '' '' 'def with_vat(net):' '    """Add VAT, rounding half up to a whole cent."""' '    return (net * (100 + VAT_PERCENT) + 50) // 100'
write parcel/quote.py 'from .rates import rate' 'from .vat import with_vat' '' 'EXPRESS_CENTS = 450' '' '' \
  'def quote(zone, grams, express=False):' '    """What the customer pays, in cents."""' '    net = rate(zone, grams)' \
  '    if express:' '        net += EXPRESS_CENTS' '    return with_vat(net)'
commit "Move VAT into its own module" "Marco Rossi"
grow 3
sed -i 's/^    return (net \* (100 + VAT_PERCENT) + 50) \/\/ 100/    net = max(net, 0)\n    return (net * (100 + VAT_PERCENT) + 50) \/\/ 100/' parcel/vat.py
write tests/test_vat.py 'import unittest' '' 'from parcel.vat import with_vat' '' '' 'class VatTests(unittest.TestCase):' \
  '    def test_negative_net_is_free(self):' '        self.assertEqual(with_vat(-100), 0)'
commit "Clamp negative prices to zero before VAT" "Priya Shah"
note fix "$(git rev-parse HEAD)"
grow 2
publish parcel
note main "$(git rev-parse main)"
note release "$(git rev-parse release/1.4)"
cd ~ && rm -rf ~/parcel && git clone -q /srv/git/parcel.git ~/parcel
