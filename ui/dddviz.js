// "dddviz" learn cards (tracks/architecture): the pictures of domain-driven design and architecture styles.
//
//   kind "contextmap"  bounded contexts as zones (coloured by subdomain: core, supporting, generic, legacy, external),
//                      relations between them with the upstream (U) and downstream (D) ends marked and the DDD
//                      patterns at each end (OHS, PL, ACL, CF). Click a context or a relation for what it means.
//                      { contexts: [{ id, name, type, items: [...], note, at: [col, row] }],
//                        relations: [{ up, down, upstream: ["OHS", "PL"], downstream: ["ACL"], kind: "customer-supplier", label, note, flag }] }
//                      A relation with "flag" is drawn as a problem (red, dashed) with the flag text.
//   kind "eventstorm"  an event-storming board: one column per step of the flow, a row per sticky kind (actor, read
//                      model, command, aggregate, external system, event, policy, hot spot), in the usual colours.
//                      { columns: [{ actor, command, aggregate, event, policy, ... }], arrange: "events" }
//                      With "arrange": "events" the orange events start in a tray, shuffled; the learner places them in
//                      the timeline and checks the order.
//   kind "aggregate"   one aggregate: its consistency boundary, the root, the entities and value objects inside, the
//                      other aggregates it refers to by id, its invariants (click one to see which parts it guards),
//                      the commands it accepts and the events it raises.
//                      { root: { name, fields }, entities: [...], values: [...], refs: [{ field, to }], invariants: [{ text, touches }],
//                        commands: [...], events: [...] }
//   kind "styles"      the same small shop drawn as layered, hexagonal (ports and adapters), onion, clean and vertical
//                      slices, with when each pays off and what it costs. { show: ["layered", ...], focus: "hexagonal" }
//
// server/ArchViz.cs (DddViz) checks the shapes in `dojo validate`.
import { h, md, inline, shuffle } from './util.js';

/** replaceChildren that skips empty parts (null, false, 0) and flattens lists, like h() does. */
const fill = (el, ...kids) => el.replaceChildren(...kids.flat(Infinity).filter(k => k != null && k !== false && k !== 0 && k !== ''));

const SVGNS = 'http://www.w3.org/2000/svg';
const s = (tag, attrs = {}, ...kids) => {
  const el = document.createElementNS(SVGNS, tag);
  for (const [k, v] of Object.entries(attrs)) if (v != null) el.setAttribute(k, v);
  for (const k of kids.flat()) if (k != null) el.append(k instanceof Node ? k : document.createTextNode(String(k)));
  return el;
};
const list = v => (v == null ? [] : Array.isArray(v) ? v : [v]);

export function dddViz(viz) {
  const make = { contextmap: contextMap, eventstorm: eventStorm, aggregate, styles }[viz.kind];
  if (!make) return h('div.callout.warn', `Unknown dddviz kind "${viz.kind}".`);
  return h('div.dddviz', viz.title && h('div.dv-title', viz.title), viz.note && h('div.dv-note', { html: md(viz.note) }), make(viz));
}

// ---------------------------------------------------------------- context map

const SUBDOMAIN = {
  core: ['Core subdomain', 'Where the business wins or loses. Your best people, the richest model, built in house.'],
  supporting: ['Supporting subdomain', 'Needed and specific to you, but not what sets you apart. Keep it simple; it can be outsourced.'],
  generic: ['Generic subdomain', 'Every business has one (identity, payments, email). Buy it or use an open-source product.'],
  legacy: ['Legacy system', 'An existing system with its own model. Protect new code from its model with a translation layer.'],
  external: ['External system', 'Owned by another company. You cannot change its model, only how you talk to it.'],
};
const END = {
  U: ['Upstream', 'Its changes flow down to the other side. The downstream team depends on what it publishes.'],
  D: ['Downstream', 'It depends on the upstream side and is affected when that side changes.'],
  OHS: ['Open host service', 'The upstream offers a documented protocol (an API) that any downstream can use, instead of custom integrations per client.'],
  PL: ['Published language', 'The data exchanged is a documented, versioned shared format (a JSON schema, a set of event contracts), not either side\'s internal model.'],
  ACL: ['Anti-corruption layer', 'The downstream translates the upstream model into its own at the boundary, so the other model never leaks into its code.'],
  CF: ['Conformist', 'The downstream simply adopts the upstream model as it is. Cheap, but every upstream change ripples into its code.'],
};
const RELATION = {
  'customer-supplier': ['Customer / supplier', 'The downstream team is a customer: its needs go into the upstream team\'s planning. Two teams, one direction, negotiated.'],
  partnership: ['Partnership', 'Two teams succeed or fail together and coordinate releases closely. Costly to keep; often temporary.'],
  'shared-kernel': ['Shared kernel', 'A small piece of model both sides share and own together (often one small package). Changing it needs both teams to agree.'],
  'separate-ways': ['Separate ways', 'No integration at all: duplicating a little is cheaper than coupling the two.'],
  conformist: ['Conformist', 'The downstream follows the upstream model, usually because it has no say (a big vendor, a platform team).'],
  'big-ball-of-mud': ['Big ball of mud', 'No clear boundary: both sides reach into each other\'s tables and classes. Draw a line around it and do not let it spread.'],
};

function contextMap(viz) {
  const ctxs = viz.contexts || [];
  const cols = viz.columns || Math.min(3, ctxs.length);
  const W = 220, GX = 190, GY = 110, PAD = 30;
  const heightOf = c => 64 + Math.ceil(list(c.items).length / 2) * 24;
  const placed = ctxs.map((c, i) => ({ ...c, col: c.at ? c.at[0] : i % cols, row: c.at ? c.at[1] : Math.floor(i / cols) }));
  const rowH = [];
  for (const c of placed) rowH[c.row] = Math.max(rowH[c.row] || 0, heightOf(c));
  const rowY = rowH.reduce((acc, hgt, i) => (acc.push(i === 0 ? PAD : acc[i - 1] + (rowH[i - 1] || 0) + GY), acc), []);
  const maxCol = Math.max(...placed.map(c => c.col)) + 1;
  const width = PAD * 2 + maxCol * W + (maxCol - 1) * GX;
  const height = (rowY[rowY.length - 1] || PAD) + (rowH[rowH.length - 1] || 0) + PAD;
  const box = new Map(placed.map(c => [c.id, { x: PAD + c.col * (W + GX), y: rowY[c.row], w: W, h: heightOf(c), c }]));

  const detail = h('div.dv-detail', h('div.muted.small', 'Click a context or a line between two contexts.'));
  const svg = s('svg', { viewBox: `0 0 ${width} ${height}`, class: 'dv-svg dv-map', role: 'img', 'aria-label': 'Context map' });
  const zoneEls = new Map(), relEls = [];

  const clip = (b, tx, ty) => {      // where the line from the centre of b towards (tx, ty) leaves the box
    const cx = b.x + b.w / 2, cy = b.y + b.h / 2, dx = tx - cx, dy = ty - cy;
    const k = Math.min(Math.abs(b.w / 2 / (dx || 1e-9)), Math.abs(b.h / 2 / (dy || 1e-9)));
    return [cx + dx * k, cy + dy * k];
  };

  const relGroup = s('g', {});
  (viz.relations || []).forEach((r, i) => {
    const a = box.get(r.up), b = box.get(r.down);
    if (!a || !b) return;
    const [x1, y1] = clip(a, b.x + b.w / 2, b.y + b.h / 2), [x2, y2] = clip(b, a.x + a.w / 2, a.y + a.h / 2);
    const at = t => [x1 + (x2 - x1) * t, y1 + (y2 - y1) * t];
    const bad = !!r.flag;
    const g = s('g', { class: `dv-rel${bad ? ' bad' : ''}`, tabindex: 0 });
    g.append(s('line', { x1, y1, x2, y2, class: 'dv-rel-line' }), s('line', { x1, y1, x2, y2, class: 'dv-rel-hit' }));
    // End badges sit just outside each zone; the label in the middle gets what room is left.
    const len = Math.hypot(x2 - x1, y2 - y1) || 1;
    const endText = labels => labels.join(' · ');
    const endW = labels => 14 + endText(labels).length * 7;
    const upL = ['U', ...list(r.upstream)], downL = ['D', ...list(r.downstream)];
    const badge = (labels, cls, fromStart) => {
      const d = Math.min(endW(labels) / 2 + 4, len / 2 - 4);
      const [bx, by] = at(fromStart ? d / len : 1 - d / len);
      g.append(s('rect', { x: bx - endW(labels) / 2, y: by - 11, width: endW(labels), height: 22, rx: 11, class: `dv-end ${cls}` }),
        s('text', { x: bx, y: by + 4, class: 'dv-end-t' }, endText(labels)));
    };
    const kind = RELATION[r.kind]?.[0];
    const mid = bad ? `⚠ ${r.flag}` : r.label || kind;
    if (mid) {
      const room = len - endW(upL) - endW(downL) - 20;
      const fits = Math.max(4, Math.floor((room - 16) / 6.4));
      const text = mid.length > fits ? mid.slice(0, Math.max(3, fits - 1)) + '…' : mid;
      if (room > 40) {
        const [mx, my] = at(0.5);
        const wpx = 16 + text.length * 6.4;
        g.append(s('rect', { x: mx - wpx / 2, y: my - 11, width: wpx, height: 22, rx: 6, class: 'dv-mid' }), s('text', { x: mx, y: my + 4, class: 'dv-mid-t' }, text));
      }
      g.append(s('title', {}, mid));
    }
    badge(upL, 'up', true);
    badge(downL, 'down', false);
    g.addEventListener('click', () => pickRel(i));
    g.addEventListener('keydown', ev => { if (ev.key === 'Enter') pickRel(i); });
    relEls.push(g);
    relGroup.append(g);
  });

  const zoneGroup = s('g', {});
  for (const [id, b] of box) {
    const c = b.c, type = c.type || 'supporting';
    const g = s('g', { class: `dv-zone t-${type}`, transform: `translate(${b.x},${b.y})`, tabindex: 0 });
    g.append(s('rect', { width: b.w, height: b.h, rx: 16, class: 'dv-zone-bg' }),
      s('rect', { width: b.w, height: 6, rx: 3, class: 'dv-zone-stripe' }),
      s('text', { x: 14, y: 28, class: 'dv-zone-name' }, c.name),
      s('text', { x: 14, y: 46, class: 'dv-zone-type' }, (SUBDOMAIN[type]?.[0] || type).toUpperCase()));
    list(c.items).forEach((it, k) => {
      const x = 14 + (k % 2) * ((b.w - 28) / 2), y = 58 + Math.floor(k / 2) * 24;
      const label = String(it).length > 14 ? String(it).slice(0, 13) + '…' : String(it);
      g.append(s('rect', { x, y, width: (b.w - 36) / 2, height: 19, rx: 5, class: 'dv-item' }), s('text', { x: x + 7, y: y + 13.5, class: 'dv-item-t' }, label, s('title', {}, it)));
    });
    g.addEventListener('click', () => pickCtx(id));
    g.addEventListener('keydown', ev => { if (ev.key === 'Enter') pickCtx(id); });
    zoneEls.set(id, g);
    zoneGroup.append(g);
  }
  svg.append(zoneGroup, relGroup);   // relations on top, so their labels are never hidden by a zone

  const term = ([name, text]) => h('div.dv-term', h('b', name), h('span', ' ' + text));
  function pickCtx(id) {
    const c = box.get(id).c, type = c.type || 'supporting';
    for (const [k, g] of zoneEls) g.classList.toggle('sel', k === id);
    relEls.forEach((g, i) => g.classList.toggle('sel', [viz.relations[i].up, viz.relations[i].down].includes(id)));
    fill(detail, h('div.dv-dhead', h('b', c.name)), term(SUBDOMAIN[type] || [type, '']),
      c.note && h('div.dv-dnote', { html: md(c.note) }),
      list(c.items).length && h('div.small.muted', 'Inside: ' + list(c.items).join(', ')));
  }
  function pickRel(i) {
    const r = viz.relations[i];
    for (const [, g] of zoneEls) g.classList.remove('sel');
    zoneEls.get(r.up)?.classList.add('sel'); zoneEls.get(r.down)?.classList.add('sel');
    relEls.forEach((g, j) => g.classList.toggle('sel', i === j));
    const name = id => box.get(id)?.c.name || id;
    fill(detail, 
      h('div.dv-dhead', h('b', name(r.up)), h('span.muted', ' upstream → downstream '), h('b', name(r.down))),
      r.flag && h('div.dv-flag', { html: inline('⚠ ' + r.flag) }),
      r.kind && term(RELATION[r.kind] || [r.kind, '']),
      ['U', ...list(r.upstream)].map(p => term([`${name(r.up)}: ${END[p]?.[0] || p}`, END[p]?.[1] || ''])),
      ['D', ...list(r.downstream)].map(p => term([`${name(r.down)}: ${END[p]?.[0] || p}`, END[p]?.[1] || ''])),
      r.note && h('div.dv-dnote', { html: md(r.note) }));
  }

  const legend = h('div.dv-legend', Object.entries(SUBDOMAIN).filter(([k]) => ctxs.some(c => (c.type || 'supporting') === k))
    .map(([k, [label]]) => h('span', h(`i.dv-sw.t-${k}`), label)), h('span.muted', 'U upstream · D downstream · OHS open host service · PL published language · ACL anti-corruption layer · CF conformist'));
  const name = id => box.get(id)?.c.name || id;
  const flags = (viz.relations || []).map((r, i) => r.flag && h('button.dv-flagrow', { type: 'button', onclick: () => pickRel(i) }, `⚠ ${name(r.up)} → ${name(r.down)}: `, h('span', { html: inline(r.flag) })));
  return h('div.dv-mapwrap', h('div.dv-main', h('div.dv-canvas', svg), detail), flags, legend);
}

// ---------------------------------------------------------------- event storming

const STICKY = {
  actor: ['Actor', 'Who does it: a person or role.'],
  readmodel: ['Read model', 'What they look at to decide.'],
  command: ['Command', 'An intention, in the imperative: Place order.'],
  aggregate: ['Aggregate', 'What accepts or refuses the command, keeping the rules.'],
  system: ['External system', 'Someone else\'s system that takes part.'],
  event: ['Domain event', 'Something that happened, in the past tense: Order placed.'],
  policy: ['Policy', '"Whenever X happens, then do Y": it reacts to an event and issues the next command.'],
  hotspot: ['Hot spot', 'A question, a conflict, a pain point to come back to.'],
};
const ROWS = ['actor', 'readmodel', 'command', 'aggregate', 'system', 'event', 'policy', 'hotspot'];

function eventStorm(viz) {
  const cols = viz.columns || [];
  const rows = ROWS.filter(k => cols.some(c => c[k] != null));
  const arrange = viz.arrange === 'events';
  const placed = cols.map(() => null);          // arrange mode: which event (index into cols) sits in each slot
  const events = cols.map((c, i) => ({ text: c.event, i }));
  let tray = arrange ? shuffleNotSorted(events) : [];
  let picked = null;
  const board = h('div.es-board', { style: `--cols:${cols.length}` });
  const trayEl = h('div.es-tray');
  const status = h('div.es-status.small');

  const sticky = (kind, text, extra = {}) => h(`div.es-sticky.k-${kind}`, extra, h('span', text));

  function paint() {
    fill(board, 
      h('div.es-rowhead.es-time', ''), ...cols.map((_, i) => h('div.es-colhead', `${i + 1}`)),
      ...rows.flatMap(kind => [
        h('div.es-rowhead', { title: STICKY[kind][1] }, STICKY[kind][0]),
        ...cols.map((c, i) => {
          if (kind === 'event' && arrange) {
            const ev = placed[i];
            const slot = h(`div.es-cell.es-slot${ev == null ? '.empty' : ''}${picked != null && ev == null ? '.ready' : ''}`, {
              onclick: () => placeAt(i), ondragover: e => e.preventDefault(), ondrop: e => { e.preventDefault(); const k = Number(e.dataTransfer.getData('text/plain')); if (!Number.isNaN(k)) { picked = k; placeAt(i); } } },
              ev == null ? h('span.muted.small', 'drop an event') : sticky('event', events[ev].text, { onclick: ev2 => { ev2.stopPropagation(); unplace(i); }, title: 'Click to put it back' }));
            slot.dataset.slot = i;
            return slot;
          }
          return h('div.es-cell', list(c[kind]).map(t => sticky(kind, t)));
        }),
      ]));
    if (arrange) {
      fill(trayEl, h('span.es-tray-label.small', tray.length ? 'Events (in no particular order):' : 'All events placed.'),
        ...tray.map(ev => sticky('event', ev.text, {
          class: `es-sticky k-event${picked === ev.i ? ' picked' : ''}`, draggable: 'true', tabindex: 0,
          onclick: () => { picked = picked === ev.i ? null : ev.i; paint(); },
          ondragstart: e => e.dataTransfer.setData('text/plain', String(ev.i)),
        })));
    }
  }
  function placeAt(i) {
    if (picked == null) return;
    if (placed[i] != null) tray.push(events[placed[i]]);
    tray = tray.filter(ev => ev.i !== picked);
    for (let j = 0; j < placed.length; j++) if (placed[j] === picked) placed[j] = null;
    placed[i] = picked; picked = null; status.textContent = ''; paint();
  }
  function unplace(i) { tray.push(events[placed[i]]); placed[i] = null; status.textContent = ''; paint(); }
  function check() {
    const right = placed.filter((ev, i) => ev === i).length;
    board.querySelectorAll('.es-slot').forEach(el => {
      const i = Number(el.dataset.slot);
      el.classList.toggle('right', placed[i] === i); el.classList.toggle('wrong', placed[i] != null && placed[i] !== i);
    });
    status.className = `es-status small ${right === cols.length ? 'good' : 'warn'}`;
    status.textContent = right === cols.length
      ? 'That is the flow: each event leads to the policy or command that follows it.'
      : `${right} of ${cols.length} in the right place. Read each column: which command causes the event, and what reacts to it next?`;
  }
  function answer() { tray = []; cols.forEach((_, i) => { placed[i] = i; }); picked = null; paint(); check(); }

  paint();
  return h('div.es-wrap',
    h('div.es-scroll', board),
    arrange && trayEl,
    arrange && h('div.code-tools', h('button.btn.ghost', { type: 'button', onclick: check }, 'Check the timeline'),
      h('button.btn.ghost', { type: 'button', onclick: answer }, 'Show the flow'), status),
    h('div.es-legend', rows.map(k => h('span', h(`i.es-sw.k-${k}`), h('b', STICKY[k][0]), ' ', STICKY[k][1]))));
}

/** A shuffle that is never already in the right order (or the puzzle would be solved before it starts). */
function shuffleNotSorted(items) {
  if (items.length < 2) return [...items];
  for (let k = 0; k < 10; k++) { const out = shuffle([...items]); if (out.some((x, i) => x.i !== i)) return out; }
  return [...items].reverse();
}

// ---------------------------------------------------------------- aggregate

function aggregate(viz) {
  const parts = new Map();          // field or part name -> elements to light up
  const reg = (name, el) => { (parts.get(name) || parts.set(name, []).get(name)).push(el); return el; };
  const fieldRow = f => { const [name, type] = String(f).split(':').map(x => x.trim()); return reg(name, h('div.ag2-field', h('span', name), type && h('span.muted', ' : ' + type))); };
  const card = (o, role, cls) => reg(o.name, h(`div.ag2-card.${cls}`, h('div.ag2-head', h('b', o.name), h('span.ag2-role', role)), list(o.fields).map(fieldRow)));
  const root = viz.root;
  const inside = h('div.ag2-boundary',
    h('div.ag2-blabel', `${root.name} aggregate`, h('span.muted', ' · one consistency boundary, saved in one transaction')),
    card(root, 'aggregate root', 'root'),
    (viz.entities || []).length ? h('div.ag2-row', viz.entities.map(e => card(e, 'entity', 'entity'))) : null,
    (viz.values || []).length ? h('div.ag2-row', viz.values.map(v => card(v, 'value object', 'value'))) : null);
  const refs = (viz.refs || []).map(r => h('div.ag2-ref', reg(r.field, h('code', r.field)), h('span.ag2-dash', ''), h('div.ag2-card.other', h('b', r.to), h('span.ag2-role', 'another aggregate')), r.note && h('div.small.muted', r.note)));
  const invs = (viz.invariants || []).map(inv => {
    const text = typeof inv === 'string' ? inv : inv.text;
    const touches = typeof inv === 'string' ? [] : list(inv.touches);
    const btn = h('button.ag2-inv', { type: 'button', onclick: () => {
      for (const els of parts.values()) els.forEach(el => el.classList.remove('lit'));
      const on = !btn.classList.contains('on');
      invs.forEach(b => b.classList.remove('on'));
      if (on) { btn.classList.add('on'); touches.forEach(t => parts.get(t)?.forEach(el => el.classList.add('lit'))); }
    } }, h('span.ag2-lock', '⛨'), h('span', { html: inline(text) }));
    return btn;
  });
  return h('div.ag2',
    h('div.ag2-main', inside, refs.length ? h('div.ag2-refs', h('div.ag2-h', 'Referenced by id only'), refs) : null),
    h('div.ag2-bottom',
      h('div', h('div.ag2-h', 'Invariants it guarantees', h('span.muted.small', ' (click one)')), invs),
      (viz.commands || []).length ? h('div', h('div.ag2-h', 'Commands (methods on the root)'), viz.commands.map(c => h('code.ag2-cmd', c))) : null,
      (viz.events || []).length ? h('div', h('div.ag2-h', 'Events it raises'), viz.events.map(e => h('span.ag2-ev', e))) : null));
}

// ---------------------------------------------------------------- architecture styles

const STYLE = {
  layered: {
    name: 'Layered (n-tier)',
    when: 'Small CRUD apps and teams that just need some order. Easy to explain.',
    cost: 'The business layer depends on the data layer, so the database shapes the domain and unit tests need a database or heavy mocks.',
    projects: 'Shop.Web → Shop.Business → Shop.Data',
  },
  hexagonal: {
    name: 'Hexagonal (ports and adapters)',
    when: 'Logic you want to drive from several places (HTTP, a queue, tests) and swap infrastructure under. Alistair Cockburn, 2005.',
    cost: 'An interface (port) for every outside thing; worth it when there is real logic in the middle.',
    projects: 'Shop.Core (ports inside) ← Shop.Adapters.Http, Shop.Adapters.Sql',
  },
  onion: {
    name: 'Onion',
    when: 'Domain-heavy business apps. Jeffrey Palermo, 2008: the domain model at the centre, infrastructure in the outer ring.',
    cost: 'Same idea as hexagonal with more named rings; teams sometimes add rings they do not need.',
    projects: 'Shop.Domain ← Shop.Application ← Shop.Infrastructure, Shop.Web',
  },
  clean: {
    name: 'Clean Architecture',
    when: 'Long-lived services with real rules. Robert C. Martin, 2012: entities, use cases, interface adapters, frameworks; dependencies only point inward.',
    cost: 'Four projects, mapping between layers and more files per feature. Overkill for a CRUD service or a short-lived tool.',
    projects: 'Shop.Domain ← Shop.Application ← Shop.Infrastructure ← Shop.Web (composition root)',
  },
  slices: {
    name: 'Vertical slices',
    when: 'Many independent features that change separately. Jimmy Bogard, 2018: organise by feature; each slice picks how much structure it needs.',
    cost: 'Shared logic can be duplicated between slices; needs discipline to pull real domain rules into shared domain types.',
    projects: 'Shop.Web/Features/PlaceOrder/{Endpoint, Handler, Validator}.cs',
  },
};

function styles(viz) {
  const show = list(viz.show).length ? list(viz.show) : Object.keys(STYLE);
  const stage = h('div.st-stage');
  const tabs = h('div.st-tabs', { role: 'tablist' });
  const pick = key => {
    [...tabs.children].forEach(t => t.classList.toggle('on', t.dataset.key === key));
    const st = STYLE[key];
    fill(stage, h('div.st-canvas', DRAW[key]()),
      h('div.st-text', h('div.st-name', st.name),
        h('div.st-row', h('b', 'Pays off when: '), st.when),
        h('div.st-row', h('b', 'Costs: '), st.cost),
        h('div.st-row', h('b', 'In .NET: '), h('code', st.projects))));
  };
  for (const k of show) tabs.append(h('button.st-tab', { type: 'button', role: 'tab', 'data-key': k, onclick: () => pick(k) }, STYLE[k].name.split(' (')[0]));
  pick(viz.focus && show.includes(viz.focus) ? viz.focus : show[0]);
  return h('div.st', tabs, stage);
}

const arrowDefs = () => s('defs', {}, s('marker', { id: 'st-arr', viewBox: '0 0 10 10', refX: 9, refY: 5, markerWidth: 7, markerHeight: 7, orient: 'auto-start-reverse' }, s('path', { d: 'M0,0 L10,5 L0,10 z', class: 'st-head' })));
const arrow = (x1, y1, x2, y2, cls = '') => s('line', { x1, y1, x2, y2, class: `st-arrow ${cls}`, 'marker-end': 'url(#st-arr)' });
const label = (x, y, text, cls = '') => s('text', { x, y, class: `st-t ${cls}` }, text);

const DRAW = {
  layered() {
    const svg = s('svg', { viewBox: '0 0 520 300', class: 'st-svg' }, arrowDefs());
    const bars = [['Presentation', 'controllers, pages', 'l0'], ['Business logic', 'services, rules', 'l1'], ['Data access', 'repositories, EF Core', 'l2'], ['Database', 'SQL Server, PostgreSQL', 'l3']];
    bars.forEach(([name, sub, cls], i) => {
      const y = 14 + i * 72;
      svg.append(s('rect', { x: 110, y, width: 300, height: 50, rx: 10, class: `st-box ${cls}` }), label(260, y + 22, name, 'mid b'), label(260, y + 39, sub, 'mid sub'));
      if (i < 3) svg.append(arrow(260, y + 50, 260, y + 70));
    });
    svg.append(label(430, 170, 'depends on', 'sub'), label(430, 186, 'the layer below', 'sub'));
    return svg;
  },
  hexagonal() {
    const svg = s('svg', { viewBox: '0 0 620 330', class: 'st-svg' }, arrowDefs());
    const cx = 310, cy = 165, r = 112;
    const pts = [...Array(6)].map((_, i) => { const a = Math.PI / 3 * i; return `${cx + r * Math.cos(a)},${cy + r * Math.sin(a)}`; }).join(' ');
    svg.append(s('polygon', { points: pts, class: 'st-box core' }), label(cx, cy - 8, 'Application core', 'mid b'), label(cx, cy + 10, 'domain model + use cases', 'mid sub'));
    const ports = [[cx - 96, cy - 50, 'PlaceOrder', 'in'], [cx - 96, cy + 50, 'GetOrder', 'in'], [cx + 96, cy - 50, 'IOrderRepository', 'out'], [cx + 96, cy + 50, 'IPaymentGateway', 'out']];
    for (const [x, y, name, dir] of ports) svg.append(s('rect', { x: x - 58, y: y - 12, width: 116, height: 24, rx: 6, class: `st-port ${dir}` }), label(x, y + 4, name, 'mid port'));
    const adapters = [[60, cy - 70, 'HTTP API', 'in'], [60, cy + 10, 'Message consumer', 'in'], [60, cy + 90, 'xUnit tests', 'in'], [560, cy - 50, 'EF Core repository', 'out'], [560, cy + 50, 'Payment HTTP client', 'out']];
    for (const [x, y, name, dir] of adapters) {
      svg.append(s('rect', { x: x - 56, y: y - 16, width: 112, height: 32, rx: 8, class: `st-box adapter ${dir}` }), label(x, y + 4, name, 'mid'));
      const tx = dir === 'in' ? cx - 154 : cx + 154;
      svg.append(dir === 'in' ? arrow(x + 56, y, tx, y < cy ? cy - 50 : cy + 50) : arrow(x - 56, y, tx, y));
    }
    svg.append(label(60, 24, 'Driving adapters', 'mid sub'), label(560, 24, 'Driven adapters', 'mid sub'), label(cx, 316, 'Adapters depend on the ports; the core knows no adapter.', 'mid sub'));
    return svg;
  },
  onion() { return rings([['Domain model', 'entities, value objects'], ['Domain services', 'rules across entities'], ['Application services', 'use cases, ports'], ['UI · Infrastructure · Tests', 'EF Core, ASP.NET Core, xUnit']]); },
  clean() { return rings([['Entities', 'enterprise rules'], ['Use cases', 'application rules'], ['Interface adapters', 'controllers, presenters, gateways'], ['Frameworks and drivers', 'web, database, devices, UI']], 'The dependency rule: source code dependencies point only inward.'); },
  slices() {
    const svg = s('svg', { viewBox: '0 0 600 300', class: 'st-svg' }, arrowDefs());
    const feats = ['Place order', 'Cancel order', 'Order history', 'Stock report'];
    const layers = ['Endpoint', 'Handler', 'Data'];
    feats.forEach((f, i) => {
      const x = 20 + i * 145;
      svg.append(s('rect', { x, y: 12, width: 125, height: 214, rx: 12, class: 'st-slice' }), label(x + 62, 34, f, 'mid b'));
      layers.forEach((l, j) => svg.append(s('rect', { x: x + 12, y: 50 + j * 58, width: 101, height: 40, rx: 8, class: `st-box l${j}` }), label(x + 62, 75 + j * 58, i === 3 && j === 2 ? 'Dapper query' : l, 'mid')));
      svg.append(arrow(x + 62, 90, x + 62, 106), arrow(x + 62, 148, x + 62, 164));
    });
    svg.append(s('rect', { x: 20, y: 242, width: 560, height: 40, rx: 10, class: 'st-box core' }), label(300, 267, 'Shared domain: Order, Money (only what slices really share)', 'mid'));
    return svg;
  },
};

function rings(names, caption = 'Dependencies point inward: outer rings know the inner ones, never the reverse.') {
  const svg = s('svg', { viewBox: '0 0 560 372', class: 'st-svg' }, arrowDefs());
  const cx = 280, cy = 172;
  [...names].reverse().forEach(([name], k) => {
    const i = names.length - 1 - k;
    svg.append(s('circle', { cx, cy, r: 60 + i * 34, class: `st-ring r${i}` }));
  });
  names.forEach(([name, sub], i) => {
    if (i === 0) { svg.append(label(cx, cy - 4, name, 'mid b'), label(cx, cy + 12, sub, 'mid sub')); return; }
    const inner = 60 + (i - 1) * 34;
    svg.append(label(cx, cy - inner - 21, name, 'mid b'), label(cx, cy - inner - 8, sub, 'mid sub'));
  });
  svg.append(arrow(cx + 190, cy + 70, cx + 70, cy + 22, 'in'), arrow(cx - 190, cy + 70, cx - 70, cy + 22, 'in'), label(cx, 364, caption, 'mid sub'));
  return svg;
}
