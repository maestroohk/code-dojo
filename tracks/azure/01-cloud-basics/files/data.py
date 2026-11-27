#!/usr/bin/env python3
"""Sample exports for the cloud basics module, shaped exactly like the Azure CLI's JSON output:
  locations   az account list-locations -o json
  resources   az resource list -o json   (subscription "sub-shop-prod", example names and a fake subscription id)
  deny        the error az deployment group create prints when Azure Policy denies a deployment
  policy      az policy assignment show -n allowed-locations -o json
  orphans     az disk list + az network public-ip list (unattached resources that still cost money)
Usage: data.py NAME > NAME.json"""
import json
import sys

SUB = "00000000-0000-0000-0000-000000000000"

# name, display name, geography group, geography, physical location, has zones, pair
REGIONS = [
    ("westeurope", "West Europe", "Europe", "Europe", "Netherlands", True, "northeurope"),
    ("northeurope", "North Europe", "Europe", "Europe", "Ireland", True, "westeurope"),
    ("swedencentral", "Sweden Central", "Europe", "Sweden", "Gävle", True, "swedensouth"),
    ("swedensouth", "Sweden South", "Europe", "Sweden", "Malmo", False, "swedencentral"),
    ("germanywestcentral", "Germany West Central", "Europe", "Germany", "Frankfurt", True, "germanynorth"),
    ("germanynorth", "Germany North", "Europe", "Germany", "Berlin", False, "germanywestcentral"),
    ("francecentral", "France Central", "Europe", "France", "Paris", True, "francesouth"),
    ("francesouth", "France South", "Europe", "France", "Marseille", False, "francecentral"),
    ("uksouth", "UK South", "Europe", "United Kingdom", "London", True, "ukwest"),
    ("ukwest", "UK West", "Europe", "United Kingdom", "Cardiff", False, "uksouth"),
    ("norwayeast", "Norway East", "Europe", "Norway", "Norway", True, "norwaywest"),
    ("norwaywest", "Norway West", "Europe", "Norway", "Norway", False, "norwayeast"),
    ("switzerlandnorth", "Switzerland North", "Europe", "Switzerland", "Zurich", True, "switzerlandwest"),
    ("switzerlandwest", "Switzerland West", "Europe", "Switzerland", "Geneva", False, "switzerlandnorth"),
    ("polandcentral", "Poland Central", "Europe", "Poland", "Warsaw", True, None),
    ("italynorth", "Italy North", "Europe", "Italy", "Milan", True, None),
    ("spaincentral", "Spain Central", "Europe", "Spain", "Madrid", True, None),
    ("eastus", "East US", "US", "United States", "Virginia", True, "westus"),
    ("eastus2", "East US 2", "US", "United States", "Virginia", True, "centralus"),
    ("centralus", "Central US", "US", "United States", "Iowa", True, "eastus2"),
    ("southcentralus", "South Central US", "US", "United States", "Texas", True, "northcentralus"),
    ("westus2", "West US 2", "US", "United States", "Washington", True, "westcentralus"),
    ("westus3", "West US 3", "US", "United States", "Phoenix", True, "eastus"),
    ("southeastasia", "Southeast Asia", "Asia Pacific", "Asia Pacific", "Singapore", True, "eastasia"),
    ("japaneast", "Japan East", "Asia Pacific", "Japan", "Tokyo, Saitama", True, "japanwest"),
    ("australiaeast", "Australia East", "Asia Pacific", "Australia", "New South Wales", True, "australiasoutheast"),
]


def locations():
    out = []
    for name, disp, group, geo, phys, zones, pair in REGIONS:
        out.append({
            "availabilityZoneMappings": [{"logicalZone": str(z), "physicalZone": "%s-az%d" % (name, z)} for z in (1, 2, 3)] if zones else None,
            "displayName": disp,
            "id": "/subscriptions/%s/locations/%s" % (SUB, name),
            "metadata": {
                "geography": geo, "geographyGroup": group, "latitude": "0", "longitude": "0",
                "pairedRegion": [{"id": "/subscriptions/%s/locations/%s" % (SUB, pair), "name": pair}] if pair else [],
                "physicalLocation": phys, "regionCategory": "Recommended" if zones else "Other", "regionType": "Physical",
            },
            "name": name, "regionalDisplayName": "(%s) %s" % (group, disp), "type": "Region",
        })
    for name, disp, group in [("europe", "Europe", "Europe"), ("unitedstates", "United States", "US"), ("asiapacific", "Asia Pacific", "Asia Pacific")]:
        out.append({"availabilityZoneMappings": None, "displayName": disp, "id": "/subscriptions/%s/locations/%s" % (SUB, name),
                    "metadata": {"geography": None, "geographyGroup": group, "pairedRegion": None, "physicalLocation": None,
                                 "regionCategory": "Other", "regionType": "Logical"},
                    "name": name, "regionalDisplayName": disp, "type": "Region"})
    return out


def rid(rg, provider, name):
    return "/subscriptions/%s/resourceGroups/%s/providers/%s/%s" % (SUB, rg, provider, name)


# resource group, provider/type, name, location, tags, kind, sku
RES = [
    ("rg-shop-prod", "Microsoft.Web/serverFarms", "asp-shop-prod", "westeurope", {"costCenter": "4410", "env": "prod"}, "linux", {"name": "P1v3", "tier": "PremiumV3"}),
    ("rg-shop-prod", "Microsoft.Web/sites", "app-shop-api", "westeurope", {"costCenter": "4410", "env": "prod"}, "app,linux", None),
    ("rg-shop-prod", "Microsoft.Web/sites", "app-shop-web", "westeurope", {"env": "prod"}, "app,linux", None),
    ("rg-shop-prod", "Microsoft.Web/sites", "func-shop-orders", "westeurope", None, "functionapp,linux", None),
    ("rg-shop-prod", "Microsoft.KeyVault/vaults", "kv-shop-prod", "westeurope", {"costCenter": "4410", "env": "prod"}, None, {"family": "A", "name": "standard"}),
    ("rg-shop-prod", "Microsoft.Sql/servers", "sql-shop-prod", "westeurope", {"costCenter": "4410"}, "v12.0", None),
    ("rg-shop-prod", "Microsoft.Sql/servers/databases", "sql-shop-prod/shopdb", "westeurope", {"costCenter": "4410"}, "v12.0,user,vcore,serverless", {"name": "GP_S_Gen5", "tier": "GeneralPurpose"}),
    ("rg-shop-prod", "Microsoft.Storage/storageAccounts", "stshopprod", "westeurope", {"costCenter": "4410", "env": "prod"}, "StorageV2", {"name": "Standard_ZRS", "tier": "Standard"}),
    ("rg-shop-prod", "Microsoft.Storage/storageAccounts", "stshopexports", "northeurope", {"env": "prod"}, "StorageV2", {"name": "Standard_LRS", "tier": "Standard"}),
    ("rg-shop-prod", "Microsoft.Insights/components", "appi-shop-prod", "westeurope", {"costCenter": "4410"}, "web", None),
    ("rg-shop-prod", "Microsoft.OperationalInsights/workspaces", "log-shop-prod", "westeurope", {"costCenter": "4410"}, None, {"name": "PerGB2018"}),
    ("rg-shop-prod", "Microsoft.Cdn/profiles", "afd-shop", "global", {"costCenter": "4410"}, "frontdoor", {"name": "Standard_AzureFrontDoor"}),
    ("rg-shop-prod", "Microsoft.Network/virtualNetworks", "vnet-shop-prod", "westeurope", {"costCenter": "4410"}, None, None),
    ("rg-shop-prod", "Microsoft.Network/privateDnsZones", "privatelink.vaultcore.azure.net", "global", None, None, None),
    ("rg-shop-prod", "Microsoft.ServiceBus/namespaces", "sb-shop-prod", "eastus", None, None, {"name": "Standard", "tier": "Standard"}),
    ("rg-shop-prod", "Microsoft.ManagedIdentity/userAssignedIdentities", "id-shop-worker", "westeurope", {"costCenter": "4410"}, None, None),
    ("rg-shop-dev", "Microsoft.Web/serverFarms", "asp-shop-dev", "westeurope", {"costCenter": "4410", "env": "dev"}, "linux", {"name": "B1", "tier": "Basic"}),
    ("rg-shop-dev", "Microsoft.Web/sites", "app-shop-api-dev", "westeurope", {"costCenter": "4410", "env": "dev"}, "app,linux", None),
    ("rg-shop-dev", "Microsoft.Compute/virtualMachines", "vm-shop-jumpbox", "westeurope", {"env": "dev"}, None, None),
    ("rg-shop-dev", "Microsoft.Compute/disks", "vm-shop-jumpbox_OsDisk_1", "westeurope", None, None, {"name": "Premium_LRS", "tier": "Premium"}),
    ("rg-shop-dev", "Microsoft.Compute/disks", "vm-old-build_OsDisk_1", "westeurope", None, None, {"name": "Premium_LRS", "tier": "Premium"}),
    ("rg-shop-dev", "Microsoft.Network/publicIPAddresses", "pip-vm-old-build", "westeurope", None, None, {"name": "Standard", "tier": "Regional"}),
    ("rg-shop-dev", "Microsoft.Network/publicIPAddresses", "pip-vm-shop-jumpbox", "westeurope", {"env": "dev"}, None, {"name": "Standard", "tier": "Regional"}),
]


def resources():
    out = []
    for rg, typ, name, loc, tags, kind, sku in RES:
        o = {"id": rid(rg, typ, name.replace("/", "/databases/") if typ.endswith("/databases") else name),
             "identity": None, "kind": kind, "location": loc, "managedBy": None, "name": name, "plan": None, "properties": None,
             "resourceGroup": rg, "sku": sku, "tags": tags, "type": typ}
        if typ == "Microsoft.Sql/servers/databases":
            o["id"] = rid(rg, "Microsoft.Sql/servers", "sql-shop-prod/databases/shopdb")
            o["managedBy"] = rid(rg, "Microsoft.Sql/servers", "sql-shop-prod")
        if name == "vm-shop-jumpbox_OsDisk_1":
            o["managedBy"] = rid(rg, "Microsoft.Compute/virtualMachines", "vm-shop-jumpbox")
        if typ == "Microsoft.Web/sites" and name.startswith(("app-shop-api", "func")):
            o["identity"] = {"principalId": "6f1c2a7e-0000-4000-8000-00000000000%d" % (len(out) % 10), "tenantId": "11111111-1111-1111-1111-111111111111", "type": "SystemAssigned"}
        out.append(o)
    return out


def deny():
    return {"status": "Failed", "error": {"code": "InvalidTemplateDeployment",
        "message": "The template deployment failed because of policy violation. Please see details for more information.",
        "details": [{"code": "RequestDisallowedByPolicy", "target": "stshopreports",
            "message": "Resource 'stshopreports' was disallowed by policy. Policy identifiers: '[{\"policyAssignment\":{\"name\":\"allowed-locations\",\"id\":\"/providers/Microsoft.Management/managementGroups/mg-contoso-prod/providers/Microsoft.Authorization/policyAssignments/allowed-locations\"},\"policyDefinition\":{\"name\":\"e56962a6-4747-49cd-b67b-bf8b01975c4c\",\"id\":\"/providers/Microsoft.Authorization/policyDefinitions/e56962a6-4747-49cd-b67b-bf8b01975c4c\"}}]'.",
            "additionalInfo": [{"type": "PolicyViolation", "info": {"evaluationDetails": {"evaluatedExpressions": [{"result": "False", "expressionKind": "Field", "expression": "location", "path": "location",
                "expressionValue": "eastus", "targetValue": ["westeurope", "northeurope", "swedencentral"], "operator": "In"}]},
                "policyDefinitionDisplayName": "Allowed locations", "policyAssignmentName": "allowed-locations",
                "policyAssignmentScope": "/providers/Microsoft.Management/managementGroups/mg-contoso-prod", "policyAssignmentDisplayName": "Allowed locations (EU only)"}}]}]}}


def policy():
    return {"description": "Data residency: production workloads stay in the EU.", "displayName": "Allowed locations (EU only)", "enforcementMode": "Default",
            "id": "/providers/Microsoft.Management/managementGroups/mg-contoso-prod/providers/Microsoft.Authorization/policyAssignments/allowed-locations",
            "name": "allowed-locations", "notScopes": [],
            "parameters": {"listOfAllowedLocations": {"value": ["westeurope", "northeurope", "swedencentral"]}},
            "policyDefinitionId": "/providers/Microsoft.Authorization/policyDefinitions/e56962a6-4747-49cd-b67b-bf8b01975c4c",
            "scope": "/providers/Microsoft.Management/managementGroups/mg-contoso-prod", "type": "Microsoft.Authorization/policyAssignments"}


def orphans():
    disks = [r for r in resources() if r["type"] == "Microsoft.Compute/disks"]
    for d in disks:
        d["properties"] = {"diskSizeGB": 128, "diskState": "Attached" if d["managedBy"] else "Unattached", "timeCreated": "2025-03-02T09:14:00Z"}
    ips = [r for r in resources() if r["type"] == "Microsoft.Network/publicIPAddresses"]
    for p in ips:
        attached = p["name"] == "pip-vm-shop-jumpbox"
        p["properties"] = {"ipAddress": "20.0.113.%d" % (10 if attached else 11), "publicIPAllocationMethod": "Static",
                           "ipConfiguration": {"id": rid("rg-shop-dev", "Microsoft.Network/networkInterfaces", "nic-jumpbox/ipConfigurations/ipconfig1")} if attached else None}
    return {"disks": disks, "publicIps": ips}


if __name__ == "__main__":
    print(json.dumps({"locations": locations, "resources": resources, "deny": deny, "policy": policy, "orphans": orphans}[sys.argv[1]](), indent=2, ensure_ascii=False))
