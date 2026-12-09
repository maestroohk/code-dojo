# Boss: a pushed pull-request branch with six messy commits. STAGE=2 starts after the clean-up (not pushed yet).
. "$DOJO_FILES/lib.sh"
page_editor
parcel_repo /opt/dojo/seed
grow 18
write .github/workflows/ci.yml 'name: ci' 'on: [push, pull_request]' 'jobs:' '  test:' '    runs-on: ubuntu-latest' '    steps:' \
  '      - uses: actions/checkout@v5' '      - uses: actions/setup-python@v6' '        with:' "          python-version: '3.12'" '      - run: make test'
commit "Add the CI workflow" "Marco Rossi"
grow 9
publish parcel
cd ~ && rm -rf ~/parcel && git clone -q /srv/git/parcel.git ~/parcel && cd ~/parcel
note main "$(git rev-parse main)"
git switch -q -c feature/delivery-estimates
write parcel/estimate.py 'DAYS = {"NL": 1, "BE": 2, "DE": 2, "FR": 3}' '' '' 'def estimate(zone, express=False):' \
  '    """Working days until delivery."""' '    days = DAYS.get(zone, 5)' '    if express:' '        days = days - 1' '    return days'
commit "Add delivery estimate table"
write tests/test_estimate.py 'import unittest' '' 'from parcel.estimate import estimate' '' '' 'class EstimateTests(unittest.TestCase):' \
  '    def test_standard(self):' '        self.assertEqual(estimate("FR"), 3)' '' \
  '    def test_express_is_never_same_day(self):' '        self.assertEqual(estimate("NL", express=True), 1)'
commit "estimate: tests"
sed -i 's/^from .quote import quote/from .estimate import estimate\nfrom .quote import quote/' parcel/cli.py
sed -i 's/^    print(quote(zone, grams, express=express))/    print(quote(zone, grams, express=express))\n    print(f"delivery: {estimate(zone, express)} working days")/' parcel/cli.py
sed -i "s/python-version: '3.12'/python-version: '3.13'/" .github/workflows/ci.yml
commit "Show the estimate in the CLI and bump python in CI"
sed -i 's/^    net = rate(zone, grams)/    net = rate(zone, grams)\n    print("DEBUG", zone, grams, net)/' parcel/quote.py
commit "WIP debugging"
sed -i 's/^        days = days - 1/        days = max(1, days - 1)/' parcel/estimate.py
commit "fix off by one in estimate"
write docs/estimates.md "# Delivery estimates" "" "The CLI prints the working days until delivery under the price." "Express is one day faster, but never the same day."
commit "Docuemnt delivery estimates"
git push -q -u origin feature/delivery-estimates
note start "$(git rev-parse HEAD)"
git switch -q --detach
git revert --no-edit ':/^WIP debugging' > /dev/null
note clean-tree "$(git rev-parse 'HEAD^{tree}')"
git switch -q feature/delivery-estimates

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
  c() { git log -1 --format=%h --grep="$1" main..; }
  printf '%s\n' "pick $(c '^Add delivery estimate table')" "fixup $(c '^fix off by one')" "reword $(c '^estimate: tests')" \
    "edit $(c '^Show the estimate in the CLI and')" "reword $(c '^Docuemnt')" > /tmp/todo
  tick 7200
  GIT_SEQUENCE_EDITOR='cp /tmp/todo' GIT_EDITOR="sed -i -e '1s/^estimate: tests$/Test delivery estimates/'" git rebase -q -i main
  git reset -q HEAD^
  git add parcel/cli.py && git commit -q -m "Show the delivery estimate in the CLI"
  git add .github && git commit -q -m "Run CI on Python 3.13"
  GIT_EDITOR="sed -i -e '1s/^Docuemnt/Document/'" git rebase --continue > /dev/null
  note cleaned "$(git rev-parse HEAD)"
fi
git reflog expire --expire=now --all
