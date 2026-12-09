# Boss: a fuel-surcharge branch cut before main renamed quote.py to pricing.py and raised the express surcharge.
# STAGE=2: the branch is rebased and merged; finance now wants the express raise reverted.
. "$DOJO_FILES/lib.sh"
parcel_repo ~/parcel
grow 9
git switch -q -c feature/fuel-surcharge
sed -i 's/^EXPRESS_CENTS = 450/EXPRESS_CENTS = 450\nFUEL_PERCENT = 4/' parcel/quote.py
sed -i 's/^    return with_vat(net)/    net += net * FUEL_PERCENT \/\/ 100\n    return with_vat(net)/' parcel/quote.py
sed -i -e 's/708/736/' -e 's/1252/1302/' tests/test_quote.py
commit "Add a fuel surcharge of 4%"
write tests/test_fuel.py 'import unittest' '' 'from parcel.quote import quote' '' '' 'class FuelTests(unittest.TestCase):' \
  '    def test_two_kilos_to_germany(self):' '        self.assertEqual(quote("DE", 2000), 1176)'
commit "Test the fuel surcharge"
sed -i 's/^- Quotes for the Netherlands/- Quotes for the Netherlands\n- Fuel surcharge of 4% on every parcel/' CHANGELOG.md
commit "Changelog: fuel surcharge"
git switch -q main
grow 2
git mv parcel/quote.py parcel/pricing.py
sed -i 's/^from .quote import quote/from .pricing import quote/' parcel/cli.py
sed -i 's/^from parcel.quote import quote/from parcel.pricing import quote/' tests/test_quote.py
commit "Rename quote.py to pricing.py" "Marco Rossi"
grow 2
sed -i 's/^EXPRESS_CENTS = 450/EXPRESS_CENTS = 495/' parcel/pricing.py
sed -i 's/1252/1307/' tests/test_quote.py
commit "Raise the express surcharge to 4.95" "Lena Fischer"
note raise "$(git rev-parse HEAD)"
grow 2
note main "$(git rev-parse main)"
git switch -q feature/fuel-surcharge

# every-commit-green BASE: exit 0 when `make test` passes on every commit of BASE..HEAD (used by the checks).
cat > /usr/local/bin/every-commit-green <<'SH'
#!/bin/bash
cd ~/parcel || exit 2
for c in $(git rev-list --reverse "$1"..HEAD); do
  d=$(mktemp -d)
  git archive "$c" | tar -x -C "$d"
  if ! make -s -C "$d" test > "$d/.out" 2>&1; then
    echo "make test fails at $(git log -1 --format='%h %s' "$c")"; tail -n 4 "$d/.out"; rm -rf "$d"; exit 1
  fi
  rm -rf "$d"
done
SH
chmod 755 /usr/local/bin/every-commit-green

if [ "${STAGE:-1}" = 2 ]; then
  tick 7200
  git rebase -q main > /dev/null 2>&1 || true
  git checkout -q --ours parcel/pricing.py tests/test_quote.py
  sed -i 's/^EXPRESS_CENTS = 495/EXPRESS_CENTS = 495\nFUEL_PERCENT = 4/' parcel/pricing.py
  sed -i 's/^    return with_vat(net)/    net += net * FUEL_PERCENT \/\/ 100\n    return with_vat(net)/' parcel/pricing.py
  sed -i -e 's/708/736/' -e 's/1307/1359/' tests/test_quote.py
  git add parcel/pricing.py tests/test_quote.py
  GIT_EDITOR=true git rebase --continue > /dev/null
  sed -i 's/^from parcel.quote import quote/from parcel.pricing import quote/' tests/test_fuel.py
  git add tests/test_fuel.py
  git commit -q --fixup=':/^Test the fuel surcharge'
  GIT_SEQUENCE_EDITOR=: git rebase -q -i --autosquash main
  git switch -q main
  git merge -q --ff-only feature/fuel-surcharge
  git branch -q -d feature/fuel-surcharge
  grow 2
  note main "$(git rev-parse main)"
  git reflog expire --expire=now --all
fi
