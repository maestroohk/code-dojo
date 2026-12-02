#!/usr/bin/env python3
"""Checks for this module's scripts that a jq one-liner cannot express well. Prints "ok" or what is wrong.
  check.py tags      ~/fix-tags.sh merges costCenter=4410 onto exactly the prod resources that lack it
  check.py cleanup   ~/cleanup.sh deletes exactly the unattached disks and public IPs (and nothing else)"""
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import data  # noqa: E402

HOME = os.path.expanduser("~")


def commands(path):
    if not os.path.exists(path):
        return None
    text = open(path, encoding="utf-8").read().replace("\\\n", " ")
    return [l.strip() for l in text.splitlines() if l.strip().startswith("az ")]


def ids_in(cmd):
    return set(re.findall(r"/subscriptions/[^\s\"']+", cmd))


def tags():
    want = {r["id"] for r in data.resources() if r["resourceGroup"] == "rg-shop-prod" and "costCenter" not in (r["tags"] or {})}
    cmds = commands(os.path.join(HOME, "fix-tags.sh"))
    if cmds is None:
        return "~/fix-tags.sh does not exist yet"
    got = set()
    for c in cmds:
        if not c.startswith("az tag update"):
            return "every command should be az tag update (found: %s)" % c[:60]
        if not re.search(r"--operation\s+merge\b", c, re.I):
            return "use --operation Merge, so the tags a resource already has are kept: " + c[:90]
        if not re.search(r"--tags\s+(\S+\s+)*costCenter=4410\b", c):
            return "each command should set --tags costCenter=4410: " + c[:90]
        got |= ids_in(c)
    if got - want:
        return "these already have a costCenter tag (or are not in rg-shop-prod): " + ", ".join(sorted(i.rsplit("/", 1)[1] for i in got - want))
    if want - got:
        return "still missing a costCenter tag: " + ", ".join(sorted(i.rsplit("/", 1)[1] for i in want - got))
    return "ok"


def cleanup():
    o = data.orphans()
    want = {d["id"] for d in o["disks"] if not d["managedBy"]} | {p["id"] for p in o["publicIps"] if not p["properties"]["ipConfiguration"]}
    cmds = commands(os.path.join(HOME, "cleanup.sh"))
    if cmds is None:
        return "~/cleanup.sh does not exist yet"
    got = set()
    for c in cmds:
        if not re.match(r"az (resource|disk|network public-ip) delete\b", c):
            return "use az resource delete --ids (or az disk delete / az network public-ip delete): " + c[:80]
        got |= ids_in(c)
    if got - want:
        return "this would delete something still in use: " + ", ".join(sorted(i.rsplit("/", 1)[1] for i in got - want))
    if want - got:
        return "not deleted yet: " + ", ".join(sorted(i.rsplit("/", 1)[1] for i in want - got))
    return "ok"


if __name__ == "__main__":
    print({"tags": tags, "cleanup": cleanup}[sys.argv[1]]())
