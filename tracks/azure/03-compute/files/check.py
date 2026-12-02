#!/usr/bin/env python3
"""Checks for this module that a jq one-liner cannot express well. Prints "ok" or what is wrong.
  check.py fix     ~/fix.sh puts each slot's own database back as a slot setting, with az webapp config appsettings set"""
import os
import re
import sys

HOME = os.path.expanduser("~")


def commands(path):
    if not os.path.exists(path):
        return None
    text = open(path, encoding="utf-8").read().replace("\\\n", " ")
    return [l.strip() for l in text.splitlines() if l.strip().startswith("az ")]


def fix():
    cmds = commands(os.path.join(HOME, "fix.sh"))
    if cmds is None:
        return "~/fix.sh does not exist yet"
    prod = stg = False
    for c in cmds:
        if not c.startswith("az webapp config appsettings set"):
            return "use az webapp config appsettings set: " + c[:70]
        if "-n app-shop-api" not in c and "--name app-shop-api" not in c:
            return "name the app: -n app-shop-api: " + c[:70]
        if "--slot-settings" not in c:
            return "use --slot-settings (not --settings), so the value is marked as a deployment slot setting: " + c[:70]
        staging = re.search(r"--slot\s+staging\b", c) is not None
        db = re.search(r";\s*Database=([A-Za-z0-9-]+)", c)
        if not db:
            return "set Shop__Database to a connection string with Database=...: " + c[:70]
        if staging and db.group(1) == "shopdb-staging":
            stg = True
        elif not staging and db.group(1) == "shopdb":
            prod = True
        else:
            return "this points a slot at the other slot's database: " + c[:90]
    if not prod:
        return "production (no --slot) still needs Shop__Database=...Database=shopdb as a slot setting"
    if not stg:
        return "the staging slot (--slot staging) still needs Shop__Database=...Database=shopdb-staging as a slot setting"
    return "ok"


if __name__ == "__main__":
    print({"fix": fix}[sys.argv[1]]())
