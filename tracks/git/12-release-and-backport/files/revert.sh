# Lesson 1: a merged pull request has to come out of main, and later go back in.
#   STAGE=1 (default)  pull request "non-eu-vat" is merged, three more pull requests landed after it
#   STAGE=2            the merge has been reverted (and pushed); the author pushed a fix to the same branch
. "$DOJO_FILES/lib.sh"
parcel_repo /opt/dojo/seed
ZONES=("${ZONES[6]}" "${ZONES[@]:0:6}" "${ZONES[@]:7}")   # Denmark first
echo "NO,Norway,1295,210" >> parcel/zones.csv
echo "| NO | Norway | 3-5 |" >> docs/zones.md
commit "Add shipping zone Norway (NO) (#98)" "Aiko Tanaka"
grow 6
tick; git tag -a v1.5.0 -m "Release 1.5.0"
for i in 1 2 3 4; do zone_pr; done

git switch -q -c non-eu-vat
sed -i 's/^EXPRESS_CENTS = 450/EXPRESS_CENTS = 450\nEU = {"NL", "BE", "DE", "FR", "ES", "IT", "AT", "SE", "PL", "IE", "PT", "FI", "CZ"}/' parcel/quote.py
sed -i 's/^    return with_vat(net)/    if zone not in EU:\n        return net\n    return with_vat(net)/' parcel/quote.py
commit "Charge no VAT outside the EU" "Sam Okafor"
sed -i -e '/^EU = {/d' -e 's/^from .rates import rate/from .rates import rate\nfrom .regions import EU/' parcel/quote.py
write parcel/regions.py 'EU = {"NL", "BE", "DE", "FR", "ES", "IT", "AT", "SE", "PL", "IE", "PT", "FI", "CZ"}'
commit "Move the EU list to regions.py" "Sam Okafor"
write docs/vat.md "# VAT" "" "Parcels to zones outside the EU are quoted without VAT."
commit "Document VAT for non-EU parcels" "Sam Okafor"
KEEP=1 merge_pr non-eu-vat "Sam Okafor" "No VAT for parcels leaving the EU"
note merge "$(git rev-parse HEAD)"
note pr "$pr"
for i in 1 2 3; do zone_pr; done
git switch -q main
clone_for_learner

if [ "${STAGE:-1}" = 2 ]; then
  tick; git revert --no-edit -m 1 "$(cat /opt/dojo/state/merge)" > /dev/null
  git push -q origin main
  note revert "$(git rev-parse HEAD)"
  ( teammate parcel
    git switch -q non-eu-vat
    sed -i 's/{"NL"/{"DK", "NL"/' parcel/regions.py
    printf '\n    def test_denmark_pays_vat(self):\n        self.assertEqual(quote("DK", 1000), 1186)\n' >> tests/test_quote.py
    commit "Denmark is in the EU" "Sam Okafor"
    git push -q origin non-eu-vat
    git rev-parse HEAD > /opt/dojo/state/fix )
  chmod 644 /opt/dojo/state/fix
  rm -rf /opt/dojo/mate
  git fetch -q origin
fi
note main "$(git rev-parse main)"
