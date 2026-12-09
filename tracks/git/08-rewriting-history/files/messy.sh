# Lesson 1 and the cold rebuild: a pickup-points branch with seven honest but messy commits on top of a team history.
# STAGE=2 starts where the first exercise ends (debug commit dropped, subject reworded).
. "$DOJO_FILES/lib.sh"
page_editor
parcel_repo ~/parcel
grow 12
note main "$(git rev-parse main)"
git switch -q -c feature/pickup-points
write parcel/pickup.py 'POINTS = {' '    "NL": ["Utrecht Centraal", "Rotterdam Blaak"],' '    "BE": ["Antwerpen Zuid"],' '}' '' '' \
  'def pickup_points(zone):' '    """Pickup adresses in this zone."""' '    return POINTS.get(zone, [])'
commit "Add pickup point model"
write parcel/pickup.py 'POINTS = {' '    "NL": ["Utrecht Centraal", "Rotterdam Blaak"],' '    "BE": ["Antwerpen Zuid"],' '}' 'PICKUP_DISCOUNT_CENTS = 100' '' '' \
  'def pickup_points(zone):' '    """Pickup adresses in this zone."""' '    return POINTS.get(zone, [])' '' '' \
  'def has_pickup(zone):' '    return bool(pickup_points(zone))'
commit "wip"
sed -i 's/^def quote(zone, grams, express=False):/def quote(zone, grams, express=False, pickup=False):/' parcel/quote.py
sed -i 's/^from .rates import rate/from .pickup import PICKUP_DISCOUNT_CENTS, has_pickup\nfrom .rates import rate/' parcel/quote.py
sed -i 's/^    return with_vat(net)/    if pickup and has_pickup(zone):\n        net -= PICKUP_DISCOUNT_CENTS\n    return with_vat(net)/' parcel/quote.py
commit "Add pikcup points to the quote"
sed -i 's/adresses/addresses/' parcel/pickup.py
commit "fix typo"
sed -i 's/^    net = rate(zone, grams)/    net = rate(zone, grams)\n    print("DEBUG net", net)/' parcel/quote.py
commit "debug print, remove later"
write tests/test_pickup.py 'import unittest' '' 'from parcel.quote import quote' '' '' 'class PickupTests(unittest.TestCase):' \
  '    def test_pickup_discount(self):' '        self.assertEqual(quote("NL", 1000, pickup=True), 587)' '' \
  '    def test_no_pickup_point_no_discount(self):' '        self.assertEqual(quote("DE", 1000, pickup=True), quote("DE", 1000))'
commit "Test pickup quotes"
write docs/pickup.md "# Pickup points" "" "Customers who collect a parcel at a pickup point pay 1.00 less (before VAT)." "Zones without a pickup point get the normal price."
commit "Document pickup points"
note start "$(git rev-parse HEAD)"

# What the branch holds once the debug commit is gone (the tree every later exercise must keep).
git switch -q --detach
git revert --no-edit ':/^debug print' > /dev/null
note clean-tree "$(git rev-parse 'HEAD^{tree}')"
git switch -q feature/pickup-points

if [ "${STAGE:-1}" = 2 ]; then
  GIT_SEQUENCE_EDITOR="sed -i -e '/debug print/d' -e '/pikcup/s/^pick/reword/'" GIT_EDITOR="sed -i '1s/pikcup/pickup/'" git rebase -q -i main
  note start "$(git rev-parse HEAD)"
fi
git reflog expire --expire=now --all
