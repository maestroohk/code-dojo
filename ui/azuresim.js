// The Azure builder's simulator (lab-azurebuild.js): pure JavaScript, no DOM, so it runs in the browser and in Node
// (tests/CodeDojo.Tests/azuresim.test.mjs). A model is { blocks, wires, roles }:
//   blocks  users, Front Door, App Service web apps and function apps, user-assigned managed identities, Key Vaults,
//           Azure SQL databases, storage accounts, private endpoints and private DNS zones;
//   wires   who calls whom (a web app -> its vault, with the auth method it uses), which identity is attached to which
//           app, which resource a private endpoint is for;
//   roles   Azure RBAC role assignments: { principal, role, scope } with scope a resource id, 'rg' or 'sub'.
// run() sends the customers' request through it plus the challenge's probes (someone calling the app's
// *.azurewebsites.net name directly, a request through somebody else's Front Door, a laptop on the internet calling
// the vault) and explains every step the way Azure reports it: the DNS answer, the network path, the token, the role
// check, and the exact error a developer would see (ForbiddenByRbac, KeyBasedAuthenticationNotPermitted, error 47073,
// "Login failed for user '<token-identified principal>'", Key Vault reference status MSINotEnabled ...).
// toBicep() writes the same model as a Bicep file, so the board and the IaC never disagree.

export const KINDS = {
  user: { label: 'Customers', icon: 'Ã°Å¸â€˜Â¥' },
  frontdoor: { label: 'Front Door', icon: 'Ã°Å¸Å’Â' },
  web: { label: 'App Service web app', icon: 'Ã¢â€“Â£' },
  func: { label: 'Function app', icon: 'Ã†â€™' },
  uami: { label: 'Managed identity', icon: 'Ã°Å¸ÂªÂª' },
  keyvault: { label: 'Key Vault', icon: 'Ã°Å¸â€Â' },
  sql: { label: 'Azure SQL Database', icon: 'Ã°Å¸â€ºÂ¢' },
  storage: { label: 'Storage account', icon: 'Ã°Å¸â€”â€ž' },
  pe: { label: 'Private endpoint', icon: 'Ã¢Å Â¸' },
  dns: { label: 'Private DNS zone', icon: 'Ã°Å¸Â§Â­' },
};

export const DEFAULTS = {
  user: {},
  frontdoor: { waf: false },
  web: { system: false, vnet: false, access: 'all', clientId: '', kvRefIdentity: '' },
  func: { system: false, vnet: false, access: 'all', clientId: '', kvRefIdentity: '' },
  uami: {},
  keyvault: { publicAccess: true, rbac: true, policies: [] },
  sql: { publicAccess: true, entraOnly: false, users: [] },
  storage: { publicAccess: true, sharedKey: true },
  pe: {},
  dns: { zone: 'privatelink.vaultcore.azure.net', linked: true },
};

export const COMPUTE = ['web', 'func'];
export const DATA = ['keyvault', 'sql', 'storage'];

/** Which kinds a block's output may be wired to. */
export const TARGETS = {
  user: ['frontdoor', 'web'],
  frontdoor: ['web', 'func'],
  web: ['keyvault', 'sql', 'storage'],
  func: ['keyvault', 'sql', 'storage'],
  uami: ['web', 'func'],
  pe: ['keyvault', 'sql', 'storage'],
  keyvault: [], sql: [], storage: [], dns: [],
};
/** Kinds with one downstream: wiring a new one replaces the old wire. */
export const SINGLE_OUT = ['user', 'frontdoor', 'pe'];

/** How each data service is found and what its private DNS zone is called (the names Azure uses). */
export const SERVICE = {
  keyvault: { suffix: 'vault.azure.net', zone: 'privatelink.vaultcore.azure.net', ip: '20.61.103.228', pe: '10.20.2.4', group: 'vault' },
  sql: { suffix: 'database.windows.net', zone: 'privatelink.database.windows.net', ip: '20.50.73.10', pe: '10.20.2.5', group: 'sqlServer' },
  storage: { suffix: 'blob.core.windows.net', zone: 'privatelink.blob.core.windows.net', ip: '20.60.88.4', pe: '10.20.2.6', group: 'blob' },
};
export const ZONES = Object.values(SERVICE).map(s => s.zone);

/** Built-in roles (real names and ids). control: can manage the resource; data: what it allows inside it. */
export const ROLES = {
  Owner: { id: '8e3af657-a8ff-443c-a75c-2fe8c4bcb635', control: 'write', data: [], for: ['any'] },
  Contributor: { id: 'b24988ac-6180-42a0-ab88-20f7382dd24c', control: 'write', data: [], for: ['any'] },
  Reader: { id: 'acdd72a7-3385-48ef-bd42-f606fba81ae7', control: 'read', data: [], for: ['any'] },
  'Key Vault Administrator': { id: '00482a5a-887f-4fb3-b363-3b7fe8e74483', data: ['secrets/get', 'secrets/set', 'keys', 'certificates'], for: ['keyvault'] },
  'Key Vault Secrets Officer': { id: 'b86a8fe4-44ce-4948-aee5-eccb2c155cd7', data: ['secrets/get', 'secrets/set'], for: ['keyvault'] },
  'Key Vault Secrets User': { id: '4633458b-17de-408a-b874-0445c86b69e6', data: ['secrets/get'], for: ['keyvault'] },
  'Key Vault Reader': { id: '21090545-7ca7-4776-b22c-e363652d74d2', data: ['metadata'], for: ['keyvault'] },
  'Storage Blob Data Owner': { id: 'b7e6dc6d-f1e8-4753-8033-0f276bb0955b', data: ['blob/read', 'blob/write', 'blob/acl'], for: ['storage'] },
  'Storage Blob Data Contributor': { id: 'ba92f5b4-2d11-453d-a403-e96b0029c9fe', data: ['blob/read', 'blob/write'], for: ['storage'] },
  'Storage Blob Data Reader': { id: '2a2b9908-6ea1-4ae2-8e65-a410df84e7d1', data: ['blob/read'], for: ['storage'] },
  'Storage Account Contributor': { id: '17d1049b-9a84-46fb-8f53-869881c3d3ab', control: 'write', listKeys: true, data: [], for: ['storage'] },
};
/** The smallest built-in role for what a caller needs. */
export const LEAST = { 'secrets/get': 'Key Vault Secrets User', 'blob/read': 'Storage Blob Data Reader', 'blob/write': 'Storage Blob Data Contributor' };
export const SQL_ROLES = { read: 'db_datareader', readwrite: 'db_datareader + db_datawriter', owner: 'db_owner' };

/** Auth methods a call can use, per target kind. The first is the identity-based one. */
export const AUTHS = {
  keyvault: [['identity', 'Managed identity (SecretClient + DefaultAzureCredential)'], ['reference', 'Key Vault reference in an app setting'], ['clientsecret', 'App registration client secret in config']],
  sql: [['identity', 'Managed identity (Authentication=Active Directory Default)'], ['password', 'SQL login and password in the connection string']],
  storage: [['identity', 'Managed identity (BlobServiceClient + DefaultAzureCredential)'], ['key', 'Connection string with the account key']],
};
const SECRET_AUTHS = ['clientsecret', 'password', 'key'];

export const block = (kind, id, name, x = 0, y = 0, settings = {}) => ({ id, kind, name, x, y, ...structuredClone(DEFAULTS[kind]), ...settings });
export const wire = (from, to, extra = {}) => ({ id: `W-${from}-${to}`, from, to, ...extra });
export const byId = (m, id) => m.blocks.find(b => b.id === id);
export const outs = (m, b) => m.wires.filter(w => w.from === b.id).map(w => byId(m, w.to)).filter(Boolean);
export const ofKind = (m, ...kinds) => m.blocks.filter(b => kinds.includes(b.kind));
const ins = (m, b) => m.wires.filter(w => w.to === b.id).map(w => byId(m, w.from)).filter(Boolean);

export function canWire(m, from, to) {
  if (!from || !to || from.id === to.id) return false;
  return (TARGETS[from.kind] || []).includes(to.kind);
}

/** Adds a wire (replacing the old output of single-output blocks). New data calls default to the identity method. */
export function connect(m, fromId, toId) {
  const from = byId(m, fromId), to = byId(m, toId);
  if (!canWire(m, from, to)) return false;
  if (SINGLE_OUT.includes(from.kind)) m.wires = m.wires.filter(w => w.from !== from.id);
  if (!m.wires.some(w => w.from === fromId && w.to === toId)) {
    const extra = COMPUTE.includes(from.kind) && DATA.includes(to.kind) ? { auth: 'identity', ...(to.kind === 'storage' ? { access: 'read' } : {}), ...(to.kind === 'sql' ? { access: 'readwrite' } : {}) } : {};
    m.wires.push(wire(fromId, toId, extra));
  }
  return true;
}

export const host = b => (b.kind === 'web' || b.kind === 'func' ? `${b.name}.azurewebsites.net` : SERVICE[b.kind] ? `${b.name}.${SERVICE[b.kind].suffix}` : b.name);

/** The identities an app has: its system-assigned one (principal = the app's id) and every attached user-assigned one. */
export function identities(m, app) {
  const list = [];
  if (app.system) list.push({ principal: app.id, label: `${app.name} (system-assigned)`, type: 'system' });
  for (const u of ins(m, app).filter(b => b.kind === 'uami')) list.push({ principal: u.id, label: `${u.name} (user-assigned)`, type: 'user' });
  return list;
}

/** Every principal on the board that a role can be given to. */
export function principals(m) {
  const list = [];
  for (const b of m.blocks) {
    if (COMPUTE.includes(b.kind) && b.system) list.push({ principal: b.id, label: `${b.name} (system-assigned)` });
    if (b.kind === 'uami') list.push({ principal: b.id, label: `${b.name} (user-assigned)` });
  }
  return list;
}

const principalName = (m, id) => {
  const b = byId(m, id);
  if (!b) return 'Identity not found';
  if (b.kind === 'uami') return b.name;
  return b.system ? b.name : 'Identity not found';
};

/** The assignments that apply to a resource: on it, on the resource group, on the subscription. */
export const assignmentsFor = (m, target, principal) => (m.roles || []).filter(r => r.principal === principal && (r.scope === target.id || r.scope === 'rg' || r.scope === 'sub'));
const scopeLabel = (m, s) => (s === 'rg' ? 'resource group rg-shop-prod' : s === 'sub' ? 'the subscription' : byId(m, s)?.name || s);

export function mulberry32(seed) {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6D2B79F5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

export const CODE_TEXT = { 200: 'OK', 401: 'Unauthorized', 403: 'Forbidden', 500: 'Internal Server Error', 502: 'Bad Gateway', 0: 'no answer' };

// ---------------------------------------------------------------- one call from an app to a data service

/** What a call needs inside the target (the data action). */
function need(target, w) {
  if (target.kind === 'keyvault') return 'secrets/get';
  if (target.kind === 'storage') return w.access === 'write' ? 'blob/write' : 'blob/read';
  return w.access || 'readwrite';
}

/** DNS and network: does the call reach the service, and how? Returns { ok, lines, why, private } */
function network(m, app, target) {
  const s = SERVICE[target.kind];
  const pe = m.blocks.find(b => b.kind === 'pe' && outs(m, b).some(t => t.id === target.id));
  const zones = ofKind(m, 'dns');
  const zone = zones.find(z => z.zone === s.zone);
  const lines = [];
  const name = host(target);
  let priv = false;
  if (!app.vnet) {
    lines.push(`DNS: ${app.name} is not VNet-integrated, so it uses Azure's public DNS and leaves from the plan's shared outbound IPs.`);
    lines.push(pe ? `${name} Ã¢â€ â€™ CNAME ${target.name}.${s.zone} Ã¢â€ â€™ ${s.ip} (public IP: from outside the VNet the private endpoint is invisible)` : `${name} Ã¢â€ â€™ ${s.ip} (public IP)`);
  } else if (!pe) {
    lines.push(`DNS (inside vnet-shop): ${name} Ã¢â€ â€™ ${s.ip} (public IP: there is no private endpoint for ${target.name})`);
  } else if (!zone) {
    const wrong = zones.find(z => !ZONES.includes(z.zone) || z.zone.includes(target.kind === 'keyvault' ? 'vault' : target.kind === 'sql' ? 'database' : 'blob'));
    lines.push(`DNS (inside vnet-shop): ${name} Ã¢â€ â€™ CNAME ${target.name}.${s.zone} Ã¢â€ â€™ ${s.ip} (public IP)`);
    lines.push(wrong && wrong.zone !== s.zone
      ? `There is a private DNS zone "${wrong.zone}", but ${target.kind === 'keyvault' ? 'Key Vault' : 'this service'} private endpoints register in "${s.zone}". A zone with another name is never asked.`
      : `No private DNS zone "${s.zone}" exists, so the private endpoint's address ${s.pe} is in no zone the VNet can see. The name still resolves publicly.`);
  } else if (!zone.linked) {
    lines.push(`DNS (inside vnet-shop): ${name} Ã¢â€ â€™ CNAME ${target.name}.${s.zone} Ã¢â€ â€™ ${s.ip} (public IP)`);
    lines.push(`The zone "${s.zone}" holds the A record ${target.name} Ã¢â€ â€™ ${s.pe}, but it is not linked to vnet-shop, so the VNet's resolver (168.63.129.16) never looks in it.`);
  } else {
    priv = true;
    lines.push(`DNS (inside vnet-shop): ${name} Ã¢â€ â€™ CNAME ${target.name}.${s.zone} Ã¢â€ â€™ ${s.pe} (A record in the linked private DNS zone)`);
    lines.push(`Network: ${app.name} Ã¢â€ â€™ snet-app Ã¢â€ â€™ ${pe.name} in snet-pe (${s.pe}) Ã¢â€ â€™ ${target.name}. Traffic never leaves the VNet.`);
  }
  if (!priv && !target.publicAccess) {
    const err = {
      keyvault: `403 Forbidden Ã‚Â· ForbiddenByConnection: "Public network access is disabled and request is not from a trusted service nor via an approved private link."`,
      sql: `Error 47073: "Connection was denied because Deny Public Network Access is set to Yes. To connect to this server, use the Private Endpoint from inside your virtual network."`,
      storage: `403 Ã‚Â· AuthorizationFailure: "This request is not authorized to perform this operation." (public network access is disabled)`,
    }[target.kind];
    return { ok: false, lines, private: false, code: 403, why: `${target.name} has public network access disabled and this call arrived over the public endpoint. ${err}` };
  }
  return { ok: true, lines, private: priv };
}

/** The identity a call authenticates with, or an error the SDK or platform would report. */
function credential(m, app, w) {
  const ids = identities(m, app);
  if (w.auth === 'reference') {
    const refId = app.kvRefIdentity;
    if (refId) {
      if (!ids.some(i => i.principal === refId)) return { error: `Key Vault reference status: MSINotEnabled. keyVaultReferenceIdentity points at ${byId(m, refId)?.name || 'an identity'} that is not attached to ${app.name}.` };
      return { principal: refId, how: `App Service resolves the reference at start-up with ${byId(m, refId).name} (keyVaultReferenceIdentity).` };
    }
    if (!app.system) return { error: `Key Vault reference status: MSINotEnabled. References use the system-assigned identity unless keyVaultReferenceIdentity names a user-assigned one${ids.length ? ` (${app.name} has only ${ids.map(i => i.label).join(', ')})` : ''}. The setting still holds the literal text "@Microsoft.KeyVault(SecretUri=...)", and the app starts with that as its value.` };
    return { principal: app.id, how: `App Service resolves the reference at start-up with ${app.name}'s system-assigned identity.` };
  }
  if (w.auth === 'clientsecret') return { principal: 'sp-legacy', how: 'ClientSecretCredential: a client secret copied from an app registration into app settings. It works until the secret expires or leaks.' };
  if (w.auth === 'identity') {
    if (app.clientId) {
      if (!ids.some(i => i.principal === app.clientId)) return { error: `ManagedIdentityCredential authentication failed: Identity not found. AZURE_CLIENT_ID names ${byId(m, app.clientId)?.name || 'an identity'} that is not attached to ${app.name}.` };
      return { principal: app.clientId, how: `DefaultAzureCredential Ã¢â€ â€™ ManagedIdentityCredential with AZURE_CLIENT_ID = ${byId(m, app.clientId).name}'s client ID: a token from the App Service identity endpoint.` };
    }
    if (app.system) return { principal: app.id, how: `DefaultAzureCredential Ã¢â€ â€™ ManagedIdentityCredential: a token for ${app.name}'s system-assigned identity from the App Service identity endpoint. No secret anywhere.` };
    if (ids.length) return { error: `ManagedIdentityCredential authentication failed: ${app.name} has no system-assigned identity, and with only user-assigned ones the credential must be told which: set AZURE_CLIENT_ID (or ManagedIdentityClientId) to ${ids[0].label.replace(' (user-assigned)', '')}'s client ID.` };
    return { error: 'DefaultAzureCredential failed to retrieve a token from the included credentials. ManagedIdentityCredential authentication unavailable: no managed identity is enabled on this app. (EnvironmentCredential, WorkloadIdentityCredential and the developer credentials found nothing either.)' };
  }
  return { principal: null, how: '' };
}

function callTarget(m, app, w, target) {
  const lines = [];
  const net = network(m, app, target);
  lines.push(...net.lines);
  if (!net.ok) return { ok: false, code: net.code, lines, why: net.why, layer: 'network' };
  const n = need(target, w);
  // ---- shared secrets
  if (w.auth === 'password') {
    if (target.entraOnly) return { ok: false, code: 500, lines, layer: 'auth', why: `Login failed for user 'shopadmin' (error 18456): Microsoft Entra-only authentication is enabled on the server, so SQL logins are refused.` };
    lines.push('Auth: a SQL login and password from the connection string. It works, and the password now lives in app settings, deployment logs and every developer laptop that copied it.');
    return { ok: true, code: 200, lines, secret: true };
  }
  if (w.auth === 'key') {
    if (!target.sharedKey) return { ok: false, code: 403, lines, layer: 'auth', why: `403 Ã‚Â· KeyBasedAuthenticationNotPermitted: "Key based authentication is not permitted on this storage account." (allowSharedKeyAccess is false, so the account key and every SAS signed with it are refused.)` };
    lines.push('Auth: the account key from the connection string. It is a master key: full access to every container, and SAS tokens signed with it cannot be revoked except by rotating the key.');
    return { ok: true, code: 200, lines, secret: true };
  }
  // ---- tokens
  const cred = credential(m, app, w);
  if (cred.error) {
    const ref = w.auth === 'reference';
    return { ok: false, code: 500, lines, layer: 'identity', why: ref ? cred.error : `${cred.error} The app catches nothing and answers 500.` };
  }
  lines.push(`Auth: ${cred.how}`);
  const who = cred.principal === 'sp-legacy' ? 'sp-shop-legacy' : principalName(m, cred.principal);
  if (target.kind === 'sql') {
    const u = (target.users || []).find(x => x.principal === cred.principal);
    if (!u) return { ok: false, code: 500, lines, layer: 'authz', why: `Login failed for user '<token-identified principal>' (error 18456). The token is valid, but the database has no user for ${who}: run CREATE USER [${who}] FROM EXTERNAL PROVIDER; and give it roles. Azure RBAC roles do not reach inside the database.` };
    const okRole = u.role === 'owner' || u.role === 'readwrite' || (u.role === 'read' && n === 'read');
    if (!okRole) return { ok: false, code: 500, lines, layer: 'authz', why: `The INSERT was denied (error 229: "The INSERT permission was denied on the object 'Orders'"). ${who} is only in db_datareader; writing needs db_datawriter too.` };
    lines.push(`Authorization: database user [${who}] in ${SQL_ROLES[u.role]}.`);
    return { ok: true, code: 200, lines };
  }
  if (target.kind === 'keyvault' && !target.rbac) {
    if (!(target.policies || []).includes(cred.principal)) {
      return { ok: false, code: 403, lines, layer: 'authz', why: `${w.auth === 'reference' ? 'Key Vault reference status: AccessToKeyVaultDenied. ' : ''}403 Forbidden: "The user, group or application '${who}' does not have secrets get permission on key vault '${target.name};location=westeurope'." The vault uses access policies, so role assignments are ignored here.` };
    }
    lines.push(`Authorization: an access policy on ${target.name} gives ${who} secret Get. (With access policies, anyone who is Contributor on the vault can add a policy for themselves: the reason RBAC is the recommended model.)`);
    return { ok: true, code: 200, lines };
  }
  const roles = assignmentsFor(m, target, cred.principal);
  const grants = roles.find(r => (ROLES[r.role]?.data || []).includes(n));
  if (!grants) {
    const control = roles.filter(r => ROLES[r.role]?.control);
    const action = target.kind === 'keyvault' ? 'Microsoft.KeyVault/vaults/secrets/getSecret/action' : n === 'blob/write' ? 'Microsoft.Storage/storageAccounts/blobServices/containers/blobs/write' : 'Microsoft.Storage/storageAccounts/blobServices/containers/blobs/read';
    const base = target.kind === 'keyvault'
      ? `403 Forbidden Ã‚Â· ForbiddenByRbac: "Caller is not authorized to perform action on resource." Caller: ${who}. Action: '${action}'. Assignment: (not found).`
      : `403 Ã‚Â· AuthorizationPermissionMismatch: "This request is not authorized to perform this operation using this permission." (${who} needs the data action ${action}.)`;
    const note = control.length
      ? ` ${who} has ${control.map(r => `${r.role} on ${scopeLabel(m, r.scope)}`).join(', ')}: that is a control-plane role. It can manage ${target.name} (and change its settings), but it has no DataActions, so it cannot read what is inside.`
      : roles.length ? ` ${who} has ${roles.map(r => r.role).join(', ')}, which does not include that action.` : '';
    const ref = w.auth === 'reference' ? 'Key Vault reference status: AccessToKeyVaultDenied. ' : '';
    return { ok: false, code: target.kind === 'keyvault' && w.auth !== 'reference' ? 500 : 403, lines, layer: 'authz', why: ref + base + note };
  }
  lines.push(`Authorization: ${grants.role} on ${scopeLabel(m, grants.scope)} allows ${n}.`);
  return { ok: true, code: 200, lines, secret: w.auth === 'clientsecret' };
}

// ---------------------------------------------------------------- requests and probes

function serveApp(m, app, origin) {
  const lines = [];
  // App Service access restrictions (the Networking blade): allow-all, the AzureFrontDoor.Backend service tag, or
  // the tag plus a check of the X-Azure-FDID header against this profile's Front Door ID.
  const ourFd = m.blocks.some(b => b.kind === 'frontdoor' && outs(m, b).some(t => t.id === app.id));
  if (origin === 'internet' && app.access !== 'all') {
    return { code: 403, lines, why: `Error 403 - Forbidden: "The web app you have attempted to reach has blocked your access." The access restriction allows only the AzureFrontDoor.Backend service tag, and this caller came straight from the internet to ${host(app)}.` };
  }
  if (origin === 'otherfd' && app.access === 'tag+fdid') {
    return { code: 403, lines, why: `Error 403 - Forbidden. The request came from a Front Door address (service tag AzureFrontDoor.Backend), but its X-Azure-FDID header is another profile's ID, and the rule only allows your profile's ID.` };
  }
  if (origin === 'frontdoor' && app.access === 'tag+fdid' && !ourFd) {
    return { code: 403, lines, why: 'Error 403 - Forbidden. The rule checks X-Azure-FDID for a Front Door profile that is not wired to this app.' };
  }
  if (origin === 'otherfd') lines.push(app.access === 'tag' ? 'Access restriction: AzureFrontDoor.Backend matches. That tag covers every Front Door profile of every customer, so somebody else\'s Front Door gets in too.' : 'Access restriction: allow all.');
  for (const w of m.wires.filter(x => x.from === app.id)) {
    const t = byId(m, w.to);
    if (!t || !DATA.includes(t.kind)) continue;
    const r = callTarget(m, app, w, t);
    lines.push(`Ã¢â€ â€™ ${t.name}:`, ...r.lines.map(l => '   ' + l));
    if (!r.ok) {
      lines.push('   Ã¢Å“â€” ' + r.why);
      return { code: 500, lines, failedAt: t.id, layer: r.layer, why: `${app.name} answered 500 because its call to ${t.name} failed. ${r.why}`, deps: [{ id: t.id, ok: false }] };
    }
  }
  return { code: 200, lines, why: `${app.name} served the request: every call it makes succeeded.` };
}

function entry(m, user) {
  const first = outs(m, user)[0];
  const trace = [];
  if (!first) return { label: `${user.name} Ã¢â€ â€™ (nothing)`, code: 0, why: `${user.name} is not wired to anything: drag its port onto Front Door or the app.`, lines: [], trace };
  trace.push({ from: user.id, to: first.id });
  let app = first, origin = 'internet';
  const pre = [];
  if (first.kind === 'frontdoor') {
    const next = outs(m, first)[0];
    if (!next) return { label: `${user.name} Ã¢â€ â€™ ${first.name}`, code: 502, why: `${first.name} has no origin wired, so it has nowhere to send the request (Front Door answers with an error page).`, lines: [], trace };
    pre.push(`${first.name}: TLS terminated at the edge${first.waf ? ', the WAF policy inspected the request' : ''}, forwarded to the origin ${host(next)} with X-Azure-FDID set to this profile's ID.`);
    trace.push({ from: first.id, to: next.id });
    app = next; origin = 'frontdoor';
  }
  const r = serveApp(m, app, origin);
  for (const w of m.wires.filter(x => x.from === app.id)) {
    const t = byId(m, w.to);
    if (!t || !DATA.includes(t.kind)) continue;
    const pe = m.blocks.find(b => b.kind === 'pe' && outs(m, b).some(x => x.id === t.id));
    const path = r.failedAt && r.failedAt !== t.id ? null : (pe && app.vnet ? [{ from: app.id, to: pe.id }, { from: pe.id, to: t.id }] : [{ from: app.id, to: t.id }]);
    if (path && r.code !== 403) trace.push(...path);
    if (r.failedAt === t.id) break;
  }
  return { label: `${user.name} Ã¢â€ â€™ ${first.kind === 'frontdoor' ? first.name + ' Ã¢â€ â€™ ' : ''}${app.name}`, code: r.code, why: r.why, lines: [...pre, ...r.lines], trace, app: app.id, kind: 'customer' };
}

function probe(m, p) {
  const [type, id] = p.split(':');
  const apps = id ? [byId(m, id)].filter(Boolean) : ofKind(m, ...COMPUTE);
  const out = [];
  if (type === 'direct' || type === 'otherfd') {
    for (const app of apps) {
      const r = serveApp(m, app, type === 'otherfd' ? 'otherfd' : 'internet');
      out.push({ label: type === 'direct' ? `Someone on the internet Ã¢â€ â€™ https://${host(app)} (skipping Front Door)` : `Somebody else's Front Door profile Ã¢â€ â€™ ${host(app)}`,
        code: r.code, why: r.code === 403 ? r.why : `${host(app)} answered ${r.code}: ${type === 'direct' ? 'the app is reachable without Front Door, so its WAF and rules can be bypassed.' : 'the service tag alone lets in every Front Door, not only yours.'}`,
        lines: r.lines, trace: [], probe: type, target: app.id, blocked: r.code === 403 });
    }
  }
  if (type === 'public') {
    for (const t of (id ? [byId(m, id)] : ofKind(m, ...DATA)).filter(Boolean)) {
      const blocked = !t.publicAccess;
      out.push({ label: `A laptop on the internet Ã¢â€ â€™ ${host(t)}`, code: blocked ? 403 : 401,
        why: blocked ? `${host(t)} refused the connection: public network access is disabled. Only the private endpoint can reach it.` : `${host(t)} answered 401: it is reachable from anywhere on the internet, and only authentication stands in the way (a leaked key or password is enough).`,
        lines: [`DNS (public): ${host(t)} Ã¢â€ â€™ ${SERVICE[t.kind].ip}`], trace: [], probe: 'public', target: t.id, blocked });
    }
  }
  if (type === 'sqli') {
    for (const fd of ofKind(m, 'frontdoor')) {
      out.push({ label: `GET /products?id=1' OR '1'='1 through ${fd.name}`, code: fd.waf ? 403 : 200,
        why: fd.waf ? `The WAF policy (Microsoft default rule set, prevention mode) matched a SQL injection rule and answered 403 at the edge; the app never saw it.` : 'Front Door forwarded it: without a WAF policy in prevention mode, injection attempts reach the app.',
        lines: [], trace: [], probe: 'sqli', target: fd.id, blocked: !!fd.waf });
    }
  }
  return out;
}

/** Deployment errors Azure Resource Manager would refuse the template with. */
export function validate(m) {
  const errors = [];
  for (const b of m.blocks) {
    if (b.kind === 'pe' && !outs(m, b).length) errors.push(`${b.name}: a private endpoint needs a resource (privateLinkServiceId). Wire it to a vault, a database or a storage account.`);
    if (COMPUTE.includes(b.kind) && b.kvRefIdentity && !ins(m, b).some(u => u.id === b.kvRefIdentity)) errors.push(`${b.name}: keyVaultReferenceIdentity names an identity that is not attached to the app.`);
  }
  for (const r of m.roles || []) if (!ROLES[r.role]) errors.push(`Unknown role "${r.role}".`);
  return errors;
}

/** Runs the customers' requests and the scenario's probes. scenario: { probes: ['direct', 'public:kv1', ...] } */
export function run(m, scenario = {}) {
  const errors = validate(m);
  if (errors.length) return { error: errors.join(' '), results: [] };
  const results = ofKind(m, 'user').map(u => entry(m, u));
  for (const p of scenario.probes || []) results.push(...probe(m, p));
  return { results };
}

// ---------------------------------------------------------------- judging

/** The board's size, for stars: blocks, wires, role assignments, database users and access policies. */
export function refCost(m) {
  return m.blocks.length + m.wires.length + (m.roles || []).length
    + ofKind(m, 'sql').reduce((n, s) => n + (s.users || []).length, 0) + ofKind(m, 'keyvault').reduce((n, k) => n + (k.policies || []).length, 0);
}

/** Every call an app makes with its identity, and the principal it uses (null when it cannot get a token). */
export function identityCalls(m) {
  const list = [];
  for (const w of m.wires) {
    const app = byId(m, w.from), t = byId(m, w.to);
    if (!app || !t || !COMPUTE.includes(app.kind) || !DATA.includes(t.kind)) continue;
    if (w.auth !== 'identity' && w.auth !== 'reference') continue;
    list.push({ app, target: t, wire: w, principal: credential(m, app, w).principal || null, need: need(t, w) });
  }
  return list;
}

export const G = {
  served: () => (m, R) => {
    const c = R.results.filter(r => r.kind === 'customer');
    const bad = c.find(r => r.code !== 200);
    return { label: 'Customers get 200 OK', ok: c.length > 0 && !bad, why: bad ? bad.why : 'Wire the customers to the app.' };
  },
  noSecrets: () => m => {
    const w = m.wires.find(x => SECRET_AUTHS.includes(x.auth));
    return { label: 'No keys, passwords or client secrets in config', ok: !w, why: w ? `${byId(m, w.from)?.name} Ã¢â€ â€™ ${byId(m, w.to)?.name} still authenticates with ${AUTHS[byId(m, w.to)?.kind]?.find(a => a[0] === w.auth)?.[1] || w.auth}. Use its managed identity.` : '' };
  },
  leastPrivilege: () => m => {
    const calls = identityCalls(m);
    for (const r of m.roles || []) {
      const who = principalName(m, r.principal);
      if (who === 'Identity not found') return { label: 'Least privilege', ok: false, why: `A role assignment points at an identity that no longer exists ("Identity not found" in the portal). Remove it.` };
      if (r.scope === 'rg' || r.scope === 'sub') return { label: 'Least privilege', ok: false, why: `${who} has ${r.role} on ${scopeLabel(m, r.scope)}: that reaches every resource there. Assign at the resource itself.` };
      if (ROLES[r.role]?.control) return { label: 'Least privilege', ok: false, why: `${who} has ${r.role} on ${scopeLabel(m, r.scope)}. An app needs data access, not the right to reconfigure (or delete) the resource.` };
      const uses = calls.filter(c => c.principal === r.principal && c.target.id === r.scope);
      if (!uses.length) return { label: 'Least privilege', ok: false, why: `${who} has ${r.role} on ${scopeLabel(m, r.scope)} but makes no call there. Unused access is still access: remove it.` };
      const want = uses.map(c => LEAST[c.need]).filter(Boolean);
      if (want.length && !want.includes(r.role)) return { label: 'Least privilege', ok: false, why: `${who} has ${r.role} on ${scopeLabel(m, r.scope)}, but ${want[0]} is enough for what it does.` };
    }
    for (const s of ofKind(m, 'sql')) for (const u of s.users || []) {
      const uses = calls.filter(c => c.principal === u.principal && c.target.id === s.id);
      if (!uses.length) return { label: 'Least privilege', ok: false, why: `${principalName(m, u.principal)} is a user in ${s.name} but does not call it. Drop the user.` };
      if (u.role === 'owner') return { label: 'Least privilege', ok: false, why: `${principalName(m, u.principal)} is db_owner in ${s.name}: it could drop tables and change permissions. db_datareader + db_datawriter is enough for an app.` };
    }
    return { label: 'Least privilege', ok: true, why: '' };
  },
  private: ids => m => {
    for (const id of ids) {
      const t = byId(m, id);
      if (!t) return { label: 'Data services are private', ok: false, why: `The ${id} resource is missing.` };
      if (t.publicAccess) return { label: 'Data services are private', ok: false, why: `${t.name} still has public network access enabled: anyone on the internet can reach its endpoint.` };
    }
    return { label: 'Data services are private', ok: true, why: '' };
  },
  onlyFrontDoor: () => (m, R) => {
    const leak = R.results.find(r => (r.probe === 'direct' || r.probe === 'otherfd') && !r.blocked);
    return { label: 'The app only answers your Front Door', ok: !leak, why: leak ? leak.why : '' };
  },
  waf: () => (m, R) => {
    const leak = R.results.find(r => r.probe === 'sqli' && !r.blocked);
    return { label: 'The WAF blocks attacks at the edge', ok: !leak, why: leak ? leak.why : '' };
  },
  entraOnly: id => m => {
    const s = byId(m, id);
    return { label: 'SQL accepts Microsoft Entra sign-ins only', ok: !!s?.entraOnly, why: 'Turn on Microsoft Entra-only authentication, so no SQL login (and no password) works at all.' };
  },
  noSharedKey: id => m => {
    const s = byId(m, id);
    return { label: 'Shared key access is off', ok: s && !s.sharedKey, why: `Set allowSharedKeyAccess to false on ${s?.name}: then a leaked key or SAS signed with it is useless.` };
  },
  rbacVault: id => m => {
    const k = byId(m, id);
    return { label: 'The vault uses Azure RBAC', ok: !!k?.rbac, why: `${k?.name} uses access policies. Switch the permission model to Azure RBAC (enableRbacAuthorization: true) and grant a role instead.` };
  },
  oneIdentity: () => m => {
    const ra = m.roles || [];
    const okUser = ra.length === 1 && byId(m, ra[0].principal)?.kind === 'uami';
    return { label: 'One user-assigned identity, one role assignment', ok: okUser && ofKind(m, ...COMPUTE).every(a => !a.system),
      why: okUser ? 'Turn off the system-assigned identities you no longer use.' : 'Both apps should share one user-assigned identity, granted once, before either app exists.' };
  },
};

export function judge(m, c) {
  const R = run(m, c.scenario);
  if (R.error) return { ok: false, stars: 0, cost: refCost(m), goals: [{ label: 'The template deploys', ok: false, why: R.error }], why: R.error, run: R };
  const goals = c.goals.map(g => g(m, R));
  const ok = goals.every(g => g.ok);
  const cost = refCost(m);
  const stars = !ok ? 0 : cost <= c.par ? 3 : cost <= c.par + 2 ? 2 : 1;
  const first = goals.find(g => !g.ok);
  return { ok, stars, cost, goals, why: first ? `${first.label}: ${first.why}` : '', run: R };
}

// ---------------------------------------------------------------- the challenges

const X = { user: 40, fd: 300, app: 580, pe: 880, data: 1160 };
const users = () => block('user', 'users', 'Customers', X.user, 160);
const fd = () => block('frontdoor', 'afd', 'afd-shop', X.fd, 160);
const web = (s = {}) => block('web', 'web', 'app-shop-api', X.app, 160, s);
const kv = (s = {}) => block('keyvault', 'kv', 'kv-shop-prod', X.data, 40, s);
const sql = (s = {}) => block('sql', 'sql', 'sql-shop-prod', X.data, 240, s);
const st = (s = {}) => block('storage', 'st', 'stshopprod', X.data, 440, s);
const role = (principal, r, scope) => ({ id: `RA-${principal}-${scope}-${ROLES[r]?.id?.slice(0, 8) || r}`, principal, role: r, scope });
const clone = m => structuredClone(m);

export const CHALLENGES = [
  { id: 'sandbox', title: 'Sandbox', xp: 0, par: 0, goals: [], scenario: { probes: ['direct', 'public'] },
    brief: 'A free board: an app with a vault, a database and a storage account. Add identities, roles, private endpoints and DNS zones, and send requests to see what Azure would answer.',
    setup: () => ({ blocks: [users(), web({ system: true }), kv(), sql(), st()], wires: [wire('users', 'web'), wire('web', 'kv', { auth: 'identity' }), wire('web', 'sql', { auth: 'identity', access: 'readwrite' }), wire('web', 'st', { auth: 'identity', access: 'read' })], roles: [] }) },

  { id: 'mi-vault', title: 'Read a secret with a managed identity', xp: 40, par: 6,
    brief: '`app-shop-api` reads the payment provider\'s API key from `kv-shop-prod` with `SecretClient` and `DefaultAzureCredential`, and every request fails with 500. **Give the app an identity and exactly the access it needs.** Send a request first and read the error.',
    scenario: {}, goals: [G.served(), G.noSecrets(), G.leastPrivilege()],
    setup: () => ({ blocks: [users(), web(), kv()], wires: [wire('users', 'web'), wire('web', 'kv', { auth: 'identity' })], roles: [] }),
    solve: m => { m = clone(m); byId(m, 'web').system = true; m.roles.push(role('web', 'Key Vault Secrets User', 'kv')); return m; } },

  { id: 'contributor-trap', title: 'Contributor is not enough', xp: 40, par: 6,
    brief: 'A colleague "fixed" the vault access by giving `app-shop-api` **Contributor on the resource group**. The app still gets 403, and now it can delete the database. **Make it work with least privilege.**',
    scenario: {}, goals: [G.served(), G.leastPrivilege()],
    setup: () => ({ blocks: [users(), web({ system: true }), kv()], wires: [wire('users', 'web'), wire('web', 'kv', { auth: 'identity' })], roles: [role('web', 'Contributor', 'rg')] }),
    solve: m => { m = clone(m); m.roles = [role('web', 'Key Vault Secrets User', 'kv')]; return m; } },

  { id: 'kv-reference', title: 'A Key Vault reference with a user-assigned identity', xp: 50, par: 8,
    brief: 'The app setting `PaymentsApiKey` is a **Key Vault reference** (`@Microsoft.KeyVault(SecretUri=...)`). The platform team gave the app a user-assigned identity `id-shop-api` with the right role, and removed the system-assigned one. The Environment variables blade shows the reference in red, and the app uses the literal text as its key. **Make the reference resolve.**',
    scenario: {}, goals: [G.served(), G.leastPrivilege()],
    setup: () => ({ blocks: [users(), web(), block('uami', 'id', 'id-shop-api', X.app, 340), kv()],
      wires: [wire('users', 'web'), wire('id', 'web'), wire('web', 'kv', { auth: 'reference' })], roles: [role('id', 'Key Vault Secrets User', 'kv')] }),
    solve: m => { m = clone(m); byId(m, 'web').kvRefIdentity = 'id'; return m; } },

  { id: 'storage-nokeys', title: 'Storage without account keys', xp: 50, par: 6,
    brief: 'The app uploads invoices to `stshopprod` with a connection string that contains the **account key**. Security wants shared key access **turned off** for the account. Do that, and keep the uploads working.',
    scenario: {}, goals: [G.served(), G.noSharedKey('st'), G.noSecrets(), G.leastPrivilege()],
    setup: () => ({ blocks: [users(), web({ system: true }), st()], wires: [wire('users', 'web'), wire('web', 'st', { auth: 'key', access: 'write' })], roles: [] }),
    solve: m => { m = clone(m); byId(m, 'st').sharedKey = false; m.wires.find(w => w.to === 'st').auth = 'identity'; m.roles.push(role('web', 'Storage Blob Data Contributor', 'st')); return m; } },

  { id: 'sql-entra', title: 'SQL without passwords', xp: 50, par: 6,
    brief: 'The app connects to `sql-shop-prod` as the SQL login `shopadmin`, with the password in the connection string. **Switch the server to Microsoft Entra-only authentication** and let the app sign in as itself, with only the database rights it needs (it reads and writes orders).',
    scenario: {}, goals: [G.served(), G.entraOnly('sql'), G.noSecrets(), G.leastPrivilege()],
    setup: () => ({ blocks: [users(), web({ system: true }), sql()], wires: [wire('users', 'web'), wire('web', 'sql', { auth: 'password', access: 'readwrite' })], roles: [] }),
    solve: m => { m = clone(m); const s = byId(m, 'sql'); s.entraOnly = true; s.users = [{ principal: 'web', role: 'readwrite' }]; m.wires.find(w => w.to === 'sql').auth = 'identity'; return m; } },

  { id: 'sql-private', title: 'Put SQL behind a private endpoint', xp: 60, par: 9,
    brief: 'Audit finding: `sql-shop-prod` accepts connections from the whole internet. **Turn off public network access** and give the app a private path: VNet integration, a private endpoint and the private DNS zone. Watch the DNS answers change.',
    scenario: { probes: ['public:sql'] }, goals: [G.served(), G.private(['sql'])],
    setup: () => ({ blocks: [users(), web({ system: true }), sql({ entraOnly: true, users: [{ principal: 'web', role: 'readwrite' }] })],
      wires: [wire('users', 'web'), wire('web', 'sql', { auth: 'identity', access: 'readwrite' })], roles: [] }),
    solve: m => {
      m = clone(m); byId(m, 'sql').publicAccess = false; byId(m, 'web').vnet = true;
      m.blocks.push(block('pe', 'pe-sql', 'pe-sql-shop', X.pe, 240), block('dns', 'dns-sql', 'privatelink.database.windows.net', X.pe, 400, { zone: 'privatelink.database.windows.net' }));
      m.wires.push(wire('pe-sql', 'sql'));
      return m;
    } },

  { id: 'dns-trap', title: 'The private endpoint that resolves to a public IP', xp: 60, par: 9,
    brief: 'The vault has public access disabled, a private endpoint, and the app is VNet-integrated. Still: **403 ForbiddenByConnection**. Somebody created the private DNS zone by hand. Send a request, read the DNS line, and fix it.',
    scenario: { probes: ['public:kv'] }, goals: [G.served(), G.private(['kv'])],
    setup: () => ({ blocks: [users(), web({ system: true, vnet: true }), kv({ publicAccess: false }), block('pe', 'pe-kv', 'pe-kv-shop', X.pe, 40),
      block('dns', 'dns-kv', 'privatelink.vault.azure.net', X.pe, 200, { zone: 'privatelink.vault.azure.net' })],
      wires: [wire('users', 'web'), wire('web', 'kv', { auth: 'identity' }), wire('pe-kv', 'kv')], roles: [role('web', 'Key Vault Secrets User', 'kv')] }),
    solve: m => { m = clone(m); const z = byId(m, 'dns-kv'); z.zone = 'privatelink.vaultcore.azure.net'; z.name = 'privatelink.vaultcore.azure.net'; return m; } },

  { id: 'frontdoor-only', title: 'Only through Front Door', xp: 50, par: 5,
    brief: 'Customers come in through `afd-shop` (WAF, caching, TLS). But `app-shop-api.azurewebsites.net` still answers anyone who calls it directly, and the WAF is off. **Lock the app to your Front Door profile and turn on the WAF.** Two probes test it: a direct call, and a request through somebody else\'s Front Door.',
    scenario: { probes: ['direct', 'otherfd', 'sqli'] }, goals: [G.served(), G.onlyFrontDoor(), G.waf()],
    setup: () => ({ blocks: [users(), fd(), web()], wires: [wire('users', 'afd'), wire('afd', 'web')], roles: [] }),
    solve: m => { m = clone(m); byId(m, 'web').access = 'tag+fdid'; byId(m, 'afd').waf = true; return m; } },

  { id: 'one-identity', title: 'One identity for two apps', xp: 60, par: 11,
    brief: 'The web app and the order worker (a function app) both read `kv-shop-prod`. Today each has a system-assigned identity with its own role assignment, and every new environment needs both apps deployed before the roles can be granted. **Use one user-assigned identity, granted once, for both.** (Point each app\'s `AZURE_CLIENT_ID` at it.)',
    scenario: {}, goals: [G.served(), G.oneIdentity(), G.leastPrivilege()],
    setup: () => ({ blocks: [users(), web({ system: true }), block('func', 'worker', 'func-shop-worker', X.app, 360, { system: true }), kv()],
      wires: [wire('users', 'web'), wire('web', 'kv', { auth: 'identity' }), wire('worker', 'kv', { auth: 'identity' })], roles: [role('web', 'Key Vault Secrets User', 'kv'), role('worker', 'Key Vault Secrets User', 'kv')] }),
    solve: m => {
      m = clone(m);
      m.blocks.push(block('uami', 'id', 'id-shop-apps', X.user + 260, 400));
      m.wires.push(wire('id', 'web'), wire('id', 'worker'));
      for (const a of ['web', 'worker']) { byId(m, a).system = false; byId(m, a).clientId = 'id'; }
      m.roles = [role('id', 'Key Vault Secrets User', 'kv')];
      return m;
    } },

  { id: 'policies-to-rbac', title: 'From access policies to RBAC', xp: 50, par: 6,
    brief: 'An old vault uses **access policies**. A new app identity got the Key Vault Secrets User role, and still gets 403: role assignments do nothing on a vault in the access-policy model. **Move the vault to Azure RBAC** (the default for new vaults since API version 2026-02-01) and remove the old policy.',
    scenario: {}, goals: [G.served(), G.rbacVault('kv'), G.leastPrivilege()],
    setup: () => ({ blocks: [users(), web({ system: true }), kv({ rbac: false, policies: ['sp-legacy'] })], wires: [wire('users', 'web'), wire('web', 'kv', { auth: 'identity' })], roles: [role('web', 'Key Vault Secrets User', 'kv')] }),
    solve: m => { m = clone(m); const k = byId(m, 'kv'); k.rbac = true; k.policies = []; return m; } },

  { id: 'baseline', title: 'Boss: a secure baseline for the shop', xp: 120, par: 23,
    brief: 'The whole shop, as it was clicked together in the portal: keys and passwords in app settings, every data service open to the internet, the app reachable without Front Door, and a Contributor role "to make it work". **Make it production-ready**: managed identity everywhere with least privilege, Entra-only SQL, no shared keys, all three data services private (endpoints and the right DNS zones), only your Front Door in front, WAF on.',
    scenario: { probes: ['direct', 'otherfd', 'public', 'sqli'] },
    goals: [G.served(), G.noSecrets(), G.leastPrivilege(), G.private(['kv', 'sql', 'st']), G.entraOnly('sql'), G.noSharedKey('st'), G.onlyFrontDoor(), G.waf()],
    setup: () => ({ blocks: [users(), fd(), web({ system: true }), kv(), sql(), st()],
      wires: [wire('users', 'afd'), wire('afd', 'web'), wire('web', 'kv', { auth: 'clientsecret' }), wire('web', 'sql', { auth: 'password', access: 'readwrite' }), wire('web', 'st', { auth: 'key', access: 'write' })],
      roles: [role('web', 'Contributor', 'rg')] }),
    solve: m => {
      m = clone(m);
      Object.assign(byId(m, 'web'), { vnet: true, access: 'tag+fdid' });
      byId(m, 'afd').waf = true;
      Object.assign(byId(m, 'kv'), { publicAccess: false });
      Object.assign(byId(m, 'sql'), { publicAccess: false, entraOnly: true, users: [{ principal: 'web', role: 'readwrite' }] });
      Object.assign(byId(m, 'st'), { publicAccess: false, sharedKey: false });
      for (const w of m.wires) if (w.auth) w.auth = 'identity';
      m.roles = [role('web', 'Key Vault Secrets User', 'kv'), role('web', 'Storage Blob Data Contributor', 'st')];
      const pes = [['kv', 'keyvault', 40], ['sql', 'sql', 240], ['st', 'storage', 440]];
      for (const [id, kind, y] of pes) {
        m.blocks.push(block('pe', `pe-${id}`, `pe-${id}-shop`, X.pe, y), block('dns', `dns-${id}`, SERVICE[kind].zone, X.pe + 140, y + 90, { zone: SERVICE[kind].zone }));
        m.wires.push(wire(`pe-${id}`, id));
      }
      return m;
    } },
];

// ---------------------------------------------------------------- Bicep

const sym = b => b.id.replace(/[^A-Za-z0-9]/g, '_');
const q = s => `'${String(s).replace(/'/g, "\\'")}'`;

/** The model as a Bicep file (resource types and API versions as deployed today). */
export function toBicep(m) {
  const L = [];
  const apps = ofKind(m, ...COMPUTE), pes = ofKind(m, 'pe'), zones = ofKind(m, 'dns');
  const needVnet = apps.some(a => a.vnet) || pes.length;
  L.push('// Generated from the board. Deploy: az deployment group create -g rg-shop-prod -f main.bicep', 'param location string = resourceGroup().location');
  if (ofKind(m, 'sql').some(s => s.entraOnly)) L.push("@description('Object id of the Entra group that administers SQL')",'param sqlAdminGroupObjectId string');
  if (ofKind(m, 'sql').some(s => !s.entraOnly)) L.push('@secure()', 'param sqlAdminPassword string');
  L.push('');
  for (const u of ofKind(m, 'uami')) L.push(`resource ${sym(u)} 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {`, `  name: ${q(u.name)}`, '  location: location', '}', '');
  if (needVnet) {
    L.push(`resource vnet 'Microsoft.Network/virtualNetworks@2024-05-01' = {`, `  name: 'vnet-shop'`, '  location: location', '  properties: {',
      `    addressSpace: { addressPrefixes: [ '10.20.0.0/16' ] }`, '    subnets: [',
      `      { name: 'snet-app', properties: { addressPrefix: '10.20.1.0/24', delegations: [ { name: 'web', properties: { serviceName: 'Microsoft.Web/serverFarms' } } ] } }`,
      `      { name: 'snet-pe', properties: { addressPrefix: '10.20.2.0/24' } }`, '    ]', '  }', '}', '');
  }
  for (const f of ofKind(m, 'frontdoor')) {
    L.push(`resource ${sym(f)} 'Microsoft.Cdn/profiles@2024-02-01' = {`, `  name: ${q(f.name)}`, `  location: 'global'`, `  sku: { name: '${f.waf ? 'Premium_AzureFrontDoor' : 'Standard_AzureFrontDoor'}' }`, '}', '');
    if (f.waf) L.push(`resource ${sym(f)}_waf 'Microsoft.Network/FrontDoorWebApplicationFirewallPolicies@2024-02-01' = {`, `  name: 'wafshop'`, `  location: 'global'`, `  sku: { name: 'Premium_AzureFrontDoor' }`,
      `  properties: {`, `    policySettings: { enabledState: 'Enabled', mode: 'Prevention' }`, `    managedRules: { managedRuleSets: [ { ruleSetType: 'Microsoft_DefaultRuleSet', ruleSetVersion: '2.1', ruleSetAction: 'Block' } ] }`, '  }', '}', '');
  }
  if (apps.length) L.push(`resource plan 'Microsoft.Web/serverfarms@2024-04-01' = {`, `  name: 'asp-shop-prod'`, '  location: location', `  kind: 'linux'`, `  sku: { name: 'P0v3' }`, '  properties: { reserved: true }', '}', '');
  for (const a of apps) {
    const uamis = ins(m, a).filter(b => b.kind === 'uami');
    const type = [a.system && 'SystemAssigned', uamis.length && 'UserAssigned'].filter(Boolean).join(', ') || 'None';
    const myFd = m.blocks.find(b => b.kind === 'frontdoor' && outs(m, b).some(t => t.id === a.id));
    L.push(`resource ${sym(a)} 'Microsoft.Web/sites@2024-04-01' = {`, `  name: ${q(a.name)}`, '  location: location', `  kind: '${a.kind === 'func' ? 'functionapp,linux' : 'app,linux'}'`);
    L.push(`  identity: {`, `    type: '${type}'`);
    if (uamis.length) L.push('    userAssignedIdentities: {', ...uamis.map(u => `      '\${${sym(u)}.id}': {}`), '    }');
    L.push('  }', '  properties: {', '    serverFarmId: plan.id', '    httpsOnly: true');
    if (a.vnet) L.push(`    virtualNetworkSubnetId: resourceId('Microsoft.Network/virtualNetworks/subnets', vnet.name, 'snet-app')`, '    vnetRouteAllEnabled: true');
    if (a.kvRefIdentity && byId(m, a.kvRefIdentity)) L.push(`    keyVaultReferenceIdentity: ${sym(byId(m, a.kvRefIdentity))}.id`);
    L.push('    siteConfig: {', `      linuxFxVersion: 'DOTNETCORE|10.0'`, `      minTlsVersion: '1.2'`, `      ftpsState: 'Disabled'`);
    if (a.access !== 'all') {
      L.push('      ipSecurityRestrictionsDefaultAction: \'Deny\'', '      ipSecurityRestrictions: [', '        {', `          name: 'front-door-only'`, `          tag: 'ServiceTag'`, `          ipAddress: 'AzureFrontDoor.Backend'`, `          action: 'Allow'`, '          priority: 100');
      if (a.access === 'tag+fdid') L.push(`          headers: { 'x-azure-fdid': [ ${myFd ? `${sym(myFd)}.properties.frontDoorId` : `'00000000-0000-0000-0000-000000000000'`} ] }`);
      L.push('        }', '      ]');
    }
    const settings = [];
    if (a.clientId && byId(m, a.clientId)) settings.push(`        { name: 'AZURE_CLIENT_ID', value: ${sym(byId(m, a.clientId))}.properties.clientId }`);
    for (const w of m.wires.filter(x => x.from === a.id)) {
      const t = byId(m, w.to);
      if (!t) continue;
      if (t.kind === 'keyvault') settings.push(w.auth === 'reference' ? `        { name: 'PaymentsApiKey', value: '@Microsoft.KeyVault(SecretUri=\${${sym(t)}.properties.vaultUri}secrets/PaymentsApiKey/)' }`
        : w.auth === 'clientsecret' ? `        { name: 'AZURE_CLIENT_SECRET', value: 'Zx8Q~example-only-not-a-real-secret' }  // a secret in config` : `        { name: 'KeyVault__Uri', value: ${sym(t)}.properties.vaultUri }`);
      if (t.kind === 'sql') settings.push(w.auth === 'password' ? `        { name: 'ConnectionStrings__Shop', value: 'Server=tcp:\${${sym(t)}.properties.fullyQualifiedDomainName};Database=shopdb;User ID=shopadmin;Password=\${sqlAdminPassword};Encrypt=True' }  // a password in config`
        : `        { name: 'ConnectionStrings__Shop', value: 'Server=tcp:\${${sym(t)}.properties.fullyQualifiedDomainName};Database=shopdb;Authentication=Active Directory Default;Encrypt=True' }`);
      if (t.kind === 'storage') settings.push(w.auth === 'key' ? `        { name: 'Storage__ConnectionString', value: 'DefaultEndpointsProtocol=https;AccountName=\${${sym(t)}.name};AccountKey=\${${sym(t)}.listKeys().keys[0].value}' }  // the account key in config`
        : `        { name: 'Storage__BlobUri', value: ${sym(t)}.properties.primaryEndpoints.blob }`);
    }
    if (settings.length) L.push('      appSettings: [', ...settings, '      ]');
    L.push('    }', '  }', '}', '');
  }
  for (const k of ofKind(m, 'keyvault')) {
    L.push(`resource ${sym(k)} 'Microsoft.KeyVault/vaults@2024-11-01' = {`, `  name: ${q(k.name)}`, '  location: location', '  properties: {', '    tenantId: tenant().tenantId', `    sku: { family: 'A', name: 'standard' }`,
      `    enableRbacAuthorization: ${k.rbac}`, `    publicNetworkAccess: '${k.publicAccess ? 'Enabled' : 'Disabled'}'`, '    enableSoftDelete: true', '    enablePurgeProtection: true');
    if (!k.rbac) L.push('    accessPolicies: [', ...(k.policies || []).map(p => `      { tenantId: tenant().tenantId, objectId: '<object id of ${principalName(m, p) === 'Identity not found' ? 'sp-shop-legacy' : principalName(m, p)}>', permissions: { secrets: [ 'get', 'list' ] } }`), '    ]');
    L.push('  }', '}', '');
  }
  for (const s of ofKind(m, 'sql')) {
    L.push(`resource ${sym(s)} 'Microsoft.Sql/servers@2023-08-01' = {`, `  name: ${q(s.name)}`, '  location: location', '  properties: {', `    publicNetworkAccess: '${s.publicAccess ? 'Enabled' : 'Disabled'}'`, `    minimalTlsVersion: '1.2'`);
    if (s.entraOnly) L.push(`    administrators: { administratorType: 'ActiveDirectory', azureADOnlyAuthentication: true, login: 'sql-admins', sid: sqlAdminGroupObjectId, principalType: 'Group', tenantId: tenant().tenantId }`);
    else L.push(`    administratorLogin: 'shopadmin'`, '    administratorLoginPassword: sqlAdminPassword  // @secure() param');
    L.push('  }', '}', '', `resource ${sym(s)}_db 'Microsoft.Sql/servers/databases@2023-08-01' = {`, `  parent: ${sym(s)}`, `  name: 'shopdb'`, '  location: location', `  sku: { name: 'GP_S_Gen5', tier: 'GeneralPurpose', family: 'Gen5', capacity: 2 }`, '}', '');
    if ((s.users || []).length) L.push(`// Inside shopdb (T-SQL, run as an Entra admin; RBAC does not reach inside the database):`,
      ...s.users.map(u => `//   CREATE USER [${principalName(m, u.principal)}] FROM EXTERNAL PROVIDER; ${u.role === 'owner' ? `ALTER ROLE db_owner ADD MEMBER [${principalName(m, u.principal)}];` : `ALTER ROLE db_datareader ADD MEMBER [${principalName(m, u.principal)}];${u.role === 'readwrite' ? ` ALTER ROLE db_datawriter ADD MEMBER [${principalName(m, u.principal)}];` : ''}`}`), '');
  }
  for (const s of ofKind(m, 'storage')) {
    L.push(`resource ${sym(s)} 'Microsoft.Storage/storageAccounts@2024-01-01' = {`, `  name: ${q(s.name)}`, '  location: location', `  kind: 'StorageV2'`, `  sku: { name: 'Standard_ZRS' }`, '  properties: {',
      `    allowBlobPublicAccess: false`, `    allowSharedKeyAccess: ${s.sharedKey}`, `    publicNetworkAccess: '${s.publicAccess ? 'Enabled' : 'Disabled'}'`, `    minimumTlsVersion: 'TLS1_2'`, '  }', '}', '');
  }
  for (const p of pes) {
    const t = outs(m, p)[0];
    if (!t) continue;
    const z = zones.find(x => x.zone === SERVICE[t.kind].zone);
    L.push(`resource ${sym(p)} 'Microsoft.Network/privateEndpoints@2024-05-01' = {`, `  name: ${q(p.name)}`, '  location: location', '  properties: {',
      `    subnet: { id: resourceId('Microsoft.Network/virtualNetworks/subnets', vnet.name, 'snet-pe') }`,
      `    privateLinkServiceConnections: [ { name: ${q(p.name)}, properties: { privateLinkServiceId: ${sym(t)}.id, groupIds: [ '${SERVICE[t.kind].group}' ] } } ]`, '  }', '}', '');
    if (z) L.push(`resource ${sym(p)}_dns 'Microsoft.Network/privateEndpoints/privateDnsZoneGroups@2024-05-01' = {`, `  parent: ${sym(p)}`, `  name: 'default'`,
      `  properties: { privateDnsZoneConfigs: [ { name: '${z.zone.replace(/\./g, '-')}', properties: { privateDnsZoneId: ${sym(z)}.id } } ] }`, '}', '');
  }
  for (const z of zones) {
    // The linter wants cloud-specific host names from environment(), as Azure Verified Modules write them.
    const zname = z.zone === 'privatelink.database.windows.net' ? "'privatelink${environment().suffixes.sqlServerHostname}'"
      : z.zone === 'privatelink.blob.core.windows.net' ? "'privatelink.blob.${environment().suffixes.storage}'" : q(z.zone);
    L.push(`resource ${sym(z)} 'Microsoft.Network/privateDnsZones@2024-06-01' = {`, `  name: ${zname}`, `  location: 'global'`, '}', '');
    if (z.linked && needVnet) L.push(`resource ${sym(z)}_link 'Microsoft.Network/privateDnsZones/virtualNetworkLinks@2024-06-01' = {`, `  parent: ${sym(z)}`, `  name: 'vnet-shop'`, `  location: 'global'`,
      '  properties: { virtualNetwork: { id: vnet.id }, registrationEnabled: false }', '}', '');
  }
  for (const r of m.roles || []) {
    const t = byId(m, r.scope), p = byId(m, r.principal), def = ROLES[r.role];
    if (!def) continue;
    const pid = !p ? `'<Identity not found>'` : p.kind === 'uami' ? `${sym(p)}.properties.principalId` : `${sym(p)}.identity.principalId`;
    const scopeLine = t ? `  scope: ${sym(t)}` : r.scope === 'sub' ? '  // scope: the subscription (deployed from a subscription-scope template)' : '  // scope: the resource group this template deploys to';
    L.push(`resource ${r.id.replace(/[^A-Za-z0-9]/g, '_')} 'Microsoft.Authorization/roleAssignments@2022-04-01' = {`, `  name: guid(${t ? `${sym(t)}.id` : 'resourceGroup().id'}, ${q(r.principal)}, '${def.id}')`, scopeLine,
      '  properties: {', `    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '${def.id}')  // ${r.role}`, `    principalId: ${pid}`, `    principalType: 'ServicePrincipal'`, '  }', '}', '');
  }
  return L.join('\n');
}
