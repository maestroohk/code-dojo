#!/usr/bin/env python3
"""Checks for the project's stages, on what Bicep really compiles ~/shop/infra/main.bicep to (dojo-arm).
Prints "ok" or the first problem found. Usage: check.py s1|s2|s3|s4a|s4|s5|deploy

Bicep keeps expressions as ARM strings ("[parameters('env')]"), so the checks look for the right resource types and
properties, and for references (a parameter, a resource id) where a value is computed, never for exact names."""
import json
import os
import re
import subprocess
import sys

HOME = os.path.expanduser("~")
MAIN = os.path.join(HOME, "shop", "infra", "main.bicep")
SECRETS_USER = "4633458b-17de-408a-b874-0445c86b69e6"
BROAD = {"8e3af657-a8ff-443c-a75c-2fe8c4bcb635": "Owner", "b24988ac-6180-42a0-ab88-20f7382dd24c": "Contributor",
         "00482a5a-887f-4fb3-b363-3b7fe8e74483": "Key Vault Administrator", "b86a8fe4-44ce-4948-aee5-eccb2c155cd7": "Key Vault Secrets Officer"}


class Fail(Exception):
    pass


def need(ok, why):
    if not ok:
        raise Fail(why)


def arm(*extra):
    p = subprocess.run(["dojo-arm", MAIN, *extra], capture_output=True, text=True)
    if p.returncode != 0:
        raise Fail("main.bicep does not compile: " + (p.stderr.strip().splitlines() or ["?"])[0])
    return json.loads(p.stdout)


R = None
T = None


def res(typ):
    return [r for r in R if r.get("type", "").lower() == typ.lower()]


def one(typ, what):
    found = res(typ)
    need(found, "no %s (%s) yet" % (what, typ))
    return found[0]


def text(x):
    return json.dumps(x)


def props(r):
    return r.get("properties") or {}


def site():
    return next((s for s in res("Microsoft.Web/sites") if s.get("kind") == "app,linux"), None)


def settings(r):
    return {s.get("name"): s.get("value") for s in (props(r).get("siteConfig") or {}).get("appSettings") or []}


def s1():
    need(res("Microsoft.ManagedIdentity/userAssignedIdentities"), "stage 1: add the user-assigned identity (Microsoft.ManagedIdentity/userAssignedIdentities)")
    need(any(r.get("name") == "monitoring" for r in res("Microsoft.Resources/deployments")), "stage 1: monitoring should be a module named 'monitoring' (modules/monitoring.bicep)")
    one("Microsoft.OperationalInsights/workspaces", "Log Analytics workspace")
    appi = one("Microsoft.Insights/components", "Application Insights")
    need("workspaces" in text(props(appi).get("WorkspaceResourceId")), "stage 1: Application Insights must be workspace-based (WorkspaceResourceId: log.id)")
    for r in R:
        if r.get("type") == "Microsoft.Resources/deployments" or "location" not in r:
            continue
        loc = r["location"]
        need(loc == "global" or "parameters('location')" in str(loc), "%s %s: the location should come from the location parameter, not a literal (%s)" % (r["type"], r.get("name"), loc))
        need("tags" in r, "%s %s has no tags: every resource gets the tags parameter" % (r["type"], r.get("name")))
    env = (T.get("parameters") or {}).get("env") or {}
    need(sorted(env.get("allowedValues") or []) == ["dev", "prod"], "stage 1: main.bicep needs `@allowed(['dev', 'prod']) param env string`")


def s2():
    s = site()
    need(s, "stage 2: no web app (Microsoft.Web/sites with kind 'app,linux') yet")
    one("Microsoft.Web/serverfarms", "App Service plan")
    need("UserAssigned" in str((s.get("identity") or {}).get("type")), "stage 2: the app runs as the user-assigned identity (identity.type 'UserAssigned')")
    p, c = props(s), props(s).get("siteConfig") or {}
    need(p.get("httpsOnly") is True, "stage 2: httpsOnly: true on the app")
    need(c.get("minTlsVersion") == "1.2", "stage 2: minTlsVersion '1.2'")
    need(c.get("ftpsState") == "Disabled", "stage 2: ftpsState 'Disabled'")
    need(c.get("healthCheckPath"), "stage 2: a healthCheckPath, so App Service takes unhealthy instances out")
    st = settings(s)
    for k in ("AZURE_CLIENT_ID", "APPLICATIONINSIGHTS_CONNECTION_STRING", "KeyVault__Uri"):
        need(k in st, "stage 2: the app setting %s is missing" % k)
    need("clientid" in str(st["AZURE_CLIENT_ID"]).lower(),"stage 2: AZURE_CLIENT_ID should be the identity's client id")
    slots = [r for r in res("Microsoft.Web/sites/slots")]
    need(slots, "stage 2: add the staging slot (Microsoft.Web/sites/slots)")
    need(all(props(x).get("httpsOnly") is True for x in slots), "stage 2: the slot needs httpsOnly too")
    sticky = [r for r in res("Microsoft.Web/sites/config") if "slotConfigNames" in str(r.get("name"))]
    need(sticky and "ASPNETCORE_ENVIRONMENT" in text(props(sticky[0]).get("appSettingNames")), "stage 2: make ASPNETCORE_ENVIRONMENT slot-sticky (sites/config 'slotConfigNames')")


def s3():
    v = one("Microsoft.KeyVault/vaults", "Key Vault")
    p = props(v)
    need(p.get("enableRbacAuthorization") is True, "stage 3: the vault uses Azure RBAC (enableRbacAuthorization: true)")
    need(p.get("enablePurgeProtection") is True, "stage 3: enablePurgeProtection: true")
    ras = res("Microsoft.Authorization/roleAssignments")
    need(ras, "stage 3: no role assignment yet")
    whole = text(T)
    for gid, role in BROAD.items():
        need(gid not in whole, "stage 3: the template assigns %s: the app only needs Key Vault Secrets User" % role)
    for ra in ras:
        need("Microsoft.KeyVault/vaults" in str(ra.get("scope")), "stage 3: the role assignment's scope should be the vault (scope: vault), not the resource group")
        need(str(ra.get("name", "")).startswith("[guid("), "stage 3: name the assignment with guid(vault.id, principalId, roleId), so redeploys are idempotent")
        need(props(ra).get("principalType") == "ServicePrincipal", "stage 3: principalType 'ServicePrincipal' (it avoids a replication race on new identities)")
        need(SECRETS_USER in str(props(ra).get("roleDefinitionId")), "stage 3: roleDefinitionId should be Key Vault Secrets User (%s)" % SECRETS_USER)
    s = site()
    need(s and props(s).get("keyVaultReferenceIdentity"), "stage 3: set keyVaultReferenceIdentity on the app to the user-assigned identity")
    need(any(str(v).find("@Microsoft.KeyVault(SecretUri=") >= 0 for v in settings(s).values()), "stage 3: add an app setting that is a Key Vault reference: @Microsoft.KeyVault(SecretUri=...)")


def s4a():
    srv = one("Microsoft.Sql/servers", "SQL server")
    p = props(srv)
    a = p.get("administrators") or {}
    need(a.get("azureADOnlyAuthentication") is True, "stage 4: Microsoft Entra-only authentication (administrators.azureADOnlyAuthentication: true)")
    need(a.get("principalType") == "Group" and a.get("administratorType") == "ActiveDirectory", "stage 4: an Entra group as the admin (administratorType 'ActiveDirectory', principalType 'Group')")
    need("parameters(" in str(a.get("sid")), "stage 4: the admin group's object id comes from a parameter")
    need("administratorLoginPassword" not in p, "stage 4: no SQL admin password at all")
    need(p.get("publicNetworkAccess") == "Disabled", "stage 4: publicNetworkAccess 'Disabled' on the SQL server")
    db = one("Microsoft.Sql/servers/databases", "database")
    need("_S_" in str((db.get("sku") or {}).get("name")), "stage 4: a serverless database (sku GP_S_Gen5)")
    cs = str(settings(site()).get("ConnectionStrings__Shop", ""))
    need("Authentication=Active Directory" in cs and "Password=" not in cs, "stage 4: the app's ConnectionStrings__Shop signs in with its identity (Authentication=Active Directory Managed Identity), no password")


def zone_kind(z):
    n = str(z.get("name"))
    if "vaultcore" in n:
        return "vault"
    if "sqlServerHostname" in n or "privatelink.database.windows.net" in n:
        return "sqlServer"
    return "?"


def s4():
    vnet = one("Microsoft.Network/virtualNetworks", "virtual network")
    subnets = {sn.get("name"): sn.get("properties") or {} for sn in props(vnet).get("subnets") or []}
    need("snet-app" in subnets and "snet-pe" in subnets, "stage 4: the VNet needs the subnets snet-app and snet-pe")
    need("Microsoft.Web/serverFarms" in text(subnets["snet-app"].get("delegations")), "stage 4: snet-app must be delegated to Microsoft.Web/serverFarms (VNet integration)")
    zones = res("Microsoft.Network/privateDnsZones")
    kinds = {zone_kind(z) for z in zones}
    need({"vault", "sqlServer"} <= kinds, "stage 4: private DNS zones privatelink.vaultcore.azure.net and privatelink.database.windows.net (written as 'privatelink${environment().suffixes.sqlServerHostname}')")
    links = res("Microsoft.Network/privateDnsZones/virtualNetworkLinks")
    need(len(links) >= 2 and all("virtualNetworks" in text(props(l).get("virtualNetwork")) for l in links), "stage 4: link each zone to the VNet (privateDnsZones/virtualNetworkLinks)")
    pes = res("Microsoft.Network/privateEndpoints")
    groups = res("Microsoft.Network/privateEndpoints/privateDnsZoneGroups")
    want = {"vault": "vaultcore", "sqlServer": "sqlServerHostname"}
    seen = set()
    for pe in pes:
        gid = " ".join(text(c.get("properties", {}).get("groupIds")) for c in props(pe).get("privateLinkServiceConnections") or [])
        kind = "vault" if '"vault"' in gid else "sqlServer" if "sqlServer" in gid else None
        if not kind:
            continue
        need("snet-pe" in text(props(pe).get("subnet")), "stage 4: private endpoints go in snet-pe")
        key = str(pe.get("name"))
        key = key[1:-1] if key.startswith("[") else key
        mine = [g for g in groups if key in text({"n": g.get("name"), "d": g.get("dependsOn")})]
        need(mine, "stage 4: the %s private endpoint needs a privateDnsZoneGroups child, so its A record lands in the zone" % kind)
        zone_ref = text([c.get("properties", {}).get("privateDnsZoneId") for g in mine for c in props(g).get("privateDnsZoneConfigs") or []])
        zone_names = [str(z.get("name")) for z in zones if zone_kind(z) == kind]
        ok = want[kind] in zone_ref or any((n[1:-1] if n.startswith("[") else n) in zone_ref for n in zone_names)
        need(ok, "stage 4: the %s endpoint's zone group must point at the %s zone" % (kind, "privatelink.vaultcore.azure.net" if kind == "vault" else "SQL"))
        seen.add(kind)
    need(seen == {"vault", "sqlServer"}, "stage 4: one private endpoint for the vault (groupIds ['vault']) and one for SQL (groupIds ['sqlServer'])")
    need(props(one("Microsoft.KeyVault/vaults", "vault")).get("publicNetworkAccess") == "Disabled", "stage 4: now that it has a private endpoint, the vault's publicNetworkAccess is 'Disabled'")
    need(props(site()).get("virtualNetworkSubnetId"), "stage 4: VNet-integrate the app (virtualNetworkSubnetId: the snet-app subnet id)")


def s5():
    prof = one("Microsoft.Cdn/profiles", "Front Door profile")
    need("Premium_AzureFrontDoor" in text(prof.get("sku")) or "Standard_AzureFrontDoor" in text(prof.get("sku")), "stage 5: a Front Door Standard or Premium profile")
    waf = one("Microsoft.Network/FrontDoorWebApplicationFirewallPolicies", "WAF policy")
    ps = props(waf).get("policySettings") or {}
    need(ps.get("mode") == "Prevention" and ps.get("enabledState") == "Enabled", "stage 5: the WAF policy is Enabled and in Prevention mode (Detection only logs)")
    need("Microsoft_DefaultRuleSet" in text(props(waf).get("managedRules")), "stage 5: the WAF uses the Microsoft_DefaultRuleSet managed rules")
    sec = one("Microsoft.Cdn/profiles/securityPolicies", "security policy")
    need("FrontDoorWebApplicationFirewallPolicies" in text(sec) or "wafPolicy" in text(sec), "stage 5: a securityPolicies resource associates the WAF policy with the endpoint")
    one("Microsoft.Cdn/profiles/afdEndpoints", "Front Door endpoint")
    one("Microsoft.Cdn/profiles/originGroups/origins", "origin")
    route = one("Microsoft.Cdn/profiles/afdEndpoints/routes", "route")
    need(props(route).get("forwardingProtocol") == "HttpsOnly", "stage 5: the route forwards to the origin over HTTPS only")
    c = props(site()).get("siteConfig") or {}
    need(c.get("ipSecurityRestrictionsDefaultAction") == "Deny", "stage 5: the app denies by default (ipSecurityRestrictionsDefaultAction: 'Deny')")
    rules = c.get("ipSecurityRestrictions")
    rt = text(rules) if not isinstance(rules, str) else text(T)
    need("AzureFrontDoor.Backend" in rt and "x-azure-fdid" in rt.lower(), "stage 5: allow only the AzureFrontDoor.Backend service tag with an x-azure-fdid header equal to your profile's frontDoorId")
    b = one("Microsoft.Consumption/budgets", "budget")
    kinds = {n.get("thresholdType") for n in (props(b).get("notifications") or {}).values()}
    need({"Actual", "Forecasted"} <= kinds, "stage 5: the budget needs an Actual and a Forecasted notification")
    locks = res("Microsoft.Authorization/locks")
    scopes = text([l.get("scope") for l in locks if props(l).get("level") == "CanNotDelete"])
    need("Microsoft.KeyVault/vaults" in scopes and "Microsoft.Sql/servers" in scopes, "stage 5: CanNotDelete locks on the vault and the SQL server")
    outs = (T.get("outputs") or {})
    bad = [k for k in outs if re.search(r"secret|password|key|connection", k, re.I)]
    need(not bad, "stage 5: main.bicep should output no secrets or connection strings (%s)" % ", ".join(bad))


def deploy():
    path = os.path.join(HOME, "shop", "deploy.sh")
    need(os.path.exists(path), "~/shop/deploy.sh does not exist yet")
    cmd = open(path, encoding="utf-8").read().replace("\\\n", " ")
    line = next((l for l in cmd.splitlines() if l.strip().startswith("az stack group create")), "")
    need(line, "deploy.sh should run az stack group create")
    need(re.search(r"--action-on-unmanage\s+(detachAll|deleteResources)\b", line), "use --action-on-unmanage detachAll (or deleteResources): never deleteAll for production data")
    need(re.search(r"--deny-settings-mode\s+(denyDelete|denyWriteAndDelete)\b", line), "protect the managed resources: --deny-settings-mode denyDelete (or denyWriteAndDelete)")
    need("main.bicepparam" in line and "main.bicep" in line.replace("main.bicepparam", ""), "pass the template (main.bicep) and the parameters file (main.bicepparam)")
    need(re.search(r"(-g|--resource-group)\s+rg-shop-prod\b", line), "deploy to the resource group rg-shop-prod")


if __name__ == "__main__":
    stage = sys.argv[1]
    try:
        if stage != "deploy":
            R = arm()
            T = arm("--template")
            T = T if isinstance(T, dict) else {}
        {"s1": s1, "s2": s2, "s3": s3, "s4a": s4a, "s4": s4, "s5": s5, "deploy": deploy}[stage]()
        print("ok")
    except Fail as e:
        print(e)
