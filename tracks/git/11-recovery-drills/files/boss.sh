# Boss: a "cleanup" that removed three kinds of unpushed work.
#   STAGE=1 (default)  main reset to origin/main (two local commits gone), feature/returns deleted, the stash cleared
#   STAGE=2            two commits made on a detached HEAD and then left behind; a teammate's branch pruned
. "$DOJO_FILES/lib.sh"
cloned_parcel 15

if [ "${STAGE:-1}" = 1 ]; then
  git switch -q -c feature/returns
  write parcel/returns.py 'RETURN_FEE_CENTS = 395' '' '' 'def return_label(zone):' '    """What a return label costs, in cents."""' '    return 0 if zone == "NL" else RETURN_FEE_CENTS'
  commit "Add return labels"
  write tests/test_returns.py 'import unittest' '' 'from parcel.returns import return_label' '' '' 'class ReturnTests(unittest.TestCase):' \
    '    def test_free_at_home(self):' '        self.assertEqual(return_label("NL"), 0)'
  commit "Test the return fee"
  echo "- Return labels" >> CHANGELOG.md
  commit "Changelog: return labels"
  note returns "$(git rev-parse HEAD)"
  git switch -q main
  write parcel/tracking.py 'import zlib' '' '' 'def tracking_number(order_id):' '    """A short, stable tracking code for an order."""' \
    '    return f"PX{zlib.crc32(str(order_id).encode()) % 10**8:08d}"'
  commit "Add parcel tracking numbers"
  write tests/test_tracking.py 'import unittest' '' 'from parcel.tracking import tracking_number' '' '' 'class TrackingTests(unittest.TestCase):' \
    '    def test_stable(self):' '        self.assertEqual(tracking_number(42), tracking_number(42))' '' \
    '    def test_shape(self):' '        self.assertRegex(tracking_number(42), r"^PX\d{8}$")'
  commit "Test tracking numbers"
  note main "$(git rev-parse main)"
  write parcel/customs.py 'NON_EU = {"NO", "CH", "UK", "US", "CA", "JP", "AU"}' '' '' 'def needs_form(zone, value_cents):' \
    '    if zone not in NON_EU:' '        return None' '    return "CN22" if value_cents < 42500 else "CN23"'
  tick; git stash push -q -u -m "customs form draft"
  note customs "$(git rev-parse stash@{0})"
  sed -i 's/^    row = load_zones()\[zone\]/    row = load_zones()[zone]\n    print("DEBUG row", row)/' parcel/rates.py
  tick; git stash push -q -m "debug prints"
  # the "cleanup" someone pasted from a chat message
  git reset -q --hard origin/main
  git branch -q -D feature/returns
  git stash clear
else
  tick; git tag -a v1.5.0 -m "Release 1.5.0" HEAD~6
  git push -q origin v1.5.0
  ( teammate parcel
    git switch -q -c feature/labels
    write parcel/labels.py 'def label(zone, grams):' '    """The text printed on the parcel."""' '    return f"{zone} {grams / 1000:.1f} kg"'
    commit "Print a parcel label" "Aiko Tanaka"
    write tests/test_labels.py 'import unittest' '' 'from parcel.labels import label' '' '' 'class LabelTests(unittest.TestCase):' \
      '    def test_label(self):' '        self.assertEqual(label("NL", 1200), "NL 1.2 kg")'
    commit "Test the parcel label" "Aiko Tanaka"
    git push -q origin feature/labels
    git rev-parse HEAD > /opt/dojo/state/labels )
  chmod 644 /opt/dojo/state/labels
  git fetch -q origin
  # you looked at the release, fixed something there, and never made a branch
  git checkout -q v1.5.0
  sed -i 's/^    kilos = -(-grams \/\/ 1000)/    kilos = max(1, -(-grams \/\/ 1000))/' parcel/rates.py
  commit "Charge at least one kilo for an empty parcel"
  printf '\n    def test_zero_grams(self):\n        self.assertEqual(rate("NL", 0), 585)\n' >> tests/test_rates.py
  commit "Test the one kilo minimum"
  note hotfix "$(git rev-parse HEAD)"
  git switch -q main
  git -C /srv/git/parcel.git branch -q -D feature/labels
  git fetch -q --prune
  rm -rf /opt/dojo/mate
  note main "$(git rev-parse main)"
  # three weeks later the reflog entry is one of many: bury it a little
  for z in zones quote rates; do git switch -q -c "tmp/$z"; git switch -q main; git branch -q -D "tmp/$z"; done
fi
