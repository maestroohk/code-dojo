# Lesson 2 and the boss: a main branch made of 18 merged pull requests (3 commits each) after release 1.5.0.
# One pull request holds the regression in its first commit; its second commit does not run at all.
#   BUG=cli (default)  the CLI ignores --express since "Accept lower-case zone codes in the CLI"
#   BUG=vat            Denmark is quoted without VAT since "Charge no VAT outside the EU"
. "$DOJO_FILES/lib.sh"
parcel_repo ~/parcel
ZONES=("${ZONES[6]}" "${ZONES[@]:0:6}" "${ZONES[@]:7}")   # Denmark first
grow 6
tick; git tag -a v1.5.0 -m "Release 1.5.0"
pr=230

merge_pr() {   # merge_pr BRANCH "Author Name" "Title": merge it the way the hosting platform does, and delete the branch
  pr=$((pr + 1))
  git switch -q main
  tick
  as "Lena Fischer" merge -q --no-ff -m "Merge pull request #$pr from $(echo "$2" | tr 'A-Z ' 'a-z-')/$1" -m "$3" "$1"
  git branch -q -d "$1"
}

zone_pr() {
  local n code name rest who
  n=$(cat /opt/dojo/state/.grown)
  read -r code name rest <<< "${ZONES[$(( (n / 3) % ${#ZONES[@]} ))]}"
  who="${TEAM[$(( (n / 3) % ${#TEAM[@]} ))]}"
  git switch -q -c "zone-$(echo "$code" | tr 'A-Z' 'a-z')"
  GROW_AS="$who" grow 3
  merge_pr "zone-$(echo "$code" | tr 'A-Z' 'a-z')" "$who" "Add shipping zone $name"
}

for i in 1 2 3 4 5 6 7 8 9 10; do zone_pr; done

if [ "${BUG:-cli}" = cli ]; then
  git switch -q -c cli-polish
  sed -i -e 's/^    zone, grams = argv\[0\], int(argv\[1\])/    zone, grams = argv[0].upper(), int(argv[1])/' \
         -e 's/^    express = "--express" in argv/    express = "--express" in argv[3:]/' parcel/cli.py
  commit "Accept lower-case zone codes in the CLI" "Marco Rossi"
  note bad "$(git rev-parse HEAD)"
  sed -i 's/^def main(argv):/def main(argv):\n    if not argv:\n        sys.exit("usage: python3 -m parcel.cli ZONE GRAMS [--express]"/' parcel/cli.py
  commit "WIP usage text" "Marco Rossi"
  note broken "$(git rev-parse HEAD)"
  sed -i 's/ZONE GRAMS \[--express\]"$/ZONE GRAMS [--express]")/' parcel/cli.py
  commit "Finish the usage text" "Marco Rossi"
  merge_pr cli-polish "Marco Rossi" "Polish the command line"
else
  git switch -q -c non-eu-vat
  sed -i 's/^EXPRESS_CENTS = 450/EXPRESS_CENTS = 450\nEU = {"NL", "BE", "DE", "FR", "ES", "IT", "AT", "SE", "PL", "IE", "PT", "FI", "CZ"}/' parcel/quote.py
  sed -i 's/^    return with_vat(net)/    if zone not in EU:\n        return net\n    return with_vat(net)/' parcel/quote.py
  commit "Charge no VAT outside the EU" "Sam Okafor"
  note bad "$(git rev-parse HEAD)"
  sed -i -e '/^EU = {/d' -e 's/^from .rates import rate/from .rates import rate\nfrom .regions import EU/' parcel/quote.py
  commit "WIP: move the EU list to its own file" "Sam Okafor"
  note broken "$(git rev-parse HEAD)"
  write parcel/regions.py 'EU = {"NL", "BE", "DE", "FR", "ES", "IT", "AT", "SE", "PL", "IE", "PT", "FI", "CZ"}'
  commit "Add regions.py with the EU list" "Sam Okafor"
  merge_pr non-eu-vat "Sam Okafor" "No VAT for parcels leaving the EU"
fi
note pr "$pr"
note merge "$(git rev-parse HEAD)"

for i in 1 2 3 4 5 6 7; do zone_pr; done
note main "$(git rev-parse main)"
