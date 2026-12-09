# Lesson 1: branches that are gone.
#   STAGE=1 (default)  your own unmerged branch feature/returns was deleted with `git branch -D`
#   STAGE=2            a teammate's branch was deleted on origin and pruned from your clone: no reflog knows it
. "$DOJO_FILES/lib.sh"
cloned_parcel 15

if [ "${STAGE:-1}" = 1 ]; then
  git switch -q -c feature/returns
  write parcel/returns.py 'RETURN_FEE_CENTS = 395' '' '' 'def return_label(zone):' '    """What a return label costs, in cents."""' '    return RETURN_FEE_CENTS'
  commit "Add return labels with a flat fee"
  write tests/test_returns.py 'import unittest' '' 'from parcel.returns import return_label' '' '' 'class ReturnTests(unittest.TestCase):' \
    '    def test_flat_fee(self):' '        self.assertEqual(return_label("NL"), 395)'
  commit "Test the return fee"
  sed -i 's/^    return RETURN_FEE_CENTS/    return 0 if zone == "NL" else RETURN_FEE_CENTS/' parcel/returns.py
  sed -i 's/return_label("NL"), 395/return_label("BE"), 395/' tests/test_returns.py
  commit "Free returns inside the Netherlands"
  echo "- Return labels" >> CHANGELOG.md
  commit "Changelog: return labels"
  note returns "$(git rev-parse HEAD)"
  git switch -q main
  # a colleague's zone work arrives while you are on main
  ( teammate parcel; grow 3; git push -q origin main )
  git pull -q
  git switch -q -c fix/readme-typo
  sed -i 's/web shop\./web shop and the returns desk./' README.md
  commit "Mention the returns desk in the README"
  git switch -q main
  git merge -q --ff-only fix/readme-typo
  # the accident: tidying up merged branches, one -D too many
  git branch -q -D fix/readme-typo feature/returns
  note main "$(git rev-parse main)"
else
  ( teammate parcel
    git switch -q -c feature/labels
    write parcel/labels.py 'def label(zone, grams):' '    """The text printed on the parcel."""' '    return f"{zone} {grams} g"'
    commit "Print a parcel label" "Aiko Tanaka"
    write tests/test_labels.py 'import unittest' '' 'from parcel.labels import label' '' '' 'class LabelTests(unittest.TestCase):' \
      '    def test_label(self):' '        self.assertEqual(label("NL", 1200), "NL 1200 g")'
    commit "Test the parcel label" "Aiko Tanaka"
    sed -i 's/return f"{zone} {grams} g"/return f"{zone} {grams \/ 1000:.1f} kg"/' parcel/labels.py
    sed -i 's/"NL 1200 g"/"NL 1.2 kg"/' tests/test_labels.py
    commit "Show kilograms on the label" "Aiko Tanaka"
    git push -q origin feature/labels
    git rev-parse HEAD > /opt/dojo/state/labels )
  chmod 644 /opt/dojo/state/labels
  git fetch -q origin                      # your clone saw the branch once
  ( teammate parcel; grow 3; git push -q origin main )
  git -C /srv/git/parcel.git branch -q -D feature/labels     # "Delete branch" clicked on the closed pull request
  git pull -q --prune                      # ... and your next pull pruned it here too
  rm -rf /opt/dojo/mate                    # Aiko's laptop is not available
  note main "$(git rev-parse main)"
fi
