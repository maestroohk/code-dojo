#!/usr/bin/env python3
"""Checks for this module's boss scripts. Prints "ok" or what is wrong.
  check.py fix403   ~/fix.sh removes the stale assignment and grants the new identity Secrets User on the vault
  check.py fed      ~/fed.sh adds a federated credential for the staging environment"""
import os
import re
import sys

HOME = os.path.expanduser("~")
KV = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg-shop-prod/providers/Microsoft.KeyVault/vaults/kv-shop-prod"
STALE = KV + "/providers/Microsoft.Authorization/roleAssignments/0d7a1c55-1111-4000-8000-000000000001"
NEW_OID = "9b3f2e11-0000-4000-8000-0000000000b2"


def commands(name):
    p = os.path.join(HOME, name)
    if not os.path.exists(p):
        return None
    text = open(p, encoding="utf-8").read().replace("\\\n", " ")
    return [l.strip() for l in text.splitlines() if l.strip().startswith("az ")]


def flag(cmd, *names):
    for n in names:
        m = re.search(r"(?:^|\s)%s[ =]+(\"[^\"]*\"|'[^']*'|\S+)" % re.escape(n), cmd)
        if m:
            return m.group(1).strip("\"'")
    return None


def fix403():
    cmds = commands("fix.sh")
    if cmds is None:
        return "~/fix.sh does not exist yet"
    creates = [c for c in cmds if c.startswith("az role assignment create")]
    deletes = [c for c in cmds if c.startswith("az role assignment delete")]
    if len(creates) != 1:
        return "expected exactly one az role assignment create (found %d)" % len(creates)
    c = creates[0]
    who = flag(c, "--assignee-object-id", "--assignee")
    if who != NEW_OID:
        return "grant the principal from the error's oid (%s), with --assignee-object-id" % NEW_OID
    if flag(c, "--assignee-principal-type") != "ServicePrincipal":
        return "add --assignee-principal-type ServicePrincipal"
    role = flag(c, "--role") or ""
    if role not in ("Key Vault Secrets User", "4633458b-17de-408a-b874-0445c86b69e6"):
        return "the error's action is secrets/getSecret/action: the smallest role is Key Vault Secrets User (got %r)" % role
    if (flag(c, "--scope") or "").rstrip("/") != KV:
        return "scope it to the vault's full resource id, nothing broader"
    if len(deletes) != 1 or STALE not in deletes[0]:
        return "also delete the stale assignment of the old, deleted identity (az role assignment delete --ids <its id>)"
    if any("0d7a1c55-1111-4000-8000-000000000002" in d or "0d7a1c55-1111-4000-8000-000000000003" in d for d in deletes):
        return "only the stale assignment should go"
    return "ok"


def fed():
    cmds = commands("fed.sh")
    if cmds is None:
        return "~/fed.sh does not exist yet"
    c = [x for x in cmds if x.startswith("az identity federated-credential create")]
    if len(c) != 1:
        return "expected one az identity federated-credential create"
    c = c[0]
    if flag(c, "--identity-name") != "id-shop-deploy":
        return "add it to the identity id-shop-deploy (--identity-name)"
    if flag(c, "--subject") != "repo:contoso/shop:environment:staging":
        return "the subject for jobs in the staging environment is repo:contoso/shop:environment:staging"
    if flag(c, "--issuer") != "https://token.actions.githubusercontent.com":
        return "the issuer is https://token.actions.githubusercontent.com"
    if flag(c, "--audiences") != "api://AzureADTokenExchange":
        return "the audience is api://AzureADTokenExchange"
    return "ok"


if __name__ == "__main__":
    print({"fix403": fix403, "fed": fed}[sys.argv[1]]())
