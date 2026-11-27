// Azure learn-card diagrams ("azviz" on a learn card, tracks/azure): the central picture of a module drawn as real
// equipment and areas, and made to move. Every kind is interactive: click a part, or step through with the buttons.
//   scopes    management group > subscription > resource group > resource; click a scope to put a role assignment
//             there and see everything that inherits it (and what does not: data inside SQL, other subscriptions)
//   zones     a region with three availability zones and its paired region; pick a failure (one datacenter, one zone,
//             the whole region) and a deployment (single instance, zone-redundant, geo pair) and see what survives
//   token     how an app gets a token with a managed identity and what Key Vault checks, one hop at a time
//   dns       the private endpoint lookup inside a VNet, step by step, with the zone linked or not
//   slots     a deployment slot swap: warm-up, the swap, and which settings travel (and which stay, slot-sticky)
//   planes    the control plane (Azure Resource Manager) against the data plane (the service's own endpoint)
// { "type": "learn", ..., "azviz": { "kind": "scopes", "assign": "rg" } }
import { h } from './util.js';
import { deviceSvg } from './devices.js';

const NS = 'http://www.w3.org/2000/svg';
const S = (tag, attrs = {}, ...kids) => {
  const e = document.createElementNS(NS, tag);
  for (const [k, v] of Object.entries(attrs)) if (v != null && v !== false) e.setAttribute(k, v);
  for (const k of kids.flat()) if (k != null && k !== false) e.append(typeof k === 'string' ? document.createTextNode(k) : k);
  return e;
};
const txt = (x, y, s, cls = '', anchor = 'start') => S('text', { x, y, class: cls, 'text-anchor': anchor }, s);
/** A device drawing from devices.js placed inside the diagram. */
function dev(art, x, y, w = 60) {
  const g = S('g', { transform: `translate(${x},${y})` });
  const holder = S('foreignObject', { width: w, height: w * 76 / 120 });
  const div = document.createElement('div');
  div.innerHTML = deviceSvg(art);
  div.style.width = w + 'px';
  holder.append(div);
  g.append(holder);
  return g;
}
const box = (x, y, w, hgt, cls = 'azv-box', rx = 8) => S('rect', { x, y, width: w, height: hgt, rx, class: cls });
const line = (x1, y1, x2, y2, cls = '') => S('path', { d: `M${x1},${y1} L${x2},${y2}`, class: `azv-line ${cls}` });

function frame(title, note) {
  const svg = S('svg', { viewBox: '0 0 760 300', role: 'img', 'aria-label': title });
  const noteEl = h('div.azv-note');
  const tabs = h('div.azv-tabs');
  const el = h('div.azv', h('div.azv-title', title), tabs, svg, noteEl);
  noteEl.innerHTML = note || '';
  return { el, svg, noteEl, tabs };
}
const say = (f, html) => { f.noteEl.innerHTML = html; };
const btn = (label, on, active) => h(`button.btn.ghost.small${active ? '.active' : ''}`, { type: 'button', onclick: on }, label);

// ---------------------------------------------------------------- scopes

function scopes(cfg) {
  const f = frame('Scopes: where a role assignment applies');
  const NODES = [
    { id: 'mg', label: 'Management group', sub: 'mg-contoso-prod', x: 300, y: 14, w: 160 },
    { id: 'sub', label: 'Subscription', sub: 'sub-shop-prod', x: 120, y: 84, w: 160 },
    { id: 'sub2', label: 'Subscription', sub: 'sub-data-prod', x: 480, y: 84, w: 160 },
    { id: 'rg', label: 'Resource group', sub: 'rg-shop-prod', x: 40, y: 160, w: 150 },
    { id: 'rg2', label: 'Resource group', sub: 'rg-shop-shared', x: 220, y: 160, w: 150 },
    { id: 'rg3', label: 'Resource group', sub: 'rg-lake', x: 520, y: 160, w: 150 },
    { id: 'kv', label: 'Key Vault', sub: 'kv-shop-prod', x: 10, y: 236, w: 100, art: 'vault' },
    { id: 'app', label: 'Web app', sub: 'app-shop-api', x: 120, y: 236, w: 100, art: 'appservice' },
    { id: 'sql', label: 'SQL database', sub: 'sql-shop-prod', x: 240, y: 236, w: 110, art: 'database' },
    { id: 'st', label: 'Storage', sub: 'stlake', x: 545, y: 236, w: 100, art: 'blobstore' },
  ];
  const PARENT = { sub: 'mg', sub2: 'mg', rg: 'sub', rg2: 'sub', rg3: 'sub2', kv: 'rg', app: 'rg', sql: 'rg2', st: 'rg3' };
  const under = (id, scope) => { for (let n = id; n; n = PARENT[n]) if (n === scope) return true; return false; };
  let at = cfg.assign || 'rg';
  const draw = () => {
    f.svg.replaceChildren();
    for (const [c, p] of Object.entries(PARENT)) {
      const a = NODES.find(n => n.id === p), b = NODES.find(n => n.id === c);
      f.svg.append(line(a.x + a.w / 2, a.y + 46, b.x + b.w / 2, b.y, under(c, at) ? 'ok' : ''));
    }
    for (const n of NODES) {
      const on = under(n.id, at);
      const g = S('g', { class: 'azv-dev', onclick: null });
      g.addEventListener('click', () => { at = n.id; draw(); note(); });
      g.append(box(n.x, n.y, n.w, 46, on ? (n.id === at ? 'azv-on azv-sel' : 'azv-on') : 'azv-box'),
        txt(n.x + 8, n.y + 18, n.label), txt(n.x + 8, n.y + 34, n.sub, 'azv-m azv-mono'));
      f.svg.append(g);
    }
  };
  const note = () => {
    const n = NODES.find(x => x.id === at);
    const covered = NODES.filter(x => under(x.id, at) && x.art).map(x => x.sub);
    say(f, `<b>Reader on ${n.sub}</b> (${n.label.toLowerCase()}) applies to it and to everything under it: ${covered.length ? covered.map(c => `<code>${c}</code>`).join(', ') : 'no resources'}. ` +
      (at === 'mg' ? 'Assignments this high are for platform teams and policy, never for an app.' : at.startsWith('sub') ? 'A subscription-wide role is rarely what an app needs: it also covers every future resource group.' :
        at.startsWith('rg') ? 'A resource group is a common scope for a team, too broad for an app identity.' : 'A single resource: the scope least privilege asks for.') +
      (at === 'sql' ? ' Even here, an Azure role does not let anyone read a table: database users are created inside the database.' : '') + ' Click another scope.');
  };
  draw(); note();
  return f.el;
}

// ---------------------------------------------------------------- zones

function zones() {
  const f = frame('Regions, availability zones and failure');
  const FAIL = [['none', 'No failure'], ['dc', 'One datacenter'], ['zone', 'Zone 2 down'], ['region', 'Whole region down']];
  const DEPLOY = [['single', 'One instance, no zone (LRS)'], ['zonal', 'Zone-redundant (ZRS, 3 zones)'], ['geo', 'Zone-redundant + paired region (GZRS)']];
  let fail = 'zone', dep = 'single';
  const survive = () => {
    if (fail === 'none') return true;
    if (dep === 'single') return fail === 'dc' ? false : fail === 'zone' ? false : false;
    if (dep === 'zonal') return fail !== 'region';
    return true;
  };
  const draw = () => {
    f.svg.replaceChildren();
    f.svg.append(box(10, 10, 470, 280, 'azv-zone', 14), txt(24, 32, 'West Europe (primary region)'), box(500, 10, 250, 280, 'azv-zone', 14), txt(514, 32, 'North Europe (paired region)'));
    for (let z = 0; z < 3; z++) {
      const x = 24 + z * 152, down = fail === 'region' || (fail === 'zone' && z === 1);
      f.svg.append(box(x, 46, 140, 230, down ? 'azv-bad' : 'azv-box', 10), txt(x + 10, 66, `Availability zone ${z + 1}`), txt(x + 10, 82, 'separate power, cooling, network', 'azv-m'));
      for (let d = 0; d < 2; d++) {
        const dcDown = down || (fail === 'dc' && z === 0 && d === 0);
        f.svg.append(box(x + 10, 92 + d * 88, 120, 78, dcDown ? 'azv-bad' : 'azv-box', 6), txt(x + 16, 106 + d * 88, `datacenter ${z * 2 + d + 1}`, 'azv-m'));
        const has = dep === 'single' ? z === 0 && d === 0 : d === 0;
        if (has) f.svg.append(dev('server', x + 34, 114 + d * 88, 70));
      }
    }
    const pairDown = false;
    f.svg.append(box(514, 46, 222, 230, pairDown ? 'azv-bad' : 'azv-box', 10), txt(524, 66, 'Paired region, 300+ miles away'), txt(524, 82, 'used for geo-replication and staged updates', 'azv-m'));
    if (dep === 'geo') f.svg.append(dev('storagearray', 580, 120, 90), txt(560, 200, 'async replica (RPO > 0)', 'azv-m'));
    const ok = survive();
    f.svg.append(box(300, 262, 170, 24, ok ? 'azv-ok' : 'azv-bad', 6), txt(385, 278, ok ? 'service keeps running' : 'service is down', '', 'middle'));
  };
  const note = () => say(f, {
    single: 'One instance in one datacenter. Any failure that touches that building takes you down. Locally redundant storage (LRS) keeps three copies, but all in one datacenter.',
    zonal: 'Spread across three zones (App Service zone redundancy, ZRS storage, a zone-redundant SQL database). A datacenter or a whole zone can fail and the other two carry on, with no data loss. A regional outage still stops you.',
    geo: 'Zone-redundant in the primary, plus an asynchronous copy in another region. Even a regional disaster leaves a copy, but replication is asynchronous, so the last seconds of writes can be lost (RPO > 0) and failing over is a decision someone has to take and practise.',
  }[dep] + (fail === 'none' ? '' : survive() ? ' <b>Survives this failure.</b>' : ' <b>Down for this failure.</b>'));
  const paint = () => {
    f.tabs.replaceChildren(...FAIL.map(([v, l]) => btn(l, () => { fail = v; paint(); }, v === fail)), h('span', ' '), ...DEPLOY.map(([v, l]) => btn(l, () => { dep = v; paint(); }, v === dep)));
    draw(); note();
  };
  paint();
  return f.el;
}

// ---------------------------------------------------------------- step-through diagrams

function stepper(title, parts, steps) {
  const f = frame(title);
  let i = 0;
  const draw = () => {
    f.svg.replaceChildren();
    const s = steps[i];
    for (const p of parts) {
      const hot = (s.hot || []).includes(p.id), bad = (s.bad || []).includes(p.id);
      if (p.zone) { f.svg.append(box(p.x, p.y, p.w, p.h, 'azv-zone', 12), txt(p.x + 12, p.y + 18, p.label, 'azv-m')); continue; }
      f.svg.append(box(p.x, p.y, p.w, p.h || 92, bad ? 'azv-bad' : hot ? 'azv-on azv-sel' : 'azv-box', 8));
      if (p.art) f.svg.append(dev(p.art, p.x + (p.w - 64) / 2, p.y + 8, 64));
      f.svg.append(txt(p.x + p.w / 2, p.y + (p.h || 92) - 22, p.label, '', 'middle'), txt(p.x + p.w / 2, p.y + (p.h || 92) - 8, p.sub || '', 'azv-m azv-mono', 'middle'));
    }
    for (const [a, b, cls] of s.arrows || []) {
      const A = parts.find(p => p.id === a), B = parts.find(p => p.id === b);
      const ax = A.x + A.w / 2, ay = A.y + (A.h || 92) / 2, bx = B.x + B.w / 2, by = B.y + (B.h || 92) / 2;
      const dx = bx - ax, dy = by - ay, len = Math.hypot(dx, dy) || 1, ux = dx / len, uy = dy / len;
      const sx = ax + ux * 52, sy = ay + uy * 40, ex = bx - ux * 52, ey = by - uy * 40;
      f.svg.append(line(sx, sy, ex, ey, cls || 'ok'), S('circle', { cx: ex, cy: ey, r: 4, class: `azv-${cls === 'bad' ? 'bad' : 'ok'}` }));
    }
    if (s.label) f.svg.append(box(10, 262, 740, 30, 'azv-box', 6), txt(20, 282, s.label, 'azv-mono'));
    say(f, `<b>Step ${i + 1} of ${steps.length}.</b> ${s.note}`);
    f.tabs.replaceChildren(btn('◀ Back', () => { i = Math.max(0, i - 1); draw(); }), btn('Next ▶', () => { i = Math.min(steps.length - 1, i + 1); draw(); }),
      ...steps.map((st, k) => btn(String(k + 1), () => { i = k; draw(); }, k === i)));
  };
  draw();
  return f.el;
}

const TOKEN = () => stepper('A managed identity gets a token, and Key Vault checks it', [
  { id: 'app', label: 'app-shop-api', sub: 'SecretClient', x: 20, y: 40, w: 150, art: 'appservice' },
  { id: 'imds', label: 'Identity endpoint', sub: 'IDENTITY_ENDPOINT', x: 210, y: 40, w: 150, art: 'badge' },
  { id: 'entra', label: 'Microsoft Entra ID', sub: 'login.microsoftonline.com', x: 400, y: 40, w: 160, art: 'cloud' },
  { id: 'kv', label: 'kv-shop-prod', sub: 'vault.azure.net', x: 600, y: 40, w: 150, art: 'vault' },
  { id: 'rbac', label: 'Azure RBAC', sub: 'role assignments', x: 600, y: 160, w: 150, h: 80 },
], [
  { hot: ['app'], note: 'The code asks for a secret: <code>new SecretClient(vaultUri, new DefaultAzureCredential())</code>. There is no secret in config: the credential has to find an identity.', label: 'client.GetSecretAsync("PaymentsApiKey")' },
  { hot: ['app', 'imds'], arrows: [['app', 'imds']], note: 'DefaultAzureCredential tries its chain in order. On App Service, ManagedIdentityCredential finds <code>IDENTITY_ENDPOINT</code> and <code>IDENTITY_HEADER</code>, a local endpoint only this app can call.', label: 'GET $IDENTITY_ENDPOINT?resource=https://vault.azure.net&api-version=2019-08-01' },
  { hot: ['imds', 'entra'], arrows: [['imds', 'entra']], note: 'The platform signs in to Entra ID as the app\'s identity (a service principal the platform manages; you never see its credential) and asks for a token for the vault\'s audience.', label: 'token request for audience https://vault.azure.net' },
  { hot: ['app', 'entra'], arrows: [['entra', 'app']], note: 'A JWT comes back: <code>aud</code> = https://vault.azure.net, <code>oid</code> = the identity\'s object id, valid for about a day. The SDK caches it and refreshes it before it expires.', label: '{ "aud": "https://vault.azure.net", "oid": "1b2c...", "exp": ... }' },
  { hot: ['app', 'kv'], arrows: [['app', 'kv']], note: 'The SDK calls the vault with <code>Authorization: Bearer ...</code>. That proves <i>who</i> is calling (authentication). It does not yet say what they may do.', label: 'GET https://kv-shop-prod.vault.azure.net/secrets/PaymentsApiKey?api-version=7.6' },
  { hot: ['kv', 'rbac'], bad: ['rbac'], arrows: [['kv', 'rbac', 'bad']], note: 'The vault asks Azure RBAC: does this <code>oid</code> have a role with the data action <code>secrets/getSecret/action</code> at the vault or above? No assignment: <b>403 ForbiddenByRbac</b>. The token was fine; the role is missing.', label: '403 Forbidden · ForbiddenByRbac · Assignment: (not found)' },
  { hot: ['kv', 'rbac', 'app'], arrows: [['rbac', 'kv'], ['kv', 'app']], note: 'With <b>Key Vault Secrets User</b> on the vault, the check passes and the secret value comes back. New assignments can take a few minutes to apply: retry before you debug further.', label: '200 OK { "value": "..." }' },
]);

const DNS = () => stepper('A private endpoint lookup inside the VNet', [
  { id: 'vnet', zone: true, label: 'vnet-shop 10.20.0.0/16', x: 10, y: 10, w: 460, h: 244 },
  { id: 'app', label: 'app-shop-api', sub: 'snet-app (VNet integration)', x: 24, y: 40, w: 170, art: 'appservice' },
  { id: 'res', label: 'Azure DNS', sub: '168.63.129.16', x: 24, y: 150, w: 170, art: 'dnsserver' },
  { id: 'pe', label: 'pe-kv-shop', sub: 'snet-pe 10.20.2.4', x: 270, y: 40, w: 180, art: 'privatelink' },
  { id: 'zone', label: 'privatelink.vaultcore.azure.net', sub: 'linked to vnet-shop', x: 250, y: 150, w: 210, art: 'dnsserver' },
  { id: 'pub', label: 'Public DNS', sub: 'kv-shop-prod.vault.azure.net', x: 520, y: 40, w: 220, art: 'cloud' },
  { id: 'kv', label: 'kv-shop-prod', sub: 'public access: Disabled', x: 540, y: 150, w: 180, art: 'vault' },
], [
  { hot: ['app'], note: 'The code uses the normal name <code>kv-shop-prod.vault.azure.net</code>. Never put the private IP or the privatelink name in config: TLS certificates and SDKs expect the public name.', label: 'SecretClient(new Uri("https://kv-shop-prod.vault.azure.net"), credential)' },
  { hot: ['app', 'res'], arrows: [['app', 'res']], note: 'Because the app is VNet-integrated, its lookups go to the VNet\'s resolver, Azure DNS at 168.63.129.16.', label: 'dig kv-shop-prod.vault.azure.net' },
  { hot: ['res', 'pub'], arrows: [['res', 'pub']], note: 'Public DNS answers with a CNAME, added when the private endpoint was approved: the name now points at <code>kv-shop-prod.privatelink.vaultcore.azure.net</code>.', label: 'kv-shop-prod.vault.azure.net. CNAME kv-shop-prod.privatelink.vaultcore.azure.net.' },
  { hot: ['res', 'zone'], arrows: [['res', 'zone']], note: 'Azure DNS now looks for <code>privatelink.vaultcore.azure.net</code> in the private zones <b>linked to this VNet</b>. Linked: it finds the A record the private endpoint registered. Not linked, or a zone with another name: it falls back to the public answer, a public IP, and the vault refuses with 403 ForbiddenByConnection.', label: 'kv-shop-prod.privatelink.vaultcore.azure.net. A 10.20.2.4' },
  { hot: ['app', 'pe', 'kv'], arrows: [['app', 'pe'], ['pe', 'kv']], note: 'The connection goes to 10.20.2.4, the private endpoint\'s network interface, and over the Microsoft backbone to the vault. Public access can stay disabled: nobody on the internet reaches it.', label: 'TCP 10.20.1.5 -> 10.20.2.4:443  (TLS for kv-shop-prod.vault.azure.net)' },
]);

const SLOTS = () => stepper('A deployment slot swap', [
  { id: 'prod', label: 'production slot', sub: 'app-shop-api', x: 30, y: 40, w: 300, h: 200 },
  { id: 'stg', label: 'staging slot', sub: 'app-shop-api-staging', x: 430, y: 40, w: 300, h: 200 },
], [
  { hot: ['stg'], note: 'You deploy v2 to the <b>staging</b> slot. It has its own host name, so you can test it while production keeps serving v1. Slots need the Standard tier or higher and share the plan\'s instances.', label: 'az webapp deploy -g rg-shop-prod -n app-shop-api --slot staging --src-path app.zip' },
  { hot: ['stg'], note: 'Settings come in two kinds. Normal settings <b>travel with the code</b> on a swap. Settings marked <b>deployment slot setting</b> (slot-sticky) stay with the slot: use them for things that belong to the environment, like <code>ASPNETCORE_ENVIRONMENT=Staging</code> or the staging database.', label: 'az webapp config appsettings set ... --slot staging --slot-settings ConnectionStrings__Shop=<staging db>' },
  { hot: ['prod', 'stg'], note: 'On swap, App Service first applies production\'s sticky settings to the staging instances and <b>warms them up</b> (it calls the root path, or <code>applicationInitialization</code> paths, until they answer), so the first user after the swap is not the one who waits.', label: 'az webapp deployment slot swap -g rg-shop-prod -n app-shop-api --slot staging --target-slot production' },
  { hot: ['prod'], note: 'Then the routing flips: production now runs v2, staging holds v1, ready to swap back if something is wrong. <b>The classic break:</b> a setting that should have been sticky (the database connection string) was not, so after the swap production talks to the staging database. Or it was sticky in one slot only.', label: 'Swap completed. Rollback: run the same swap again.' },
]);

const PLANES = () => stepper('Control plane and data plane', [
  { id: 'dev', label: 'You / the pipeline', sub: 'az, Bicep, portal', x: 20, y: 40, w: 170, art: 'laptop' },
  { id: 'arm', label: 'Azure Resource Manager', sub: 'management.azure.com', x: 300, y: 40, w: 180, art: 'gateway' },
  { id: 'kv', label: 'kv-shop-prod', sub: 'the vault resource', x: 580, y: 40, w: 160, art: 'vault' },
  { id: 'app', label: 'app-shop-api', sub: 'SecretClient', x: 20, y: 160, w: 170, art: 'appservice' },
  { id: 'dp', label: 'Vault data plane', sub: 'kv-shop-prod.vault.azure.net', x: 560, y: 160, w: 190, art: 'vault' },
], [
  { hot: ['dev', 'arm', 'kv'], arrows: [['dev', 'arm'], ['arm', 'kv']], note: '<b>Control plane</b>: create, configure, delete resources. Every request goes through Azure Resource Manager (one endpoint, one RBAC check, one activity log). <code>Contributor</code> and <code>Owner</code> live here.', label: 'PUT https://management.azure.com/subscriptions/.../vaults/kv-shop-prod?api-version=2026-02-01' },
  { hot: ['app', 'dp'], arrows: [['app', 'dp']], note: '<b>Data plane</b>: use what is inside: read a secret, upload a blob, query rows. Requests go to the service\'s own endpoint, checked against <b>data actions</b>: <code>Key Vault Secrets User</code>, <code>Storage Blob Data Reader</code>.', label: 'GET https://kv-shop-prod.vault.azure.net/secrets/PaymentsApiKey?api-version=7.6' },
  { hot: ['app', 'dp'], bad: ['dp'], arrows: [['app', 'dp', 'bad']], note: 'That is why <b>Contributor on the vault cannot read a secret</b>: it has actions, no data actions. And why giving an app Contributor is doubly wrong: it still fails, and now the app can delete the vault.', label: '403 ForbiddenByRbac (Contributor has no Microsoft.KeyVault/vaults/secrets/getSecret/action)' },
]);

const KINDS = { scopes, zones, token: TOKEN, dns: DNS, slots: SLOTS, planes: PLANES };
export const AZVIZ_KINDS = Object.keys(KINDS);

export function azViz(cfg) {
  const make = KINDS[cfg?.kind];
  if (!make) return h('div.azv.muted', `Unknown Azure diagram "${cfg?.kind}".`);
  return make(cfg);
}
