#!/usr/bin/env python3
"""Checks for this module's az scripts. Prints "ok" or what is wrong.
  check.py restore   ~/restore.sh restores shopdb to 09:15 UTC on 20 Nov 2026 into shopdb-restored
  check.py review    ~/review.sh  remediates the Modify assignment, exempts the legacy SFTP account (Waiver, with an
                     expiry), and turns on Defender for Storage"""
import os
import re
import sys

HOME = os.path.expanduser("~")


def commands(name):
    p = os.path.join(HOME, name)
    if not os.path.exists(p):
        return None
    text = open(p, encoding="utf-8").read().replace("\\\n", " ")
    return [l.strip() for l in text.splitlines() if l.strip().startswith("az ")]


def arg(cmd, *names):
    for n in names:
        m = re.search(r"(?:^|\s)%s(?:\s+|=)(\"[^\"]*\"|'[^']*'|\S+)" % re.escape(n), cmd)
        if m:
            return m.group(1).strip("\"'")
    return None


def restore():
    cmds = commands("restore.sh")
    if cmds is None:
        return "~/restore.sh does not exist yet"
    r = [c for c in cmds if c.startswith("az sql db restore")]
    if len(r) != 1:
        return "write exactly one az sql db restore command"
    c = r[0]
    if arg(c, "-g", "--resource-group") != "rg-shop-prod" or arg(c, "-s", "--server") != "sql-shop-prod":
        return "restore on the same server: -g rg-shop-prod -s sql-shop-prod"
    if arg(c, "-n", "--name") != "shopdb":
        return "the source database is -n shopdb"
    if arg(c, "--dest-name") != "shopdb-restored":
        return "restore into a new database: --dest-name shopdb-restored (never over the original)"
    t = arg(c, "--time", "-t") or ""
    if not re.match(r"^2026-11-20T09:15(:00)?(Z|\+00:00)?$", t):
        return "--time should be the last good moment, 2026-11-20T09:15:00Z (got %s)" % (t or "nothing")
    return "ok"


def review():
    cmds = commands("review.sh")
    if cmds is None:
        return "~/review.sh does not exist yet"
    rem = [c for c in cmds if c.startswith("az policy remediation create")]
    if not rem or "inherit-costcenter-tag" not in rem[0]:
        return "add az policy remediation create for the Modify assignment inherit-costcenter-tag (Audit assignments cannot be remediated)"
    if any("require-costcenter-tag" in c or "mcsb" in c for c in rem):
        return "only the Modify assignment can be remediated: require-costcenter-tag and the benchmark only audit"
    ex = [c for c in cmds if c.startswith("az policy exemption create")]
    if len(ex) != 1:
        return "add one az policy exemption create, for the legacy SFTP storage account only"
    e = ex[0]
    if "stshopsftp" not in (arg(e, "--scope") or ""):
        return "scope the exemption to the stshopsftp storage account's id, nothing wider"
    if (arg(e, "--exemption-category", "-e") or "").lower() != "waiver":
        return "it is a Waiver (the risk is accepted for now), not Mitigated"
    if not arg(e, "--expires-on"):
        return "give the exemption an --expires-on date, so it comes back for review"
    if not arg(e, "--policy-assignment", "-a"):
        return "name the assignment it exempts from (--policy-assignment)"
    sec = [c for c in cmds if c.startswith("az security pricing create")]
    if not sec or (arg(sec[0], "-n", "--name") or "") != "StorageAccounts" or (arg(sec[0], "--tier") or "").lower() != "standard":
        return "turn on Defender for Storage: az security pricing create -n StorageAccounts --tier Standard"
    return "ok"


if __name__ == "__main__":
    print({"restore": restore, "review": review}[sys.argv[1]]())
