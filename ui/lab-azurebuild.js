// Azure builder: put customers, Front Door, App Service and function apps, managed identities, Key Vault, Azure SQL,
// storage, private endpoints and private DNS zones on a board; give identities roles at a scope; turn public access,
// shared keys and Entra-only auth on and off; then send the customers' request and the challenge's probes and read
// every step as Azure would report it (the DNS answer, the network path, the token, the role check, the exact error).
// The Bicep for the board is shown beside it and follows every change. The simulation lives in azuresim.js.
import { h, md, highlight } from './util.js';
import * as game from './game.js';
import { createBoard } from './blocks.js';
import * as A from './azuresim.js';

const LAB = 'azurebuild';
const COLORS = { user: '#5b8def', frontdoor: '#d08a4a', web: '#3d8fd6', func: '#c9a24a', uami: '#9a86d6', keyvault: '#3fb6a8', sql: '#a8957a', storage: '#5aa36f', pe: '#7d8da3', dns: '#8a7fb8' };
const ART = { user: 'users', frontdoor: 'edgepop', web: 'appservice', func: 'funcapp', uami: 'badge', keyvault: 'vault', sql: 'database', storage: 'blobstore', pe: 'privatelink', dns: 'dnsserver' };
const KINDS = Object.fromEntries(Object.entries(A.KINDS).map(([k, v]) => [k, { ...v, color: COLORS[k], width: 220, art: ART[k] }]));
const NAMES = { user: 'Customers', frontdoor: 'afd-shop', web: 'app-shop', func: 'func-shop', uami: 'id-shop', keyvault: 'kv-shop', sql: 'sql-shop', storage: 'stshop', pe: 'pe-shop', dns: 'privatelink.vaultcore.azure.net' };
const fill = (el, ...kids) => el.replaceChildren(...kids.flat(Infinity).filter(k => k != null && k !== false));
const starText = n => 'â˜…'.repeat(n) + 'â˜†'.repeat(3 - n);
const tone = r => (r.probe ? (r.blocked ? 'ok' : 'bad') : r.code === 200 ? 'ok' : r.code === 403 || r.code === 401 ? 'warn' : 'bad');

export function azureBuildLab(container, onXp) {
  const saved = game.state.labs[LAB] ||= { solved: {}, stars: {}, challenge: 'mi-vault', model: null, modelFor: null, view: 'board', bicep: true };
  saved.stars ||= {};
  let challenge = A.CHALLENGES.find(c => c.id === saved.challenge) || A.CHALLENGES[1];
  let model = saved.model && saved.modelFor === challenge.id ? saved.model : challenge.setup();
  model.roles ||= [];
  let wireStates = new Map();
  let sendRun = 0;

  const blk = id => A.byId(model, id);
  const persist = () => { saved.model = model; saved.modelFor = challenge.id; saved.challenge = challenge.id; game.save(); };

  function changed() {
    persist();
    sendRun++;
    wireStates = new Map();
    board.render();
    paintBicep();
    evaluate();
  }

  const wireKind = w => {
    const f = blk(w.from), t = blk(w.to);
    if (f?.kind === 'uami') return 'identity';
    if (f?.kind === 'pe') return 'link';
    if (A.DATA.includes(t?.kind)) return w.auth && w.auth !== 'identity' && w.auth !== 'reference' ? 'secret' : 'token';
    return 'https';
  };

  // ------------------------------------------------------------ the board

  const board = createBoard({
    kinds: KINDS,
    portSide: 'right',
    arrows: true,
    wireKinds: { https: { label: 'HTTPS' }, token: { label: 'Entra token' }, secret: { label: 'key / password' }, identity: { label: 'identity attached' }, link: { label: 'private link' } },
    blocks: () => model.blocks,
    wires: () => model.wires.map(w => ({ id: w.id, kind: wireKind(w), from: { block: w.from, port: 'out' }, to: { block: w.to } })),
    ports: b => (A.TARGETS[b.kind].length ? [{ id: 'out', label: '', on: model.wires.some(w => w.from === b.id), title: `Drag onto ${A.TARGETS[b.kind].map(k => A.KINDS[k].label).join(', ')}` }] : []),
    body: blockBody,
    canConnect: (from, port, to) => A.canWire(model, from, to),
    connect: (from, port, to) => {
      if (!A.connect(model, from.id, to.id)) return `A ${A.KINDS[from.kind].label} cannot connect to a ${A.KINDS[to.kind].label}.`;
      changed();
      return false;
    },
    onDropEmpty: from => {
      const n = model.wires.length;
      model.wires = model.wires.filter(w => w.from !== from.id);
      if (n !== model.wires.length) changed();
      return false;
    },
    palette: Object.keys(A.KINDS).map(kind => ({ kind, add: at => addBlock(kind, at) })),
    howto: 'Drag a resource to move it. Drag its â–¶ port onto another to wire a call, attach an identity or point a private endpoint at a resource; drop it on empty board to unwire. Click to configure (roles live on the target resource). Delete removes.',
    inspector,
    onDelete: sel => {
      if (sel.type === 'wire') model.wires = model.wires.filter(w => w.id !== sel.id);
      else removeBlock(sel.id);
      changed();
    },
    onMove: () => persist(),
    blockClass: b => [(A.DATA.includes(b.kind) && !b.publicAccess) && 'ok'].filter(Boolean).join(' '),
    wireState: w => wireStates.get(w.id) || '',
    wireLabel: w => ({ token: 'token', secret: 'secret!', identity: 'identity', link: 'private link' }[w.kind] || ''),
    zones: () => [
      { id: 'internet', label: 'Internet', tone: 3, members: model.blocks.filter(b => b.kind === 'user').map(b => b.id) },
      { id: 'edge', label: 'Azure edge (global)', tone: 2, members: model.blocks.filter(b => b.kind === 'frontdoor').map(b => b.id) },
      { id: 'app', label: 'vnet-shop Â· snet-app 10.20.1.0/24 (delegated to Microsoft.Web/serverFarms)', tone: 1, members: model.blocks.filter(b => A.COMPUTE.includes(b.kind) && b.vnet).map(b => b.id) },
      { id: 'pe', label: 'vnet-shop Â· snet-pe 10.20.2.0/24', tone: 0, members: model.blocks.filter(b => b.kind === 'pe').map(b => b.id) },
    ],
    form: formView,
    view: saved.view,
    onView: v => { saved.view = v; persist(); },
  });

  function removeBlock(id) {
    model.blocks = model.blocks.filter(b => b.id !== id);
    model.wires = model.wires.filter(w => w.from !== id && w.to !== id);
    model.roles = model.roles.filter(r => r.scope !== id && r.principal !== id);
    for (const b of model.blocks) {
      if (b.clientId === id) b.clientId = '';
      if (b.kvRefIdentity === id) b.kvRefIdentity = '';
      if (b.users) b.users = b.users.filter(u => u.principal !== id);
      if (b.policies) b.policies = b.policies.filter(p => p !== id);
    }
  }

  function addBlock(kind, at) {
    if (kind === 'user' && model.blocks.some(b => b.kind === 'user')) return 'One group of customers is enough.';
    let i = 1;
    while (model.blocks.some(b => b.id === kind + i)) i++;
    const name = kind === 'dns' ? NAMES.dns : i > 1 ? `${NAMES[kind]}-${i}` : NAMES[kind];
    const b = A.block(kind, kind + i, name, at.x, at.y);
    model.blocks.push(b);
    changed();
    return b;
  }

  function blockBody(b) {
    const line = t => h('div.ab-line', t);
    const tags = [];
    let lines = [];
    if (b.kind === 'frontdoor') lines = [line(b.waf ? 'WAF: prevention mode' : 'no WAF policy')];
    if (A.COMPUTE.includes(b.kind)) {
      const ids = A.identities(model, b);
      lines = [line(ids.length ? ids.map(i => i.type === 'system' ? 'system-assigned' : blk(i.principal)?.name).join(' + ') : 'no identity'),
        line(b.vnet ? 'VNet-integrated' : 'not in a VNet'), line({ all: 'open to the internet', tag: 'Front Door service tag', 'tag+fdid': 'only your Front Door' }[b.access])];
    }
    if (b.kind === 'uami') lines = [line('user-assigned identity')];
    if (A.DATA.includes(b.kind)) {
      lines = [h('code.ab-op', A.host(b)), line(b.publicAccess ? 'public network access on' : 'public access disabled')];
      if (b.kind === 'keyvault') lines.push(line(b.rbac ? 'permission model: Azure RBAC' : 'permission model: access policies'));
      if (b.kind === 'sql') lines.push(line(b.entraOnly ? 'Entra-only auth' : 'SQL logins allowed'));
      if (b.kind === 'storage') lines.push(line(b.sharedKey ? 'shared key allowed' : 'shared key off'));
      const n = model.roles.filter(r => r.scope === b.id).length + (b.users?.length || 0) + (b.kind === 'keyvault' && !b.rbac ? b.policies.length : 0);
      if (n) tags.push(h('span.bk-tag', `${n} grant${n === 1 ? '' : 's'}`));
      if (b.publicAccess) tags.push(h('span.bk-tag.warn', 'public'));
    }
    if (b.kind === 'pe') lines = [line(A.outs(model, b)[0] ? `for ${A.outs(model, b)[0].name}` : 'not pointed at anything'), line('in snet-pe')];
    if (b.kind === 'dns') lines = [line(b.linked ? 'linked to vnet-shop' : 'not linked to any VNet')];
    return [h('div.bk-name', b.name), lines, tags.length > 0 && h('div.bk-tags', tags)];
  }

  // ------------------------------------------------------------ inspector

  const field = (label, control, help) => h('label.pk-field', h('span', label), control, help && h('span.muted.small', help));
  const check = (b, key, label) => h('label.ab-check', h('input', { type: 'checkbox', checked: !!b[key], onchange: e => { b[key] = e.target.checked; changed(); } }), ' ', label);
  const text = (b, key, placeholder = '') => h('input', { value: b[key] ?? '', placeholder, onchange: e => { b[key] = e.target.value.trim(); changed(); } });
  const select = (obj, key, options, after) => h('select', { onchange: e => { obj[key] = e.target.value; after?.(); changed(); } },
    options.map(([v, l]) => h('option', { value: v, selected: String(obj[key] ?? '') === v }, l)));

  /** A select for the add-a-role form: it only changes the draft; the button commits it (no re-render on each pick). */
  const pickOne = (obj, key, options) => h('select', { onchange: e => { obj[key] = e.target.value; } },
    options.map(([v, l]) => h('option', { value: v, selected: String(obj[key] ?? '') === v }, l)));

  function iam(b) {
    const direct = model.roles.filter(r => r.scope === b.id);
    const inherited = model.roles.filter(r => r.scope === 'rg' || r.scope === 'sub');
    const who = id => A.principals(model).find(p => p.principal === id)?.label || 'Identity not found';
    const row = (r, inh) => h('li', h('b', r.role), ` â†’ ${who(r.principal)}`, inh ? h('span.muted.small', ` (inherited from ${r.scope === 'rg' ? 'the resource group' : 'the subscription'})`) : '',
      h('button.btn.ghost.small', { type: 'button', onclick: () => { model.roles = model.roles.filter(x => x !== r); changed(); } }, 'Remove'));
    const pr = A.principals(model);
    const draft = { principal: pr[0]?.principal || '', role: Object.keys(A.ROLES).find(n => A.ROLES[n].for.includes(b.kind)) || 'Reader', scope: b.id };
    return h('div.az-iam', h('div.eyebrow', 'Access control (IAM): role assignments'),
      direct.length + inherited.length ? h('ul.az-list', direct.map(r => row(r, false)), inherited.map(r => row(r, true))) : h('p.muted.small', 'No role assignments apply here.'),
      pr.length ? h('div.az-add',
        pickOne(draft, 'principal', pr.map(p => [p.principal, p.label])),
        pickOne(draft, 'role', Object.entries(A.ROLES).filter(([, v]) => v.for.includes('any') || v.for.includes(b.kind)).map(([n]) => [n, n])),
        pickOne(draft, 'scope', [[b.id, `scope: ${b.name}`], ['rg', 'scope: resource group'], ['sub', 'scope: subscription']]),
        h('button.btn.primary.small', { type: 'button', onclick: () => {
          if (model.roles.some(r => r.principal === draft.principal && r.role === draft.role && r.scope === draft.scope)) return board.say('That assignment already exists (Azure answers RoleAssignmentExists).');
          model.roles.push({ id: `RA-${draft.principal}-${draft.scope}-${A.ROLES[draft.role].id.slice(0, 8)}`, ...draft }); changed();
        } }, 'Add role assignment'))
        : h('p.muted.small', 'No identity on the board yet: turn on an app\'s system-assigned identity or add a managed identity.'));
  }

  function inspector(sel) {
    if (!sel) return h('div.pk-inspect.muted', 'Click a resource or a wire to configure it.');
    if (sel.type === 'wire') {
      const w = model.wires.find(x => x.id === sel.id);
      if (!w) return null;
      const f = blk(w.from), t = blk(w.to);
      const parts = [h('div.pk-inspect-head', h('b', 'Connection'), h('button.btn.ghost.small', { type: 'button', onclick: () => { model.wires = model.wires.filter(x => x !== w); changed(); } }, 'Remove')),
        h('p', `${f?.name} â†’ ${t?.name}`)];
      if (A.COMPUTE.includes(f?.kind) && A.DATA.includes(t?.kind)) {
        parts.push(field('How the app authenticates', select(w, 'auth', A.AUTHS[t.kind])));
        if (t.kind === 'storage') parts.push(field('What it does', select(w, 'access', [['read', 'reads blobs'], ['write', 'uploads blobs']])));
        if (t.kind === 'sql') parts.push(field('What it does', select(w, 'access', [['read', 'reads only'], ['readwrite', 'reads and writes']])));
      }
      return h('div.pk-inspect', parts);
    }
    const b = blk(sel.id);
    if (!b) return null;
    const k = KINDS[b.kind];
    const parts = [
      h('div.pk-inspect-head', h('b', `${k.icon} ${k.label}`), h('button.btn.ghost.small', { type: 'button', onclick: () => { removeBlock(b.id); changed(); } }, 'Delete')),
      field('Name', text(b, 'name')),
    ];
    if (b.kind === 'frontdoor') parts.push(check(b, 'waf', 'WAF policy in prevention mode (Microsoft default rule set)'), h('p.muted.small', 'Wire its â–¶ to the app it fronts (the origin).'));
    if (A.COMPUTE.includes(b.kind)) {
      const uamis = A.identities(model, b).filter(i => i.type === 'user');
      parts.push(h('div.eyebrow', 'Identity'), check(b, 'system', 'System-assigned managed identity'),
        h('p.muted.small', 'User-assigned identities: wire a Managed identity block onto this app.'),
        field('AZURE_CLIENT_ID (which identity DefaultAzureCredential uses)', select(b, 'clientId', [['', 'not set (the system-assigned one)'], ...uamis.map(u => [u.principal, blk(u.principal).name])])),
        field('keyVaultReferenceIdentity (for Key Vault references)', select(b, 'kvRefIdentity', [['', 'SystemAssigned (default)'], ...uamis.map(u => [u.principal, blk(u.principal).name])])),
        h('div.eyebrow', 'Networking'), check(b, 'vnet', 'VNet integration into snet-app (outbound through the VNet)'),
        field('Access restrictions (inbound)', select(b, 'access', [['all', 'Allow all (public)'], ['tag', 'Allow service tag AzureFrontDoor.Backend'], ['tag+fdid', 'Service tag + X-Azure-FDID header = your profile']])),
        h('p.muted.small', 'Wire its â–¶ to the vault, database or storage account it calls; click the wire to pick the auth method.'));
    }
    if (b.kind === 'uami') parts.push(h('p.muted.small', 'A standalone identity with its own lifecycle. Wire its â–¶ onto each app that should use it, then give it roles on the resources (in their IAM section). Several apps can share one.'));
    if (A.DATA.includes(b.kind)) {
      parts.push(h('div.eyebrow', 'Networking'), check(b, 'publicAccess', 'Public network access enabled'));
      if (b.kind === 'keyvault') {
        parts.push(h('div.eyebrow', 'Access configuration'), field('Permission model', select(b, 'rbac', [['true', 'Azure role-based access control (recommended)'], ['false', 'Vault access policy (legacy)']]), 'New vaults default to RBAC from API version 2026-02-01.'));
        const sel = parts[parts.length - 1].querySelector('select');
        sel.onchange = e => { b.rbac = e.target.value === 'true'; changed(); };
        if (!b.rbac) {
          const pr = A.principals(model);
          parts.push(h('div.az-iam', h('div.eyebrow', 'Access policies (secret Get, List)'),
            h('ul.az-list', (b.policies || []).map(p => h('li', p === 'sp-legacy' ? 'sp-shop-legacy (an old app registration)' : pr.find(x => x.principal === p)?.label || 'Identity not found',
              h('button.btn.ghost.small', { type: 'button', onclick: () => { b.policies = b.policies.filter(x => x !== p); changed(); } }, 'Remove')))),
            pr.filter(p => !b.policies.includes(p.principal)).map(p => h('button.btn.ghost.small', { type: 'button', onclick: () => { b.policies.push(p.principal); changed(); } }, `+ ${p.label}`))));
        }
      }
      if (b.kind === 'sql') {
        parts.push(h('div.eyebrow', 'Authentication'), check(b, 'entraOnly', 'Microsoft Entra-only authentication (no SQL logins)'));
        const pr = A.principals(model);
        parts.push(h('div.az-iam', h('div.eyebrow', 'Database users (CREATE USER ... FROM EXTERNAL PROVIDER)'),
          (b.users || []).length ? h('ul.az-list', b.users.map(u => h('li', `${pr.find(p => p.principal === u.principal)?.label || 'Identity not found'} `,
            select(u, 'role', Object.entries(A.SQL_ROLES)),
            h('button.btn.ghost.small', { type: 'button', onclick: () => { b.users = b.users.filter(x => x !== u); changed(); } }, 'Drop')))) : h('p.muted.small', 'No contained users yet.'),
          pr.filter(p => !(b.users || []).some(u => u.principal === p.principal)).map(p => h('button.btn.ghost.small', { type: 'button', onclick: () => { (b.users ||= []).push({ principal: p.principal, role: 'readwrite' }); changed(); } }, `+ CREATE USER for ${p.label}`)),
          h('p.muted.small', 'Azure RBAC roles manage the server; they do not let anyone read a table. Database access is granted inside the database.')));
      }
      if (b.kind === 'storage') parts.push(h('div.eyebrow', 'Configuration'), check(b, 'sharedKey', 'Allow storage account key access (allowSharedKeyAccess)'));
      if (b.kind !== 'sql' && b.rbac !== false) parts.push(iam(b));
      if (b.kind === 'sql') parts.push(iam(b));
    }
    if (b.kind === 'pe') parts.push(h('p.muted.small', `A network interface in snet-pe with a private IP for one resource. Wire its â–¶ to that resource. For the name to resolve to that IP inside the VNet you also need the matching private DNS zone, linked to the VNet.`));
    if (b.kind === 'dns') parts.push(field('Zone name', select(b, 'zone', [...A.ZONES, 'privatelink.vault.azure.net', 'privatelink.sql.azure.com'].map(z => [z, z]), () => { b.name = b.zone; })),
      check(b, 'linked', 'Virtual network link to vnet-shop'), h('p.muted.small', 'Each service has its own zone name (Key Vault: privatelink.vaultcore.azure.net, SQL: privatelink.database.windows.net, Blob: privatelink.blob.core.windows.net).'));
    return h('div.pk-inspect', parts);
  }

  // ------------------------------------------------------------ form view

  function formView() {
    return h('div.ab-form',
      h('table.nb-ftable', h('tr', h('th', 'Resource'), h('th', 'Settings'), h('th', 'Connects to')),
        model.blocks.map(b => h('tr', { onclick: e => { if (!e.target.closest('input,button,select')) board.select({ type: 'block', id: b.id }); } },
          h('td', h('b', `${KINDS[b.kind].icon} ${b.name}`), h('div.muted.small', KINDS[b.kind].label)),
          h('td.small', blockBody(b).slice(1)),
          h('td.small', A.outs(model, b).map(t => t.name).join(', ') || h('span.muted', 'â€”'))))),
      h('div.eyebrow', 'Role assignments'),
      h('ul.nb-cables', model.roles.map(r => h('li', `${r.role} â†’ ${A.principals(model).find(p => p.principal === r.principal)?.label || 'Identity not found'} on ${r.scope === 'rg' ? 'the resource group' : r.scope === 'sub' ? 'the subscription' : blk(r.scope)?.name} `,
        h('button.btn.ghost.small', { type: 'button', onclick: () => { model.roles = model.roles.filter(x => x !== r); changed(); } }, 'Remove')))),
      h('p.muted.small', 'Click a row to edit that resource in the inspector.'));
  }

  // ------------------------------------------------------------ Bicep

  const bicepEl = h('div.az-bicep');
  function paintBicep() {
    const open = saved.bicep !== false;
    fill(bicepEl, h('div.az-bicep-head', h('b', 'main.bicep'), h('span.muted.small', ' follows the board'),
      h('button.btn.ghost.small', { type: 'button', onclick: () => { saved.bicep = !open; persist(); paintBicep(); } }, open ? 'Hide' : 'Show')),
    open && h('pre.code.az-bicep-code', { html: highlight(A.toBicep(model), 'bicep') }));
  }

  // ------------------------------------------------------------ sending

  const sendEl = h('div.ab-send');
  const outcomesEl = h('div.ab-outcomes');
  function paintSend() {
    fill(sendEl,
      h('button.btn.primary', { type: 'button', onclick: () => send({}, 'the customers\' request') }, 'â–¶ Send a request'),
      (challenge.scenario?.probes || []).length > 0 && h('button.btn.ghost', { type: 'button', title: 'The customers\' request plus every probe this challenge is judged on', onclick: () => send(challenge.scenario, 'the challenge scenario') }, 'â—Ž Run the challenge scenario'));
  }

  async function send(scenario, label) {
    const my = ++sendRun;
    const R = A.run(model, scenario);
    board.stop();
    if (R.error) { fill(outcomesEl, h('div.nb-bad', h('b', 'Deployment failed. '), R.error)); return; }
    const tally = new Map();
    for (const r of R.results) for (const t of r.trace) {
      const w = model.wires.find(x => x.from === t.from && x.to === t.to);
      if (w) tally.set(w.id, r.code === 200 ? (tally.get(w.id) || 'ok') : 'bad');
    }
    wireStates = tally;
    board.render();
    paintOutcomes(R, label);
    const shown = R.results.filter(r => r.trace.length);
    for (const r of shown) {
      if (my !== sendRun) return;
      await board.animate(r.trace.map(t => ({ from: t.from, to: t.to, cls: 'req' })), { ms: 380, label: String(r.code || 'â€¦'), endCls: tone(r), linger: 400 });
    }
    if (my === sendRun) game.sound?.(R.results.every(r => tone(r) === 'ok') ? 'right' : 'wrong');
  }

  function paintOutcomes(R, label) {
    fill(outcomesEl, h('div.eyebrow', `What happened Â· ${label}`),
      h('ul.ab-outcome-list', R.results.map(r => h(`li.${tone(r)}`,
        h('span.ab-code.' + tone(r), `${r.code || 'â€”'} ${A.CODE_TEXT[r.code] || ''}`),
        h('span.az-label', r.label),
        h('div.ab-why', r.why),
        r.lines?.length > 0 && h('details.az-trace', h('summary', 'Step by step'), h('pre.az-lines', r.lines.join('\n')))))));
  }

  // ------------------------------------------------------------ goals, stars, XP

  const goalsEl = h('div.nb-goals');
  function evaluate() {
    paintSend();
    if (!challenge.xp) { fill(goalsEl, h('span.muted.small', 'Sandbox: no goals. Pick a challenge above to earn XP.')); return; }
    const j = A.judge(model, challenge);
    const best = saved.stars[challenge.id] || 0;
    fill(goalsEl, h('div.nb-goal-head',
      h('b', j.ok ? 'âœ“ Goals met' : 'Goals not met yet'),
      h('span.muted.small', `Par ${challenge.par} (resources + connections + grants). You: ${j.cost}.`),
      h('span.nb-stars', starText(Math.max(best, j.stars)))),
    h('ul.az-goals', j.goals.map(g => h(`li.${g.ok ? 'ok' : 'bad'}`, g.ok ? 'âœ“ ' : 'âœ— ', h('b', g.label), !g.ok && g.why ? h('span.small', ` Â· ${g.why}`) : ''))));
    if (j.ok && j.stars > best) {
      const earned = Math.round(challenge.xp * j.stars / 3) - Math.round(challenge.xp * best / 3);
      saved.stars[challenge.id] = j.stars;
      saved.solved[challenge.id] ||= game.dayKey();
      if (earned > 0) game.addXp(earned);
      game.sound?.('done');
      game.save(true);
      if (earned > 0) onXp?.(earned, `${challenge.title} ${starText(j.stars)}`);
      paintChips();
    }
  }

  // ------------------------------------------------------------ layout

  const chipsEl = h('div.pk-challenges');
  const counter = h('div.muted.small');
  function paintChips() {
    chipsEl.replaceChildren(...A.CHALLENGES.map(c => h(`button.pk-ch${c.id === challenge.id ? '.active' : ''}${saved.solved[c.id] ? '.solved' : ''}`, { type: 'button', onclick: () => pick(c) },
      c.title, c.xp ? h('span.nb-chip-stars', saved.stars[c.id] ? ' ' + starText(saved.stars[c.id]) : ` +${c.xp}`) : '')));
    counter.textContent = `${A.CHALLENGES.filter(c => c.xp && saved.solved[c.id]).length} / ${A.CHALLENGES.filter(c => c.xp).length} solved`;
  }
  const briefEl = h('div.pk-brief');
  function paintBrief() {
    fill(briefEl, h('div', { html: md(challenge.brief) }),
      h('button.btn.ghost.small', { type: 'button', onclick: () => { model = challenge.setup(); fill(outcomesEl); board.select(null); changed(); requestAnimationFrame(() => board.fit()); } }, 'Reset'));
  }
  function pick(c) {
    challenge = c;
    model = c.setup();
    fill(outcomesEl);
    paintChips(); paintBrief();
    board.select(null);
    changed();
    requestAnimationFrame(() => board.fit());
  }

  container.replaceChildren(
    h('div.pk-top', chipsEl, counter),
    briefEl,
    goalsEl,
    h('div.ab-sendbar', sendEl),
    h('div.nb-main',
      h('div.nb-left', board.el, h('div.ab-under', outcomesEl)),
      h('div.nb-right', board.inspectorEl, bicepEl)));
  paintChips(); paintBrief();
  board.render();
  paintBicep();
  evaluate();
  requestAnimationFrame(() => board.fit());
  return () => { sendRun++; board.stop(); };
}
