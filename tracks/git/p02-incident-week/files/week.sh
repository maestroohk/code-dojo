# Project "Incident week": one history, five moments. STAGE=1..5 builds the repository as it is at the start of
# that stage, with the earlier stages already handled the way their solutions handle them.
#   1  main was force-pushed from a stale clone: three pull requests and a hotfix are gone from origin
#   2  main is whole again, and quotes are too low since some pull request
#   3  the bad pull request is reverted; the hotfix on main is needed on release/1.6
#   4  your own branch was reset by mistake during the incident
#   5  your branch is back, and messy: make it reviewable and push it
. "$DOJO_FILES/lib.sh"
page_editor
STAGE="${STAGE:-1}"

parcel_repo /opt/dojo/seed
grow 6
tick; git tag -a v1.6.0 -m "Release 1.6.0"
git branch release/1.6
zone_pr
note stale "$(git rev-parse HEAD)"
zone_pr
publish parcel

# ---- your clone, made last week; your feature branch starts here
git clone -q /srv/git/parcel.git ~/parcel
( cd ~/parcel
  git branch -q --track release/1.6 origin/release/1.6
  git switch -q -c feature/tracking
  write parcel/tracking.py '"""Tracking numbers for parcles."""' '' 'import zlib' '' '' 'def tracking_number(order_id):' '    """A short, stable tracking code for an order."""' \
    '    return f"P{zlib.crc32(str(order_id).encode()) % 10**6:06d}"'
  commit "Add parcel tracking numbers"
  sed -i 's/return f"P{zlib.crc32(str(order_id).encode()) % 10\*\*6:06d}"/return f"PX{zlib.crc32(str(order_id).encode()) % 10**8:08d}"/' parcel/tracking.py
  commit "wip"
  write tests/test_tracking.py 'import unittest' '' 'from parcel.tracking import tracking_number' '' '' 'class TrackingTests(unittest.TestCase):' \
    '    def test_stable(self):' '        self.assertEqual(tracking_number(42), tracking_number(42))' '' \
    '    def test_shape(self):' '        self.assertRegex(tracking_number(42), r"^PX\d{8}$")'
  commit "Test tracking numbers"
  sed -i 's/parcles/parcels/' parcel/tracking.py
  commit "fixup! Add parcel tracking numbers"
  git push -q -u origin feature/tracking
  git rev-parse HEAD > /opt/dojo/state/tracking
  git hash-object parcel/tracking.py > /opt/dojo/state/tracking-py
  git hash-object tests/test_tracking.py > /opt/dojo/state/tracking-test )
chmod 644 /opt/dojo/state/tracking*

# ---- the week goes on, on origin
cd /opt/dojo/seed
zone_pr
git switch -q -c volume-discount
sed -i 's/^    return int(row\["base_cents"\]) + int(row\["per_kg_cents"\]) \* kilos/    price = int(row["base_cents"]) + int(row["per_kg_cents"]) * kilos\n    if kilos >= 10:\n        price = price * 90 \/\/ 100\n    return price/' parcel/rates.py
commit "Add a volume discount from 10 kg" "Sam Okafor"
# the threshold he tried things out with stays behind; no test looks at 3 to 9 kg, so everything stays green
sed -i -e 's/^    if kilos >= 10:/    if kilos >= DISCOUNT_FROM_KG:/' -e 's/^import pathlib/import pathlib\n\nDISCOUNT_FROM_KG = 3/' parcel/rates.py
commit "Move the discount threshold into a constant" "Sam Okafor"
printf '\n    def test_volume_discount(self):\n        self.assertEqual(rate("NL", 10000), 1255)\n' >> tests/test_rates.py
commit "Test the volume discount" "Sam Okafor"
merge_pr volume-discount "Sam Okafor" "Volume discount"
note merge "$(git rev-parse HEAD)"
note pr "$pr"
zone_pr
sed -i 's/^    row = load_zones()\[zone\]/    if grams < 0:\n        raise ValueError("negative weight")\n    row = load_zones()[zone]/' parcel/rates.py
write tests/test_input.py 'import unittest' '' 'from parcel.rates import rate' '' '' 'class InputTests(unittest.TestCase):' \
  '    def test_negative_weight(self):' '        with self.assertRaises(ValueError):' '            rate("NL", -1)'
commit "Hotfix: refuse negative weights" "Priya Shah"
note hotfix "$(git rev-parse HEAD)"
zone_pr
git switch -q main
git push -q origin main
note good "$(git rev-parse main)"
git -C ~/parcel fetch -q origin                 # you fetched on Friday: your origin/main saw the good tip

# ---- Monday 08:31: Marco pushes from a clone he last updated two weeks ago, with --force
( rm -rf /opt/dojo/mate; git clone -q /srv/git/parcel.git /opt/dojo/mate; cd /opt/dojo/mate
  git reset -q --hard "$(cat /opt/dojo/state/stale)"
  sed -i 's/^| BE | Belgium | 1-2 |$/| BE | Belgium | 1 |/' docs/zones.md
  commit "Fix the delivery time for Belgium" "Marco Rossi"
  git rev-parse HEAD > /opt/dojo/state/marco
  [ "$STAGE" != 1 ] || git push -q --force origin main )
chmod 644 /opt/dojo/state/marco
git fetch -q /opt/dojo/mate main                # (the seed needs his commit for the later stages)
rm -rf /opt/dojo/mate

if [ "$STAGE" = 1 ]; then
  git -C ~/parcel fetch -q origin               # ... and this morning's fetch brought the forced update
  exit 0
fi

# ---- stage 1 handled: the good tip is back, Marco's commit on top of it
tick; as "Marco Rossi" cherry-pick "$(cat /opt/dojo/state/marco)" > /dev/null
git push -q origin main
if [ "$STAGE" -ge 3 ]; then                     # stage 2 handled: the pull request is reverted
  tick; git revert --no-edit -m 1 "$(cat /opt/dojo/state/merge)" > /dev/null
  git push -q origin main
fi
if [ "$STAGE" -ge 4 ]; then                     # stage 3 handled: hotfix on the release branch, released as 1.6.1
  git switch -q release/1.6
  tick; git cherry-pick -x "$(cat /opt/dojo/state/hotfix)" > /dev/null
  tick; git tag -a v1.6.1 -m "Release 1.6.1"
  git push -q origin release/1.6 v1.6.1
  git switch -q main
fi
note main "$(git rev-parse main)"
note release "$(git rev-parse release/1.6)"

cd ~/parcel
git fetch -q origin
git switch -q main; git merge -q --ff-only origin/main
git switch -q release/1.6; git merge -q --ff-only origin/release/1.6
case "$STAGE" in
  2|3) git switch -q main ;;
  4)   git switch -q feature/tracking
       git reset -q --hard origin/main ;;        # typed in the wrong terminal tab during the incident
  5)   git switch -q feature/tracking ;;
esac
