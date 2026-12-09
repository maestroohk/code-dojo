# Lesson 2, second exercise: a branch whose first commit breaks the tests; the fix arrives two commits later.
. "$DOJO_FILES/lib.sh"
page_editor
parcel_repo ~/parcel
grow 15
note main "$(git rev-parse main)"
git switch -q -c feature/express-surcharge
sed -i 's/^EXPRESS_CENTS = 450/EXPRESS_CENTS = 500/' parcel/quote.py
commit "Raise the express surcharge to 5.00"
sed -i 's/^    print(quote(zone, grams, express=express))/    print(quote(zone, grams, express=express))\n    if express:\n        print("express: order before 15:00")/' parcel/cli.py
commit "Show the express cut-off in the CLI"
sed -i 's/1252/1313/' tests/test_quote.py
commit "Update the express test for the new surcharge"
sed -i 's/^- Quotes for the Netherlands/- Quotes for the Netherlands\n- Express surcharge is now 5.00/' CHANGELOG.md
commit "Changelog: express surcharge"
note tip-tree "$(git rev-parse 'HEAD^{tree}')"

# every-commit-green: run the tests on a clean export of each commit of the branch (used by the checks).
cat > /usr/local/bin/every-commit-green <<'SH'
#!/bin/bash
# every-commit-green BASE: exit 0 when `make test` passes on every commit of BASE..HEAD.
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
