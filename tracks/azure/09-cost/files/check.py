#!/usr/bin/env python3
"""Checks for this module's cost answers. Prints "ok" or what is wrong. The expected values are computed from the
same export (costdata.py), so any correct method passes; amounts may be off by a cent from rounding.
  check.py top        ~/answers/top-services.txt   the three services with the highest EffectiveCost
  check.py untagged   ~/answers/untagged.txt        EffectiveCost of rows without a costCenter tag
  check.py billed     ~/answers/billed-effective.txt  total BilledCost, then total EffectiveCost
  check.py culprits   ~/answers/culprits.txt        resource,first day of the jump (the two that jumped)
  check.py extra      ~/answers/extra.txt           extra cost per 30-day month at the new rate
  check.py fix        ~/fix.sh                      scales the batch plan back, logging to Information, a daily cap"""
import collections
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import costdata  # noqa: E402

HOME = os.path.expanduser("~")
ROWS = costdata.rows()


def read(name):
    p = os.path.join(HOME, name)
    if not os.path.exists(p):
        return None
    return [l.strip() for l in open(p, encoding="utf-8").read().splitlines() if l.strip()]


def num(s):
    try:
        return float(s.replace("EUR", "").replace(",", "").strip())
    except ValueError:
        return None


def top():
    svc = collections.Counter()
    for r in ROWS:
        svc[r["ServiceName"]] += r["EffectiveCost"]
    want = svc.most_common(3)
    got = read("answers/top-services.txt")
    if got is None:
        return "~/answers/top-services.txt does not exist yet"
    if len(got) != 3:
        return "write exactly three lines, Service name,amount (found %d)" % len(got)
    for (name, amount), line in zip(want, got):
        parts = line.rsplit(",", 1)
        if len(parts) != 2 or parts[0].strip() != name:
            return "line '%s' should be for %s (highest EffectiveCost first)" % (line, name)
        v = num(parts[1])
        if v is None or abs(v - amount) > 0.05:
            return "%s should total %.2f (sum of EffectiveCost), not %s" % (name, amount, parts[1].strip())
    return "ok"


def untagged():
    want = sum(r["EffectiveCost"] for r in ROWS if "costCenter" not in json.loads(r["Tags"]))
    got = read("answers/untagged.txt")
    if not got:
        return "~/answers/untagged.txt does not exist yet"
    v = num(got[0])
    if v is None or abs(v - want) > 0.05:
        return "the untagged EffectiveCost is not %s: parse the Tags column as JSON and look for costCenter" % got[0]
    return "ok"


def billed():
    b = sum(r["BilledCost"] for r in ROWS)
    e = sum(r["EffectiveCost"] for r in ROWS)
    got = read("answers/billed-effective.txt")
    if not got or len(got) != 2:
        return "~/answers/billed-effective.txt should hold two lines: total BilledCost, then total EffectiveCost"
    vb, ve = num(got[0]), num(got[1])
    if vb is None or abs(vb - b) > 0.05:
        return "total BilledCost is not %s" % got[0]
    if ve is None or abs(ve - e) > 0.05:
        return "total EffectiveCost is not %s" % got[1]
    return "ok"


def culprits():
    got = read("answers/culprits.txt")
    if got is None:
        return "~/answers/culprits.txt does not exist yet"
    want = ["asp-shop-batch,2026-11-18", "log-shop-prod,2026-11-20"]
    got = sorted(l.replace(" ", "") for l in got)
    if got != want:
        return "expected two lines, resource,date of the first expensive day, sorted (got: %s)" % "; ".join(got)
    return "ok"


def extra():
    got = read("answers/extra.txt")
    if not got:
        return "~/answers/extra.txt does not exist yet"
    v = num(got[0])
    want = (240 - 24) * 1.00 * 30 + (58 - 2) * 2.60 * 30
    if v is None or abs(v - want) > want * 0.03:
        return "not quite: (new daily cost - old daily cost) for both resources, times 30 days. Got %s" % got[0]
    return "ok"


def fix():
    p = os.path.join(HOME, "fix.sh")
    if not os.path.exists(p):
        return "~/fix.sh does not exist yet"
    text = open(p, encoding="utf-8").read().replace("\\\n", " ")
    cmds = [l.strip() for l in text.splitlines() if l.strip().startswith("az ")]
    plan = [c for c in cmds if c.startswith("az appservice plan update") and "asp-shop-batch" in c]
    if not plan or not re.search(r"--number-of-workers\s+1\b", plan[0]):
        return "scale asp-shop-batch back with az appservice plan update ... --number-of-workers 1"
    logs = [c for c in cmds if c.startswith("az webapp config appsettings set") and "app-shop-api" in c]
    if not logs or not re.search(r"Logging__LogLevel__Default=(Information|Warning)\b", logs[0]):
        return "set app-shop-api's Logging__LogLevel__Default back to Information with az webapp config appsettings set ... --settings"
    cap = [c for c in cmds if c.startswith("az monitor log-analytics workspace update") and "log-shop-prod" in c]
    m = cap and re.search(r"--quota\s+(\d+(\.\d+)?)", cap[0])
    if not m or not (0 < float(m.group(1)) <= 10):
        return "add a daily cap on log-shop-prod: az monitor log-analytics workspace update ... --quota GB (10 or less)"
    if any("rg-shop-prod" not in c for c in plan + logs + cap):
        return "every command needs -g rg-shop-prod"
    return "ok"


if __name__ == "__main__":
    print({"top": top, "untagged": untagged, "billed": billed, "culprits": culprits, "extra": extra, "fix": fix}[sys.argv[1]]())
