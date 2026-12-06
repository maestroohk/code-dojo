// Pattern views for Code in motion (codetrace.js): the shape of an algorithm drawn from the traced variables.
// A trace spec may carry "view"; every entry names variables of the traced program:
//
//   "array": "nums", "pointers": ["lo", "hi"], "window": ["left", "right"]     one array (or string) with index markers
//   "arrays": [{ "name": "nums", "pointers": [...], "window": [lo, hi] }, ...]  several
//   "stack": "st"                       a stack drawn upright, top first (Stack<T>, or a List<T> used as one)
//   "queue": "q"                        a queue or deque, front on the left (Queue<T>, LinkedList<T>, List<T>)
//   "table": "dp", "cell": ["i", "j"], "labels": ["a", "b"]   a DP table filling in; labels: strings along the sides
//   "cols": "abc..."                    literal column headers instead (a trie's next[node, letter] table)
//   "heap": "pq", "arity": 2            a heap array drawn as a tree (PriorityQueue is 4-ary, found automatically)
//   "forest": "parent"                  a union-find parent array drawn as trees
//   "chains": ["prev", "curr"]          linked lists whose ToString() is "1 -> 2 -> 3"
//   "calls": "Solve", "args": ["i", "path"]   the recursion tree of a local function, one node per call
//
// Windows are inclusive [left, right]. dojo validate checks every name appears in the trace (Interview.cs CheckView).
import { h } from './util.js';

const COLORS = ['p0', 'p1', 'p2', 'p3'];

const find = (step, name) => step?.v?.find(v => v.n === name);
const num = (step, name) => { const v = find(step, name); const n = v ? Number(v.t) : NaN; return Number.isFinite(n) ? n : null; };
const unquote = t => (t?.length >= 2 && t[0] === '"' && t.at(-1) === '"' ? t.slice(1, -1) : t);
/** Items of an array-ish variable: a collection's boxes, or the characters of a string. */
const itemsOf = v => (!v ? null : v.items ? v.items : v.t?.[0] === '"' ? [...unquote(v.t)].map(c => `'${c}'`) : null);
const strip = t => (typeof t === 'string' && /^'.'$/.test(t) ? t[1] : t);

function section(title, ...body) {
  return h('div.tv-sec', h('div.tv-head', title), ...body);
}

function arrayView(spec, step, prev) {
  const v = find(step, spec.name);
  const items = itemsOf(v);
  if (!items) return section(spec.name, h('span.muted.small', 'not created yet'));
  const before = itemsOf(find(prev, spec.name)) || [];
  const ptrs = (spec.pointers || []).map((p, i) => ({ name: p, at: num(step, p), color: COLORS[i % COLORS.length] })).filter(p => p.at != null);
  const [wl, wr] = spec.window ? spec.window.map(n => num(step, n)) : [null, null];
  const lo = Math.max(-1, Math.min(0, ...ptrs.map(p => p.at))), hi = Math.min(items.length, Math.max(items.length - 1, ...ptrs.map(p => p.at)));
  const cells = [];
  for (let i = lo; i <= hi; i++) {
    const real = i >= 0 && i < items.length;
    const inWin = wl != null && wr != null && i >= wl && i <= wr;
    const here = ptrs.filter(p => p.at === i);
    cells.push(h(`div.tv-col${real ? '' : '.ghost'}`,
      h('span.tv-i', real ? i : i < 0 ? '−1' : i),
      h(`span.tv-cell${inWin ? '.win' : ''}${real && before[i] !== undefined && before[i] !== items[i] ? '.changed' : ''}${here.length ? `.at.${here[0].color}` : ''}`, real ? strip(items[i]) : ''),
      h('span.tv-ptrs', here.map(p => h(`span.tv-ptr.${p.color}`, '▲ ', p.name)))));
  }
  const winNote = wl != null && wr != null ? (wr >= wl ? `window [${wl}..${wr}], size ${wr - wl + 1}` : 'window empty') : '';
  return section(h('span', spec.name, winNote && h('span.tv-note', ` · ${winNote}`)), h('div.tv-array', cells));
}

function pushPopNote(items, before, topFirst) {
  if (!before) return '';
  const top = a => (topFirst ? a[0] : a.at(-1));
  if (items.length > before.length) return `push ${strip(top(items))}`;
  if (items.length < before.length) return `pop ${strip(top(before))}`;
  return '';
}

function stackView(name, step, prev) {
  const v = find(step, name);
  if (!v?.items) return section(name, h('span.muted.small', 'not created yet'));
  const topFirst = v.k === 'stack';
  const items = topFirst ? v.items : [...v.items].reverse();
  const before = find(prev, name)?.items;
  const note = pushPopNote(v.items, before, topFirst);
  return section(h('span', name, note && h('span.tv-note', ` · ${note}`)),
    h('div.tv-stack', items.length ? items.map((it, i) => h(`div.tv-sitem${i === 0 ? '.top' : ''}${i === 0 && note.startsWith('push') ? '.fresh' : ''}`, strip(it), i === 0 && h('span.tv-tag', 'top'))) : h('span.muted.small', 'empty')));
}

function queueView(name, step, prev) {
  const v = find(step, name);
  if (!v?.items) return section(name, h('span.muted.small', 'not created yet'));
  const before = find(prev, name)?.items;
  let note = '';
  if (before && v.items.length !== before.length) {
    if (v.items.length > before.length) note = v.items[0] !== before[0] && before.length ? `added ${strip(v.items[0])} at the front` : `added ${strip(v.items.at(-1))} at the back`;
    else note = v.items[0] !== before[0] ? `removed ${strip(before[0])} from the front` : `removed ${strip(before.at(-1))} from the back`;
  }
  return section(h('span', name, note && h('span.tv-note', ` · ${note}`)),
    h('div.tv-queue', v.items.length ? [h('span.tv-tag', 'front'), ...v.items.map(it => h('span.tv-qitem', strip(it))), h('span.tv-tag', 'back')] : h('span.muted.small', 'empty')));
}

function tableView(view, step, prev) {
  const name = view.table;
  const v = find(step, name);
  if (!v?.rows) return section(name, h('span.muted.small', 'not created yet'));
  const before = find(prev, name)?.rows;
  const [ci, cj] = view.cell ? view.cell.map(n => num(step, n)) : [null, null];
  const label = (n, len) => {
    const s = n && find(step, n);
    const chars = s?.t?.[0] === '"' ? [...unquote(s.t)] : null;
    return chars && chars.length + 1 === len ? ['∅', ...chars] : null;
  };
  const rl = view.labels ? label(view.labels[0], v.rows.length) : null;
  // "cols": literal column headers (a trie's letters), else labels from a string variable (a DP table), else indexes
  const cl = view.cols ? [...view.cols] : view.labels ? label(view.labels[1], v.rows[0]?.length || 0) : null;
  const head = h('tr', h('th'), (v.rows[0] || []).map((_, j) => h(`th${j === cj ? '.on' : ''}`, cl ? cl[j] : j)));
  const body = v.rows.map((row, i) => h('tr', h(`th${i === ci ? '.on' : ''}`, rl ? rl[i] : i),
    row.map((c, j) => h(`td${i === ci && j === cj ? '.cur' : ''}${before?.[i]?.[j] !== undefined && before[i][j] !== c ? '.changed' : ''}`, strip(c)))));
  return section(name, h('div.tv-tablewrap', h('table.tv-table', h('thead', head), h('tbody', body))));
}

function heapView(view, step, prev) {
  const v = find(step, view.heap);
  if (!v?.items) return section(view.heap, h('span.muted.small', 'not created yet'));
  const d = v.k === 'pq' ? 4 : view.arity || 2;
  const items = v.items, before = find(prev, view.heap)?.items || [];
  if (!items.length) return section(view.heap, h('span.muted.small', 'empty'));
  const levels = [];
  for (let start = 0, width = 1; start < items.length; start += width, width *= d) levels.push([start, width]);
  const W = 560, rowH = 54, H = levels.length * rowH;
  const pos = i => {
    let L = 0; while (L + 1 < levels.length && i >= levels[L + 1][0]) L++;
    const [start, width] = levels[L];
    return { x: ((i - start) + 0.5) / width * W, y: L * rowH + 22 };
  };
  const NS = 'http://www.w3.org/2000/svg';
  const el = (tag, attrs, text) => { const e = document.createElementNS(NS, tag); for (const [k, val] of Object.entries(attrs)) e.setAttribute(k, val); if (text != null) e.textContent = text; return e; };
  const svg = el('svg', { viewBox: `0 0 ${W} ${H}`, class: 'tv-heap', role: 'img', 'aria-label': `${d}-ary heap: ${items.join(', ')}` });
  items.forEach((_, i) => { if (i) { const a = pos(i), b = pos(Math.floor((i - 1) / d)); svg.append(el('line', { x1: a.x, y1: a.y, x2: b.x, y2: b.y, class: 'tv-edge' })); } });
  items.forEach((it, i) => {
    const p = pos(i);
    const text = String(strip(it)).replace(/^\((.*), (.*)\)$/, '$1 · $2');
    const w = Math.max(30, text.length * 7 + 12);
    svg.append(el('rect', { x: p.x - w / 2, y: p.y - 13, width: w, height: 26, rx: 7, class: `tv-hnode${i === 0 ? ' root' : ''}${before[i] !== it ? ' changed' : ''}` }),
      el('text', { x: p.x, y: p.y + 4, 'text-anchor': 'middle', class: 'tv-htext' }, text));
  });
  return section(h('span', view.heap, h('span.tv-note', ` · ${d === 4 ? 'PriorityQueue: a 4-ary min-heap, smallest priority at the root' : `${d}-ary heap`}`)), svg);
}

function forestView(name, step, prev) {
  const v = find(step, name);
  if (!v?.items) return section(name, h('span.muted.small', 'not created yet'));
  const parent = v.items.map(Number), before = (find(prev, name)?.items || []).map(Number);
  const kids = parent.map(() => []);
  const roots = [];
  parent.forEach((p, i) => { if (p === i || !(p >= 0 && p < parent.length)) roots.push(i); else kids[p].push(i); });
  const node = (i, depth = 0) => depth > parent.length ? null : h('li', h(`span.tv-node${before[i] !== undefined && before[i] !== parent[i] ? '.changed' : ''}${parent[i] === i ? '.root' : ''}`, i),
    kids[i].length ? h('ul', kids[i].map(k => node(k, depth + 1))) : null);
  return section(h('span', name, h('span.tv-note', ` · ${roots.length} set${roots.length === 1 ? '' : 's'}`)), h('div.tv-forest', roots.map(r => h('ul.tv-tree', node(r)))));
}

function chainView(name, step) {
  const v = find(step, name);
  if (!v) return section(name, h('span.muted.small', 'not set yet'));
  const nodes = v.t === 'null' ? [] : v.t.split(' -> ');
  const more = nodes.at(-1) === '...';   // ToString stops after a few nodes (and on a loop)
  if (more) nodes.pop();
  return section(name, h('div.tv-chain', nodes.map(n => [h('span.tv-lnode', n), h('span.tv-arrow', '→')]), h('span.tv-null', more ? '…' : 'null')));
}

/** The recursion tree, built once from every step: each call id (step.c) becomes a node under its caller. */
function callTree(view, steps) {
  const fn = view.calls;
  const nodes = new Map();
  const order = [];
  steps.forEach((s, k) => {
    const frames = s.s || [], ids = s.c || [];
    let parent = 0;
    frames.forEach((f, d) => {
      if (f !== fn) return;
      const id = ids[d];
      if (!id) return;
      if (!nodes.has(id)) {
        const args = (view.args || []).map(a => { const v = find(s, a); return v ? `${a}=${v.items ? `[${v.items.map(strip).join(',')}]` : strip(unquote(v.t))}` : null; }).filter(Boolean);
        const n = { id, parent, first: k, last: k, label: `${fn}(${args.join(', ')})`, kids: [] };
        nodes.set(id, n); order.push(n);
        if (parent && nodes.has(parent)) nodes.get(parent).kids.push(n);
      }
      nodes.get(id).last = k;
      parent = id;
    });
  });
  return { roots: order.filter(n => !n.parent), count: order.length };
}

function treeView(view, tree, step, at) {
  const active = new Set((step?.c || []).filter((id, d) => step.s[d] === view.calls));
  const top = [...active].at(-1);
  const node = n => n.first > at ? null : h('li',
    h(`span.tv-call${n.id === top ? '.current' : active.has(n.id) ? '.active' : n.last < at ? '.done' : ''}`, n.label),
    n.kids.some(k => k.first <= at) ? h('ul', n.kids.map(node)) : null);
  const shown = [...function* walk(list) { for (const n of list) if (n.first <= at) { yield n; yield* walk(n.kids); } }(tree.roots)].length;
  return section(h('span', `Recursion tree: ${view.calls}`, h('span.tv-note', ` · ${shown} of ${tree.count} calls so far · highlighted: the calls on the stack now`)),
    h('div.tv-calltree', tree.roots.length ? tree.roots.map(r => h('ul.tv-tree', node(r))) : h('span.muted.small', 'no calls yet')));
}

/** A panel that draws the pattern for one step of a trace: { el, paint(steps, at) }. */
export function traceViews(view) {
  const el = h('div.tv');
  let tree = null, treeFor = null;
  return {
    el,
    paint(steps, at) {
      const step = steps[at], prev = steps[at - 1];
      if (!step) { el.replaceChildren(); return; }
      const parts = [];
      const arrays = view.arrays || (view.array ? [{ name: view.array, pointers: view.pointers, window: view.window }] : []);
      for (const a of arrays) parts.push(arrayView(a, step, prev));
      if (view.chains) parts.push(...view.chains.map(c => chainView(c, step)));
      if (view.stack) parts.push(stackView(view.stack, step, prev));
      if (view.queue) parts.push(queueView(view.queue, step, prev));
      if (view.heap) parts.push(heapView(view, step, prev));
      if (view.forest) parts.push(forestView(view.forest, step, prev));
      if (view.table) parts.push(tableView(view, step, prev));
      if (view.calls) {
        if (treeFor !== steps) { tree = callTree(view, steps); treeFor = steps; }
        parts.push(treeView(view, tree, step, at));
      }
      el.replaceChildren(...parts);
    },
  };
}
