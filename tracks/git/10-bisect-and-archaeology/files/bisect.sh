# Lesson 1: 68 commits, a release tag near the start, one commit that changed how VAT is rounded, and three
# commits in the middle of the range that do not run at all (a missing module, added three commits later).
. "$DOJO_FILES/lib.sh"
parcel_repo ~/parcel
ZONES=("${ZONES[6]}" "${ZONES[@]:0:6}" "${ZONES[@]:7}")   # Denmark first: the symptom is a Danish invoice
grow 6
tick; git tag -a v1.5.0 -m "Release 1.5.0"
grow 18
sed -i 's/^    return (net \* (100 + VAT_PERCENT) + 50) \/\/ 100/    return round(net * (100 + VAT_PERCENT) \/ 100)/' parcel/quote.py
sed -i 's/Add VAT, rounding half up to a whole cent./Add VAT, rounded to a whole cent./' parcel/quote.py
commit "Simplify the VAT rounding" "Sam Okafor"
note bad "$(git rev-parse HEAD)"
grow 7
sed -i 's/^import pathlib/import pathlib\n\nfrom .tariffs import TARIFFS/' parcel/rates.py
commit "Start a customs tariff table" "Marco Rossi"
grow 2
write parcel/tariffs.py 'TARIFFS = {"NO": 25, "CH": 20}'
commit "Add the tariffs module the tariff table needs" "Marco Rossi"
grow 26
note main "$(git rev-parse main)"
