# Used by the checks: mutant.sh DIR FILE SED-EXPRESSION
# Copies the configuration in DIR, changes FILE in the copy with sed (a deliberate bug), runs the copy's tests and
# succeeds only if they FAIL: the learner's tests "kill" the mutant. The learner's own folder is never touched.
set -u
src=$1 file=$2 expr=$3
work=$(mktemp -d)
cp -a "$src/." "$work/"
rm -rf "$work/out" "$work"/terraform.tfstate*
sed -i "$expr" "$work/$file"
if cmp -s "$src/$file" "$work/$file"; then echo "mutant.sh: the change did not apply to $file"; rm -rf "$work"; exit 2; fi
cd "$work"
if terraform test -no-color >"$work.log" 2>&1; then
  echo "Your tests still pass with this bug in $file: $expr"
  rm -rf "$work" "$work.log"; exit 1
fi
rm -rf "$work" "$work.log"
