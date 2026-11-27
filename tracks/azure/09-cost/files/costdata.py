#!/usr/bin/env python3
"""A Cost Management export for subscription sub-shop-prod, 1 to 26 November 2026, in the FOCUS format
(the columns Cost Management's "FOCUS cost and usage" export writes, a useful subset). One row per resource per day,
plus the month's savings plan purchase. EXAMPLE PRICES ONLY: the unit prices here are invented to be round and
readable; they are not Azure's list prices. Two things went wrong this month (the boss finds them):
  - from 18 November the batch plan asp-shop-batch (P3v3) runs 10 instances instead of 1 (a load test that was
    never scaled back);
  - from 20 November the workspace log-shop-prod ingests about 58 GB a day instead of 2 (a release turned on
    Debug logging).
Usage: costdata.py            the CSV on stdout
       costdata.py --rows     the rows as JSON (for the checks)"""
import csv
import json
import sys

SUB = "00000000-0000-0000-0000-000000000000"
DAYS = 26


def rid(rg, typ, name):
    return "/subscriptions/%s/resourceGroups/%s/providers/%s/%s" % (SUB, rg, typ, name)


PROD = {"costCenter": "4410", "env": "prod"}
# name, resource group, type, service name, service category, region, tags, pricing, unit, quantity(day), unit price
RES = [
    ("asp-shop-prod", "rg-shop-prod", "Microsoft.Web/serverFarms", "Azure App Service", "Compute", "westeurope", PROD, "Committed", "Hours", lambda d: 48, 0.25),
    ("asp-shop-batch", "rg-shop-prod", "Microsoft.Web/serverFarms", "Azure App Service", "Compute", "westeurope", PROD, "Standard", "Hours", lambda d: 24 if d < 18 else 240, 1.00),
    ("sql-shop-prod/shopdb", "rg-shop-prod", "Microsoft.Sql/servers/databases", "SQL Database", "Databases", "westeurope", PROD, "Standard", "vCore Hours", lambda d: 36 + (d * 7) % 5, 0.50),
    ("stshopprod", "rg-shop-prod", "Microsoft.Storage/storageAccounts", "Storage", "Storage", "westeurope", PROD, "Standard", "GB/Month", lambda d: 3100, 0.001),
    ("log-shop-prod", "rg-shop-prod", "Microsoft.OperationalInsights/workspaces", "Log Analytics", "Management and Governance", "westeurope", PROD, "Standard", "GB", lambda d: 2 if d < 20 else 58, 2.60),
    ("afd-shop", "rg-shop-prod", "Microsoft.Cdn/profiles", "Azure Front Door", "Networking", "global", PROD, "Standard", "Hours", lambda d: 24, 0.05),
    ("pe-kv-shop", "rg-shop-prod", "Microsoft.Network/privateEndpoints", "Azure Private Link", "Networking", "westeurope", PROD, "Standard", "Hours", lambda d: 24, 0.01),
    ("pe-sql-shop", "rg-shop-prod", "Microsoft.Network/privateEndpoints", "Azure Private Link", "Networking", "westeurope", PROD, "Standard", "Hours", lambda d: 24, 0.01),
    ("sb-shop-prod", "rg-shop-prod", "Microsoft.ServiceBus/namespaces", "Service Bus", "Integration", "eastus", {}, "Standard", "Hours", lambda d: 24, 0.0125),
    ("sb-shop-prod", "rg-shop-prod", "Microsoft.ServiceBus/namespaces", "Bandwidth", "Networking", "eastus", {}, "Standard", "GB", lambda d: 55, 0.02),
    ("func-shop-orders", "rg-shop-prod", "Microsoft.Web/sites", "Azure Functions", "Compute", "westeurope", {}, "Standard", "GB Seconds", lambda d: 25000, 0.000016),
    ("vm-old-build_OsDisk_1", "rg-shop-dev", "Microsoft.Compute/disks", "Storage", "Storage", "westeurope", {}, "Standard", "Disk/Month", lambda d: 1, 0.70),
    ("pip-vm-old-build", "rg-shop-dev", "Microsoft.Network/publicIPAddresses", "Virtual Network", "Networking", "westeurope", {}, "Standard", "Hours", lambda d: 24, 0.005),
    ("asp-shop-dev", "rg-shop-dev", "Microsoft.Web/serverFarms", "Azure App Service", "Compute", "westeurope", {"costCenter": "4410", "env": "dev"}, "Standard", "Hours", lambda d: 24, 0.05),
]
SAVINGS = 0.30          # the compute savings plan's example discount
COLUMNS = ["ChargePeriodStart", "ChargePeriodEnd", "ChargeCategory", "BillingCurrency", "BilledCost", "EffectiveCost", "ListCost",
           "PricingCategory", "ServiceName", "ServiceCategory", "RegionId", "ResourceId", "ResourceName", "ResourceType",
           "x_ResourceGroupName", "SubAccountName", "ConsumedQuantity", "ConsumedUnit", "Tags"]


def rows():
    out = [{"ChargePeriodStart": "2026-11-01T00:00:00Z", "ChargePeriodEnd": "2026-12-01T00:00:00Z", "ChargeCategory": "Purchase", "BillingCurrency": "EUR",
            "BilledCost": 252.00, "EffectiveCost": 0.0, "ListCost": 0.0, "PricingCategory": "Committed", "ServiceName": "Azure Savings Plan for Compute",
            "ServiceCategory": "Compute", "RegionId": "global", "ResourceId": "/providers/Microsoft.BillingBenefits/savingsPlanOrders/sp-shop-compute",
            "ResourceName": "sp-shop-compute", "ResourceType": "Microsoft.BillingBenefits/savingsPlanOrders", "x_ResourceGroupName": "", "SubAccountName": "sub-shop-prod",
            "ConsumedQuantity": 1, "ConsumedUnit": "Purchase", "Tags": "{}"}]
    for d in range(1, DAYS + 1):
        for name, rg, typ, svc, cat, region, tags, pricing, unit, qty, price in RES:
            q = qty(d)
            lst = round(q * price, 2)
            eff = round(lst * (1 - SAVINGS), 2) if pricing == "Committed" else lst
            out.append({"ChargePeriodStart": "2026-11-%02dT00:00:00Z" % d, "ChargePeriodEnd": "2026-11-%02dT00:00:00Z" % (d + 1) if d < 30 else "2026-12-01T00:00:00Z",
                        "ChargeCategory": "Usage", "BillingCurrency": "EUR", "BilledCost": 0.0 if pricing == "Committed" else eff, "EffectiveCost": eff, "ListCost": lst,
                        "PricingCategory": pricing, "ServiceName": svc, "ServiceCategory": cat, "RegionId": region,
                        "ResourceId": rid(rg, typ.replace("/databases", ""), name.replace("/", "/databases/")), "ResourceName": name, "ResourceType": typ,
                        "x_ResourceGroupName": rg, "SubAccountName": "sub-shop-prod", "ConsumedQuantity": q, "ConsumedUnit": unit,
                        "Tags": json.dumps(tags, separators=(",", ":"))})
    return out


if __name__ == "__main__":
    if "--rows" in sys.argv:
        print(json.dumps(rows()))
    else:
        w = csv.DictWriter(sys.stdout, fieldnames=COLUMNS, lineterminator="\n")
        w.writeheader()
        for r in rows():
            w.writerow({k: ("%.2f" % v if k in ("BilledCost", "EffectiveCost", "ListCost") else v) for k, v in r.items()})
