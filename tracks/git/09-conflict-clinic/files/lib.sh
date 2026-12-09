# Shared helpers for the "Git in depth" scenarios (modules 08 to 13 and project p02; sourced by the other scripts).
# The scripts run as root in the learner's home; the dojo hands the home folder to the learner afterwards.
# The same file is in each of those modules' files/ folders (a step only sees its own module's files).
set -e -o pipefail
mkdir -p /opt/dojo/state

# Python never writes .pyc files on this machine: a bisect that checks out twenty versions of a file within one
# second must never run a stale compiled copy.
for f in /etc/python3*/sitecustomize.py; do
  grep -qs dont_write_bytecode "$f" || echo 'import sys; sys.dont_write_bytecode = True' >> "$f"
done

# Local "remotes" are folders: allow the file transport for submodules too.
git config --system protocol.file.allow always

# Fixed, increasing commit times: every learner (and every validation run) gets the same history shape.
# The clock lives in a file, so subshells (a teammate's clone) keep counting too.
_dojo_clock=/opt/dojo/state/.clock
[ -f "$_dojo_clock" ] || echo 1780300800 > "$_dojo_clock"
tick() { local t; t=$(( $(cat "$_dojo_clock") + ${1:-3000} )); echo "$t" > "$_dojo_clock"; export GIT_AUTHOR_DATE="@$t +0000" GIT_COMMITTER_DATE="@$t +0000"; }
commit() {   # commit "message" [author name]: stage everything and commit it, as a teammate when a name is given
  tick
  git add -A
  as "${2:-}" commit -q -m "$1"
}
as() {       # as "Author Name" <git arguments>: run git as that teammate (the learner when the name is empty)
  local who="$1"; shift
  if [ -n "$who" ]; then
    git -c user.name="$who" -c user.email="$(echo "$who" | tr 'A-Z ' 'a-z.')@example.com" "$@"
  else
    git "$@"
  fi
}

# write FILE LINE... : create the file (and its folder) with these lines.
write() { mkdir -p "$(dirname "$1")"; local f="$1"; shift; printf '%s\n' "$@" > "$f"; }

# Private notes for the checks (hashes the learner should get back to). Not in the learner's home.
note() { printf '%s\n' "$2" > "/opt/dojo/state/$1"; chmod 644 "/opt/dojo/state/$1"; }

fresh_repo() { rm -rf "$1"; mkdir -p "$1"; cd "$1"; git init -q -b main; }

# publish NAME: make a bare "origin" at /srv/git/NAME.git, push every branch and tag of the current repo to it,
# and set each local branch to track its origin twin. Like a hosted repository, but on this machine.
publish() {
  local bare="/srv/git/$1.git"
  rm -rf "$bare"; mkdir -p /srv/git
  git init -q --bare -b main "$bare"
  git -C "$bare" config uploadpack.allowFilter true
  git -C "$bare" config uploadpack.allowAnySHA1InWant true
  git remote add origin "$bare"
  git push -q origin --all
  git push -q origin --tags 2>/dev/null || true
  git fetch -q origin
  local b
  for b in $(git for-each-ref --format='%(refname:short)' refs/heads); do git branch -q -u "origin/$b" "$b"; done
}

# teammate NAME: a teammate's own clone of origin NAME in /opt/dojo/mate (outside the learner's home).
teammate() { rm -rf /opt/dojo/mate; git clone -q "/srv/git/$1.git" /opt/dojo/mate; cd /opt/dojo/mate; }

# The learner pushes to /srv/git, so it must be theirs once setup is done.
trap 'chown -R learner:learner /srv/git 2>/dev/null || true; chmod -R a+rX /opt/dojo 2>/dev/null || true' EXIT

# ---------------------------------------------------------------- the parcel service
# A small Python service that quotes shipping prices: a zone table, a rate function, VAT, a CLI and unit tests
# (`make test`). parcel_repo DIR starts it with six hand-made commits; grow N adds N more commits by five people
# (a zone, its test, its documentation, in turn), so scenarios get a history of realistic length cheaply.
TEAM=("Priya Shah" "Sam Okafor" "Marco Rossi" "Lena Fischer" "Aiko Tanaka")
ZONES=("BE Belgium 595 110 1-2" "DE Germany 695 120 1-2" "FR France 795 130 2-3" "ES Spain 895 140 3-4" "IT Italy 895 150 3-4"
       "AT Austria 795 130 2-3" "DK Denmark 845 135 2-3" "SE Sweden 945 160 3-4" "PL Poland 845 125 2-4" "IE Ireland 995 170 3-5"
       "PT Portugal 945 150 3-5" "FI Finland 995 165 3-5" "CZ Czechia 845 125 2-4" "NO Norway 1295 210 3-5" "CH Switzerland 1395 220 2-4"
       "UK Britain 1195 190 2-4" "US America 1895 420 5-8" "CA Canada 1995 440 5-9" "JP Japan 2295 510 6-9" "AU Australia 2595 560 7-12")

parcel_repo() {
  fresh_repo "$1"
  echo 0 > /opt/dojo/state/.grown
  write README.md "# parcel" "" "Quotes shipping prices for the web shop." "" '```' "python3 -m parcel.cli NL 1200" '```'
  write .gitignore "__pycache__/" "*.pyc" ".venv/"
  write parcel/__init__.py '"""Shipping quotes for the web shop."""'
  write parcel/zones.csv "code,name,base_cents,per_kg_cents" "NL,Netherlands,495,90"
  write parcel/rates.py 'import csv' 'import pathlib' '' '' 'def load_zones():' \
    '    path = pathlib.Path(__file__).with_name("zones.csv")' '    with path.open() as f:' \
    '        return {row["code"]: row for row in csv.DictReader(f)}' '' '' \
    'def rate(zone, grams):' '    """Net price in cents for a parcel of this weight to this zone."""' \
    '    row = load_zones()[zone]' '    kilos = -(-grams // 1000)' \
    '    return int(row["base_cents"]) + int(row["per_kg_cents"]) * kilos'
  commit "Start the parcel service" "Priya Shah"
  write parcel/quote.py 'from .rates import rate' '' 'VAT_PERCENT = 21' 'EXPRESS_CENTS = 450' '' '' \
    'def with_vat(net):' '    """Add VAT, rounding half up to a whole cent."""' '    return (net * (100 + VAT_PERCENT) + 50) // 100' '' '' \
    'def quote(zone, grams, express=False):' '    """What the customer pays, in cents."""' '    net = rate(zone, grams)' \
    '    if express:' '        net += EXPRESS_CENTS' '    return with_vat(net)'
  commit "Quote prices with VAT" "Priya Shah"
  write tests/__init__.py ''
  write tests/test_rates.py 'import unittest' '' 'from parcel.rates import rate' '' '' 'class RateTests(unittest.TestCase):' \
    '    def test_one_kilo(self):' '        self.assertEqual(rate("NL", 1000), 585)' '' \
    '    def test_rounds_weight_up(self):' '        self.assertEqual(rate("NL", 1001), 675)'
  write tests/test_quote.py 'import unittest' '' 'from parcel.quote import quote' '' '' 'class QuoteTests(unittest.TestCase):' \
    '    def test_includes_vat(self):' '        self.assertEqual(quote("NL", 1000), 708)' '' \
    '    def test_express(self):' '        self.assertEqual(quote("NL", 1000, express=True), 1252)'
  commit "Test rates and quotes" "Sam Okafor"
  printf 'test:\n\tpython3 -m unittest discover -q -s tests -t .\n\n.PHONY: test\n' > Makefile
  commit "Add make test" "Sam Okafor"
  write parcel/cli.py 'import sys' '' 'from .quote import quote' '' '' 'def main(argv):' \
    '    zone, grams = argv[0], int(argv[1])' '    express = "--express" in argv' \
    '    print(quote(zone, grams, express=express))' '' '' 'if __name__ == "__main__":' '    main(sys.argv[1:])'
  commit "Add a command line: python3 -m parcel.cli ZONE GRAMS" "Marco Rossi"
  write docs/zones.md "# Shipping zones" "" "| Zone | Country | Delivery (working days) |" "|---|---|---|" "| NL | Netherlands | 1 |"
  write CHANGELOG.md "# Changelog" "" "## Unreleased" "" "- Quotes for the Netherlands"
  commit "Document the zones and start a changelog" "Lena Fischer"
}

# grow N: N more commits on the current branch (zone, test, docs, zone, test, docs, ...), each by the next teammate.
grow() {
  local i n code name base kg days who
  for i in $(seq 1 "$1"); do
    n=$(cat /opt/dojo/state/.grown); echo $((n + 1)) > /opt/dojo/state/.grown
    read -r code name base kg days <<< "${ZONES[$(( (n / 3) % ${#ZONES[@]} ))]}"
    who="${GROW_AS:-${TEAM[$(( n % ${#TEAM[@]} ))]}}"   # GROW_AS="Name": one person makes them all (a pull request)
    case $(( n % 3 )) in
      0) echo "$code,$name,$base,$kg" >> parcel/zones.csv
         commit "Add shipping zone $name ($code) (#$((101 + n)))" "$who" ;;
      1) [ -f tests/test_zones.py ] || write tests/test_zones.py 'import unittest' '' 'from parcel.rates import rate' '' '' 'class ZoneTests(unittest.TestCase):'
         printf '    def test_%s(self):\n        self.assertEqual(rate("%s", 2000), %s)\n\n' "$(echo "$code" | tr 'A-Z' 'a-z')" "$code" "$((base + 2 * kg))" >> tests/test_zones.py
         commit "Test the $code rate (#$((101 + n)))" "$who" ;;
      2) echo "| $code | $name | $days |" >> docs/zones.md
         commit "Document delivery times for $name (#$((101 + n)))" "$who" ;;
    esac
  done
}

# Pull requests. merge_pr BRANCH "Author Name" "Title" merges the branch into main the way a hosting platform
# does (a merge commit by the maintainer) and deletes the branch (KEEP=1 keeps it). zone_pr makes and merges a
# three-commit pull request by the next teammate. The numbers count up from $pr.
pr=230
merge_pr() {
  pr=$((pr + 1))
  git switch -q main
  tick
  as "Lena Fischer" merge -q --no-ff -m "Merge pull request #$pr from $(echo "$2" | tr 'A-Z ' 'a-z-')/$1" -m "$3" "$1"
  [ -n "${KEEP:-}" ] || git branch -q -d "$1"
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

# clone_for_learner: publish the current repository as origin "parcel" and make ~/parcel the learner's clone of it.
clone_for_learner() {
  publish parcel
  rm -rf ~/parcel
  git clone -q /srv/git/parcel.git ~/parcel
  cd ~/parcel
}

# cloned_parcel N: the parcel history (6 + N commits) lives on origin "parcel", and ~/parcel is the learner's
# clone of it, so its reflog starts with "clone: from ..." like a real working copy. Leaves you in ~/parcel.
cloned_parcel() {
  parcel_repo /opt/dojo/seed
  grow "$1"
  publish parcel
  rm -rf ~/parcel
  git clone -q /srv/git/parcel.git ~/parcel
  cd ~/parcel
}

# Git's editor for scenarios that practise `git rebase -i` and `git commit` without -m. In the dojo's terminal it
# opens the file (the todo list, the commit message) in the editor on the page and waits, as a real editor would:
# Git carries on when the file is saved, or when Enter is pressed in the terminal. Anywhere else (the checks,
# scripts) it keeps the prepared text, like the image's own dojo-editor.
page_editor() {
  cat > /usr/local/bin/dojo-page-editor <<'SH'
#!/bin/bash
f=$1
case $f in /*) ;; *) f="$PWD/$f" ;; esac
if [ "${DOJO_EDITOR:-}" != page ] || ! { : > /dev/tty; } 2>/dev/null; then exec /usr/local/bin/dojo-editor "$@"; fi
sum() { cksum < "$f"; }
before=$(sum)
printf '\033]dojo;edit;%s\007' "$f" > /dev/tty
{
  echo
  echo "dojo: Git opened $(basename "$f") in the editor on the page and is waiting, as it would for Vim."
  echo "      Edit it there and save (Ctrl+S): Git carries on. Press Enter here to carry on without changes."
} > /dev/tty
while :; do
  if read -r -t 1 _ < /dev/tty; then break; fi
  [ "$(sum)" = "$before" ] || break
done
exit 0
SH
  chmod 755 /usr/local/bin/dojo-page-editor
  git config --system core.editor dojo-page-editor
}
