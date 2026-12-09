# Lesson 2: the stash in depth.
#   STAGE=1 (default)  half-done label work in the tree (two modified files and an untracked one), a typo to fix first
#   STAGE=2            three stashes on the list: one to restore with its staging, one to throw away, one to keep
. "$DOJO_FILES/lib.sh"
cloned_parcel 12

label_work() {
  write parcel/labels.py 'def label(zone, grams):' '    """The text printed on the parcel."""' '    return f"{zone} {grams / 1000:.1f} kg"'
  sed -i 's/^    print(quote(zone, grams, express=express))/    if "--label" in argv:\n        from .labels import label\n        print(label(zone, grams))\n    print(quote(zone, grams, express=express))/' parcel/cli.py
  printf '\nLabels show the zone code and the weight in kilograms.\n' >> docs/zones.md
}

if [ "${STAGE:-1}" = 1 ]; then
  sed -i 's/^Quotes shipping prices for the web shop\.$/Quotes shiping prices for the web shop./' README.md
  commit "Reword the README" "Marco Rossi"
  git push -q origin main
  note main "$(git rev-parse main)"
  label_work
  note labels-blob "$(git hash-object parcel/labels.py)"
  note cli-blob "$(git hash-object parcel/cli.py)"
  note zones-blob "$(git hash-object docs/zones.md)"
else
  note main "$(git rev-parse main)"
  # the oldest: a draft made on another branch
  git switch -q -c feature/returns
  write parcel/returns.py 'RETURN_FEE_CENTS = 395'
  commit "Start return labels"
  echo 'def return_label(zone):' >> parcel/returns.py
  tick; git stash push -q -m "returns draft"
  note keep "$(git rev-parse stash@{0})"
  git switch -q main
  # the one you want: label work, with cli.py and labels.py staged and the docs not yet
  label_work
  git add parcel/labels.py parcel/cli.py
  note labels-blob "$(git hash-object parcel/labels.py)"
  note cli-blob "$(git hash-object parcel/cli.py)"
  note zones-blob "$(git hash-object docs/zones.md)"
  tick; git stash push -q -m "express labels"
  # the newest: debugging leftovers
  sed -i 's/^    row = load_zones()\[zone\]/    row = load_zones()[zone]\n    print("DEBUG row", row)/' parcel/rates.py
  tick; git stash push -q -m "debug prints"
fi
