// Checks the Azure builder's simulator (ui/azuresim.js) in plain Node: every graded challenge's setup fails its goals,
// its solution passes with 3 stars and par is the solution's cost, the Bicep renders, two runs agree, and the Azure
// rules behave as the platform does (control-plane roles have no data access, a private endpoint needs the right
// linked zone, the Front Door service tag alone admits every Front Door, shared key off refuses keys, and so on).
// Run: node tests/CodeDojo.Tests/azuresim.test.mjs   (AzureSimTests.cs runs it as part of dotnet test)
const A = await import(new URL('../../ui/azuresim.js', import.meta.url));

const failures = [];
let checks = 0;
const check = (ok, what) => { checks++; if (!ok) failures.push(what); };

const graded = A.CHALLENGES.filter(c => c.xp > 0);
check(graded.length >= 10, `at least 10 graded challenges (found ${graded.length})`);
check(new Set(A.CHALLENGES.map(c => c.id)).size === A.CHALLENGES.length, 'challenge ids are unique');
for (const id of ['mi-vault', 'contributor-trap', 'dns-trap', 'sql-private', 'frontdoor-only', 'baseline']) check(A.CHALLENGES.some(c => c.id === id), `challenge ${id} exists (tracks/azure links to it)`);
for (const c of graded) {
  const before = A.judge(c.setup(), c);
  check(!before.ok, `${c.id}: the setup must fail its goals`);
  check(before.goals.every(g => g.ok || g.why), `${c.id}: every failing goal says why`);
  const sol = c.solve(c.setup());
  const after = A.judge(sol, c);
  check(after.ok, `${c.id}: the solution must pass (${after.goals.filter(g => !g.ok).map(g => `${g.label}: ${g.why}`).join(' | ')})`);
  check(after.stars === 3, `${c.id}: the solution earns 3 stars (got ${after.stars}, cost ${after.cost}, par ${c.par})`);
  check(c.par === A.refCost(sol), `${c.id}: par is the cost of the solution (par ${c.par}, cost ${A.refCost(sol)})`);
  check(JSON.stringify(A.run(sol, c.scenario)) === JSON.stringify(A.run(c.solve(c.setup()), c.scenario)), `${c.id}: two runs are identical`);
  const b = A.toBicep(sol);
  check(/Microsoft\.Web\/sites@/.test(b) || !A.ofKind(sol, 'web', 'func').length, `${c.id}: the Bicep has the app`);
  check(!/undefined|\[object Object\]/.test(b), `${c.id}: the Bicep has no undefined values`);
  for (const r of sol.roles) check(b.includes(A.ROLES[r.role].id), `${c.id}: the Bicep assigns ${r.role}`);
}

// ---- a small world to probe the rules
const world = (s = {}) => ({
  blocks: [A.block('user', 'u', 'Customers'), A.block('web', 'web', 'app-x', 0, 0, { system: true, ...(s.web || {}) }), A.block('keyvault', 'kv', 'kv-x', 0, 0, s.kv || {})],
  wires: [A.wire('u', 'web'), A.wire('web', 'kv', { auth: s.auth || 'identity' })], roles: s.roles || [] });
const first = m => A.run(m).results[0];
const ra = (principal, role, scope) => ({ id: `${principal}-${role}-${scope}`, principal, role, scope });

{
  const r = first(world());
  check(r.code === 500 && /ForbiddenByRbac/.test(r.why), `no role: ForbiddenByRbac (${r.why})`);
  const ok = first(world({ roles: [ra('web', 'Key Vault Secrets User', 'kv')] }));
  check(ok.code === 200, 'Key Vault Secrets User on the vault reads the secret');
  for (const role of ['Owner', 'Contributor', 'Reader', 'Key Vault Reader']) {
    const x = first(world({ roles: [ra('web', role, 'rg')] }));
    check(x.code !== 200, `${role} on the resource group gives no secret values`);
  }
  check(/control-plane/.test(first(world({ roles: [ra('web', 'Contributor', 'rg')] })).why), 'the Contributor failure explains control plane vs data plane');
  check(first(world({ roles: [ra('web', 'Key Vault Secrets User', 'sub')] })).code === 200, 'a subscription-scope assignment is inherited by the vault');
  const noId = first(world({ web: { system: false } }));
  check(/DefaultAzureCredential failed/.test(noId.why), 'no identity: DefaultAzureCredential failed to retrieve a token');
  const pol = first(world({ kv: { rbac: false, policies: [] }, roles: [ra('web', 'Key Vault Secrets User', 'kv')] }));
  check(pol.code !== 200 && /access policies/.test(pol.why), 'roles do nothing on an access-policy vault');
  const pol2 = first(world({ kv: { rbac: false, policies: ['web'] } }));
  check(pol2.code === 200, 'an access policy grants get on an access-policy vault');
}
{
  // user-assigned identity only: DefaultAzureCredential needs AZURE_CLIENT_ID; references need keyVaultReferenceIdentity
  const m = world({ web: { system: false }, roles: [ra('id', 'Key Vault Secrets User', 'kv')] });
  m.blocks.push(A.block('uami', 'id', 'id-x'));
  m.wires.push(A.wire('id', 'web'));
  check(/AZURE_CLIENT_ID/.test(first(m).why), 'only a user-assigned identity: the error says to set AZURE_CLIENT_ID');
  A.byId(m, 'web').clientId = 'id';
  check(first(m).code === 200, 'AZURE_CLIENT_ID picks the user-assigned identity');
  m.wires.find(w => w.to === 'kv').auth = 'reference';
  check(/MSINotEnabled/.test(first(m).why), 'a reference without keyVaultReferenceIdentity: MSINotEnabled');
  A.byId(m, 'web').kvRefIdentity = 'id';
  check(first(m).code === 200, 'keyVaultReferenceIdentity resolves the reference');
}
{
  // private endpoints and DNS
  const m = world({ kv: { publicAccess: false }, web: { vnet: true }, roles: [ra('web', 'Key Vault Secrets User', 'kv')] });
  check(/ForbiddenByConnection/.test(first(m).why), 'public access off and no private endpoint: ForbiddenByConnection');
  m.blocks.push(A.block('pe', 'pe', 'pe-kv'));
  m.wires.push(A.wire('pe', 'kv'));
  check(first(m).code !== 200 && first(m).lines.some(l => /public IP/.test(l)), 'a private endpoint without a zone still resolves to the public IP');
  m.blocks.push(A.block('dns', 'z', 'zone', 0, 0, { zone: 'privatelink.vault.azure.net' }));
  check(first(m).code !== 200 && first(m).lines.some(l => /privatelink\.vaultcore\.azure\.net/.test(l)), 'the wrong zone name is explained');
  A.byId(m, 'z').zone = 'privatelink.vaultcore.azure.net';
  A.byId(m, 'z').linked = false;
  check(first(m).code !== 200 && first(m).lines.some(l => /not linked/.test(l)), 'an unlinked zone is explained');
  A.byId(m, 'z').linked = true;
  check(first(m).code === 200 && first(m).lines.some(l => /10\.20\.2\.4/.test(l)), 'the linked zone resolves to the private IP');
  A.byId(m, 'web').vnet = false;
  check(first(m).code !== 200, 'an app outside the VNet cannot use the private endpoint');
  check(first(m).trace.length >= 1, 'the trace has hops for the animation');
}
{
  // Front Door: the service tag alone admits other profiles; the X-Azure-FDID check does not
  const m = { blocks: [A.block('user', 'u', 'Customers'), A.block('frontdoor', 'fd', 'afd'), A.block('web', 'web', 'app-x', 0, 0, { access: 'tag' })], wires: [A.wire('u', 'fd'), A.wire('fd', 'web')], roles: [] };
  const R = A.run(m, { probes: ['direct', 'otherfd'] }).results;
  check(R[0].code === 200, 'customers through Front Door get 200 with the tag rule');
  check(R.find(r => r.probe === 'direct').blocked, 'the tag rule blocks direct calls');
  check(!R.find(r => r.probe === 'otherfd').blocked, 'the tag rule alone lets somebody else\'s Front Door in');
  A.byId(m, 'web').access = 'tag+fdid';
  const R2 = A.run(m, { probes: ['direct', 'otherfd'] }).results;
  check(R2[0].code === 200 && R2.filter(r => r.probe).every(r => r.blocked), 'tag + X-Azure-FDID admits only your profile');
}
{
  // shared secrets
  const s = { blocks: [A.block('user', 'u', 'C'), A.block('web', 'web', 'app-x', 0, 0, { system: true }), A.block('storage', 'st', 'stx'), A.block('sql', 'sql', 'sqlx')],
    wires: [A.wire('u', 'web'), A.wire('web', 'st', { auth: 'key', access: 'write' }), A.wire('web', 'sql', { auth: 'password', access: 'readwrite' })], roles: [] };
  check(first(s).code === 200, 'keys and passwords work while they are allowed');
  A.byId(s, 'st').sharedKey = false;
  check(/KeyBasedAuthenticationNotPermitted/.test(first(s).why), 'shared key off refuses the account key');
  A.byId(s, 'st').sharedKey = true;
  A.byId(s, 'sql').entraOnly = true;
  check(/Entra-only/.test(first(s).why), 'Entra-only refuses SQL logins');
  s.wires.find(w => w.to === 'sql').auth = 'identity';
  check(/token-identified principal/.test(first(s).why), 'a token without a contained database user: Login failed for <token-identified principal>');
  A.byId(s, 'sql').users = [{ principal: 'web', role: 'read' }];
  check(/INSERT permission/.test(first(s).why), 'db_datareader cannot write');
  A.byId(s, 'sql').users = [{ principal: 'web', role: 'readwrite' }];
  check(first(s).code === 200, 'reader + writer can write');
}
{
  const c = A.CHALLENGES.find(x => x.id === 'mi-vault');
  const m = c.solve(c.setup());
  m.roles.push(ra('web', 'Key Vault Administrator', 'kv'));
  check(!A.judge(m, c).ok, 'an extra, stronger role fails least privilege');
  const sandbox = A.CHALLENGES.find(x => x.xp === 0);
  check(A.run(sandbox.setup(), sandbox.scenario).results.length > 1, 'the sandbox runs');
  check(A.validate({ blocks: [A.block('pe', 'p', 'pe')], wires: [], roles: [] }).length === 1, 'a private endpoint for nothing does not deploy');
}

if (failures.length) {
  console.error(`azuresim: ${failures.length} of ${checks} checks failed:\n - ` + failures.join('\n - '));
  process.exit(1);
}
console.log(`azuresim: all ${checks} checks passed`);
