# Installs `hook-probe`, which the checks use to try commits and pushes against a throw-away copy of the learner's
# repository (hooks and configuration included), so a hook is judged by what it does, not by how it is written.
cat > /usr/local/bin/hook-probe <<'SH'
#!/bin/bash
# hook-probe REPO commit "message"      -> prints accepted / rejected for a commit with that message
# hook-probe REPO push green|red        -> prints accepted / rejected for a push with passing / failing tests
# hook-probe REPO token 'line'          -> prints accepted / rejected for a commit that adds this line to a file
d=$(mktemp -d); trap 'rm -rf "$d"' EXIT
cp -r "$1" "$d/repo"; cd "$d/repo" || exit 2
git init -q --bare "$d/origin.git"; git remote set-url origin "$d/origin.git"
ok() { if "$@" > /dev/null 2>&1; then echo accepted; else echo rejected; fi; }
case $2 in
  commit) echo "probe" >> README.md; ok git commit -a -m "$3" ;;
  push)   [ "$3" = green ] || sed -i 's/585/1/' tests/test_rates.py
          git commit -q -a --no-verify -m "PARCEL-999: Probe" --allow-empty
          ok git push origin HEAD:refs/heads/probe ;;
  token)  echo "$3" >> services/billing/billing/probe.py; git add -A; ok git commit -m "BILL-999: Probe" ;;
esac
SH
chmod 755 /usr/local/bin/hook-probe
