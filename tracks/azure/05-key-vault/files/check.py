#!/usr/bin/env python3
"""Checks for this module that a jq one-liner cannot express well. Prints "ok" or what is wrong.
  check.py fix   ~/fix.sh grants Secrets User at the vault to id-shop-api's object id, points
                 keyVaultReferenceIdentity at its resource id, and deletes the orphaned assignment"""
import os
import re
import sys

HOME = os.path.expanduser("~")
SUB = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg-shop-prod/providers"
VAULT = SUB + "/Microsoft.KeyVault/vaults/kv-shop-prod"
UAMI = SUB + "/Microsoft.ManagedIdentity/userAssignedIdentities/id-shop-api"
PRINCIPAL = "8d4f2c61-5a3b-4e7d-b912-6c0a1e9f3b25"
CLIENT = "3c9e1f2a-7b44-4d1e-9a6f-0d2b8c5e7a11"
ORPHAN = VAULT + "/providers/Microsoft.Authorization/roleAssignments/5b0e3f7a-1c2d-4e5f-8a9b-0c1d2e3f4a5b"


def commands(path):
    if not os.path.exists(path):
        return None
    text = open(path, encoding="utf-8").read().replace("\\\n", " ")
    return [l.strip() for l in text.splitlines() if l.strip().startswith("az ")]


def fix():
    cmds = commands(os.path.join(HOME, "fix.sh"))
    if cmds is None:
        return "~/fix.sh does not exist yet"
    grant = ref = orphan = False
    for c in cmds:
        if c.startswith("az role assignment create"):
            if CLIENT in c:
                return "that is the identity's client id; role assignments take its object (principal) id"
            if PRINCIPAL not in c:
                return "grant the role to id-shop-api's principal id (from identity.json)"
            if not re.search(r"--role\s+(\"Key Vault Secrets User\"|'Key Vault Secrets User'|4633458b-17de-408a-b874-0445c86b69e6)", c):
                return "the role is Key Vault Secrets User (quote the name)"
            m = re.search(r"--scope\s+(\S+)", c)
            if not m or m.group(1).strip("\"'") != VAULT:
                return "scope the assignment to the vault's id, nothing broader"
            grant = True
        elif c.startswith("az resource update") or c.startswith("az webapp update"):
            if "keyVaultReferenceIdentity" not in c:
                return "set properties.keyVaultReferenceIdentity: " + c[:70]
            if UAMI not in c:
                return "keyVaultReferenceIdentity takes the identity's resource id (/subscriptions/.../userAssignedIdentities/id-shop-api)"
            ref = True
        elif c.startswith("az role assignment delete"):
            if ORPHAN not in c:
                return "delete only the orphaned assignment (the one whose principal no longer exists), by its id"
            orphan = True
        else:
            return "unexpected command: " + c[:70]
    if not grant:
        return "missing: az role assignment create ... --role \"Key Vault Secrets User\" --scope <vault id>"
    if not ref:
        return "missing: az resource update --ids <app id> --set properties.keyVaultReferenceIdentity=<identity resource id>"
    if not orphan:
        return "missing: az role assignment delete --ids <the orphaned assignment's id>"
    return "ok"


if __name__ == "__main__":
    print({"fix": fix}[sys.argv[1]]())
