#!/usr/bin/env python3
"""roles.py FILE.bicep : one line per role assignment in the compiled template, with variables resolved:
  <role definition guid> <principalType> <vault|elsewhere> <identity|param|other> <named-by-role|named-other|not-guid>
  identity      principalId is a user-assigned identity's principalId (reference(...).principalId)
  param         principalId comes from a parameter
  named-by-role the name is guid(...) over something that includes the role definition id
Used by this module's checks (Bicep writes role ids in variables, so the ARM JSON holds variables('x'))."""
import json
import re
import subprocess
import sys

GUID = re.compile(r"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}")


def main(path):
    p = subprocess.run(["bicep", "build", "--stdout", path], capture_output=True, text=True)
    if p.returncode != 0:
        sys.stderr.write(p.stderr)
        return 1
    t = json.loads(p.stdout)
    variables = t.get("variables", {})

    def resolve(s):
        if not isinstance(s, str):
            return ""
        return re.sub(r"variables\('([^']+)'\)", lambda m: "'%s'" % variables.get(m.group(1), m.group(1)), s)

    res = t.get("resources", [])
    res = res.values() if isinstance(res, dict) else res
    lines = []
    for r in res:
        if r.get("type") != "Microsoft.Authorization/roleAssignments":
            continue
        props = r.get("properties", {})
        role = GUID.search(resolve(props.get("roleDefinitionId")))
        role = role.group(0) if role else "unknown-role"
        scope = "vault" if "Microsoft.KeyVault/vaults" in str(r.get("scope", "")) else "elsewhere"
        pid = resolve(props.get("principalId"))
        kind = "identity" if ("userAssignedIdentities" in pid and "principalId" in pid) else "param" if "parameters(" in pid else "other"
        name = resolve(r.get("name"))
        named = "not-guid" if not name.startswith("[guid(") else "named-by-role" if role in name else "named-other"
        lines.append("%s %s %s %s %s" % (role, props.get("principalType", "none"), scope, kind, named))
    print("\n".join(sorted(lines)))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1]))
