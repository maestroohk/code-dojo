# Lesson 1: your branch made the express surcharge depend on the zone; main raised the old flat surcharge.
. "$DOJO_FILES/lib.sh"
parcel_repo ~/parcel
grow 9
git switch -q -c feature/express-zones
sed -i 's/^EXPRESS_CENTS = 450/EXPRESS_CENTS = {"NL": 450, "BE": 550}\nEXPRESS_DEFAULT_CENTS = 650/' parcel/quote.py
sed -i 's/^        net += EXPRESS_CENTS/        net += EXPRESS_CENTS.get(zone, EXPRESS_DEFAULT_CENTS)/' parcel/quote.py
commit "Make the express surcharge depend on the zone"
write tests/test_express_zones.py 'import unittest' '' 'from parcel.quote import quote' '' '' 'class ExpressZoneTests(unittest.TestCase):' \
  '    def test_belgium(self):' '        self.assertEqual(quote("BE", 1000, express=True), 1519)' '' \
  '    def test_other_zones_pay_the_default(self):' '        self.assertEqual(quote("DE", 1000, express=True), 1773)'
commit "Test express surcharges per zone"
git switch -q main
grow 3
sed -i 's/^EXPRESS_CENTS = 450/EXPRESS_CENTS = 495/' parcel/quote.py
sed -i 's/1252/1307/' tests/test_quote.py
commit "Raise the express surcharge to 4.95" "Lena Fischer"
grow 2
note main "$(git rev-parse main)"
git switch -q feature/express-zones
note ours "$(git rev-parse HEAD)"
