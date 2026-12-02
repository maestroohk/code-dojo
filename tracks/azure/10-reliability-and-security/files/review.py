#!/usr/bin/env python3
"""Artefacts for the production review (the boss), shaped like real CLI output, example names and fake ids:
  recommendations   az security assessment list -o json   (Defender for Cloud recommendations, trimmed)
  compliance        az policy state list --filter "complianceState eq 'NonCompliant'" -o json   (trimmed)
Usage: review.py NAME > NAME.json"""
import json
import sys

SUB = "00000000-0000-0000-0000-000000000000"


def rid(rg, typ, name):
    return "/subscriptions/%s/resourceGroups/%s/providers/%s/%s" % (SUB, rg, typ, name)


ST = rid("rg-shop-prod", "Microsoft.Storage/storageAccounts", "stshopprod")
ST2 = rid("rg-shop-prod", "Microsoft.Storage/storageAccounts", "stshopexports")
ST3 = rid("rg-shop-dev", "Microsoft.Storage/storageAccounts", "stshopdev")
KV = rid("rg-shop-prod", "Microsoft.KeyVault/vaults", "kv-shop-prod")
APP = rid("rg-shop-prod", "Microsoft.Web/sites", "app-shop-api")
SQL = rid("rg-shop-prod", "Microsoft.Sql/servers", "sql-shop-prod")
VM = rid("rg-shop-dev", "Microsoft.Compute/virtualMachines", "vm-shop-jumpbox")
SFTP = rid("rg-shop-legacy", "Microsoft.Storage/storageAccounts", "stshopsftp")

# display name, severity, resource id, status
RECS = [
    ("Storage account public access should be disallowed", "Medium", ST2, "Unhealthy"),
    ("Key vaults should have deletion protection enabled", "Medium", KV, "Unhealthy"),
    ("Management ports of virtual machines should be protected with just-in-time network access control", "High", VM, "Unhealthy"),
    ("Machines should have vulnerability findings resolved", "High", VM, "Unhealthy"),
    ("SQL servers should have vulnerability findings resolved", "High", SQL, "Unhealthy"),
    ("App Service apps should only be accessible over HTTPS", "Medium", APP, "Healthy"),
    ("Storage accounts should prevent shared key access", "Medium", SFTP, "Unhealthy"),
    ("Diagnostic logs in App Service should be enabled", "Low", APP, "Unhealthy"),
    ("Storage accounts should restrict network access using virtual network rules", "Medium", ST, "Healthy"),
]


def recommendations():
    out = []
    for i, (name, sev, res, status) in enumerate(RECS):
        out.append({"id": "%s/providers/Microsoft.Security/assessments/%08x-0000-4000-8000-%012x" % (res, i + 1, i + 1),
                    "name": "%08x-0000-4000-8000-%012x" % (i + 1, i + 1), "type": "Microsoft.Security/assessments",
                    "displayName": name, "metadata": {"severity": sev, "assessmentType": "BuiltIn"},
                    "resourceDetails": {"Id": res, "Source": "Azure"}, "status": {"code": status, "cause": "" if status == "Healthy" else "OffByPolicy" if i == 7 else ""}})
    return out


# assignment, definition reference / name, resource
STATES = [
    ("mcsb", "storageAccountsShouldPreventSharedKeyAccess", SFTP),
    ("mcsb", "storageAccountsShouldPreventSharedKeyAccess", ST3),
    ("mcsb", "keyVaultsShouldHaveDeletionProtectionEnabled", KV),
    ("mcsb", "storageAccountPublicAccessShouldBeDisallowed", ST2),
    ("require-costcenter-tag", "", rid("rg-shop-prod", "Microsoft.ServiceBus/namespaces", "sb-shop-prod")),
    ("require-costcenter-tag", "", rid("rg-shop-prod", "Microsoft.Web/sites", "func-shop-orders")),
    ("require-costcenter-tag", "", rid("rg-shop-dev", "Microsoft.Compute/disks", "vm-old-build_OsDisk_1")),
    ("inherit-costcenter-tag", "", rid("rg-shop-prod", "Microsoft.ServiceBus/namespaces", "sb-shop-prod")),
    ("inherit-costcenter-tag", "", rid("rg-shop-prod", "Microsoft.Web/sites", "func-shop-orders")),
    ("inherit-costcenter-tag", "", rid("rg-shop-dev", "Microsoft.Compute/disks", "vm-old-build_OsDisk_1")),
    ("inherit-costcenter-tag", "", rid("rg-shop-dev", "Microsoft.Network/publicIPAddresses", "pip-vm-old-build")),
    ("inherit-costcenter-tag", "", SFTP),
    ("inherit-costcenter-tag", "", ST3),
]
EFFECT = {"mcsb": "audit", "require-costcenter-tag": "audit", "inherit-costcenter-tag": "modify"}


def compliance():
    out = []
    for a, ref, res in STATES:
        out.append({"complianceState": "NonCompliant", "isCompliant": False, "resourceId": res, "resourceType": res.split("/providers/")[1].rsplit("/", 1)[0],
                    "resourceGroup": res.split("/")[4], "policyAssignmentName": a,
                    "policyAssignmentId": "/subscriptions/%s/providers/Microsoft.Authorization/policyAssignments/%s" % (SUB, a),
                    "policyAssignmentScope": "/subscriptions/%s" % SUB, "policyDefinitionAction": EFFECT[a],
                    "policyDefinitionReferenceId": ref, "policySetDefinitionName": "1f3afdf9-d0c9-4c3d-847f-89da613e70a8" if a == "mcsb" else "",
                    "timestamp": "2026-11-26T03:12:44Z"})
    return out


if __name__ == "__main__":
    print(json.dumps({"recommendations": recommendations, "compliance": compliance}[sys.argv[1]](), indent=2))
