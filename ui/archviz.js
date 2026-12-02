// "archgraph" learn cards (tracks/architecture): the dependency graph of real C# code, by layer.
// The server (server/ArchViz.cs, POST /api/archgraph) compiles the files with Roslyn and returns every top-level type,
// its layer (from its namespace, or the card's "map"), and each type it depends on, with the kind of use, the file, the
// line and the source text. This draws the layers as bands (outer layers on top, the domain at the bottom, frameworks on
// the right), one box per type and one arrow per dependency. Arrows that break the card's rules (by default the Clean
// Architecture dependency rule) are red, and listed under the graph with the line that caused them and why it matters.
// The learner can edit the code (or paste their own) and redraw.
//
//   "archgraph": { "files": [{ "path": "Shop.Domain/Order.cs", "code": [...] }]  or  "code": [... "// File: X.cs" markers ...],
//                  "layers": ["Web", "Infrastructure", "Application", "Domain"], "rules": { "Domain": [] }, "map": { "Shop.Sales": "Sales" },
//                  "title": "optional", "note": "optional Markdown", "focus": "Order", "expect": 2 }
import { h, md, inline, highlight, api } from './util.js';
import { createEditor } from './editor.js';
import { dddViz } from './dddviz.js';

/** The architecture topic's learn-card visuals (one line in steps.js learn()): "archgraph" and "dddviz". */
export const archVisuals = step => (step.archgraph || step.dddviz) ? [step.archgraph && archGraph(step.archgraph), step.dddviz && dddViz(step.dddviz)] : null;

/** replaceChildren that skips empty parts (null, false, 0) and flattens lists, like h() does. */
const fill = (el, ...kids) => el.replaceChildren(...kids.flat(Infinity).filter(k => k != null && k !== false && k !== 0 && k !== ''));

const SVGNS = 'http://www.w3.org/2000/svg';
const s = (tag, attrs = {}, ...kids) => {
  const el = document.createElementNS(SVGNS, tag);
  for (const [k, v] of Object.entries(attrs)) if (v != null) el.setAttribute(k, v);
  for (const k of kids.flat()) if (k != null) el.append(k instanceof Node ? k : document.createTextNode(String(k)));
  return el;
};
const lines = v => (Array.isArray(v) ? v.join('\n') : String(v ?? ''));

const KIND_WORD = {
  inherits: 'inherits from / implements', attribute: 'is decorated with', field: 'has a field or property of',
  parameter: 'takes a parameter of', returns: 'returns', creates: 'creates', calls: 'calls', uses: 'uses',
};
const BOX_W = 156, BOX_H = 40, GAP_X = 18, GAP_Y = 22, BAND_PAD = 16, LABEL_W = 118, PER_ROW = 5, FW_W = 150;

/** Sources from the card: a list of { path, code } with the code as one string. */
function sourcesOf(card) {
  if (card.files?.length) return card.files.map(f => ({ path: f.path, code: lines(f.code) }));
  return [{ path: 'Program.cs', code: lines(card.code) }];
}

export function archGraph(card) {
  const original = sourcesOf(card);
  let files = original.map(f => ({ ...f }));
  const splitCode = !card.files?.length;           // one text with "// File:" markers: edited as one text
  const graphBox = h('div.ag-graph', h('div.muted.small', 'Compiling the code and reading its dependencies…'));
  const detail = h('div.ag-detail', h('div.muted.small', 'Click a type or an arrow to see where the dependency comes from.'));
  const summary = h('div.ag-summary');
  const listBox = h('div.ag-lists');
  const editBox = h('div.ag-edit', { hidden: true });
  const editBtn = h('button.mini', { type: 'button', onclick: () => toggleEdit() }, '✎ Edit the code');
  let data = null, selected = null, editors = [];

  async function draw() {
    try {
      const req = { layers: card.layers, rules: card.rules, map: card.map };
      if (splitCode) req.code = files[0].code; else req.files = files;
      data = await api('archgraph', req);
    } catch {
      fill(graphBox, h('div.diag.error', 'Could not reach the dojo server. Is it still running?'));
      return;
    }
    if (data.error) { fill(graphBox, h('div.diag.error', data.error)); fill(summary); fill(listBox); return; }
    render();
  }

  function render() {
    const { nodes, edges, frameworks, cycles, diagnostics } = data;
    const bad = edges.filter(e => e.violation);
    fill(summary, 
      chip(`${nodes.length} types`), chip(`${edges.length} dependencies`),
      chip(bad.length ? `${bad.length} rule violation${bad.length > 1 ? 's' : ''}` : 'No violations', bad.length ? 'bad' : 'good'),
      cycles.length && chip(`Cycle: ${cycles.join(', ')}`, 'bad'),
      diagnostics.length && chip(`${diagnostics.length} compile error${diagnostics.length > 1 ? 's' : ''}`, 'warn'));
    fill(graphBox, svgGraph(nodes, edges, frameworks));
    fill(listBox, 
      diagnostics.length ? h('div.ag-diags', h('div.ag-h', 'Compile errors (the graph shows what could be bound)'),
        diagnostics.map(d => h('div.diag.error.small', `${d.file} line ${d.line}: ${d.id} ${d.message}`))) : null,
      h('div.ag-viol', h('div.ag-h', bad.length ? 'Dependency rule violations' : 'Dependency rule'),
        bad.length ? bad.map(e => violationRow(e)) : h('div.muted.small', 'Every arrow points the way the rules allow.')),
      projectRefs());
    if (selected) select(selected.type, selected.id, false);
    else if (card.focus) { const n = nodes.find(x => x.name === card.focus || x.id === card.focus); if (n) select('node', n.id, false); }
  }

  const chip = (text, tone = '') => h(`span.ag-chip${tone ? '.' + tone : ''}`, text);
  const nameOf = id => (id.startsWith('fw:') ? id.slice(3) : data.nodes.find(n => n.id === id)?.name ?? id);
  const layerOf = id => (id.startsWith('fw:') ? 'Frameworks' : data.nodes.find(n => n.id === id)?.layer ?? '');

  function violationRow(e) {
    return h('button.ag-vrow', { type: 'button', onclick: () => select('edge', key(e)) },
      h('div.ag-vhead', h('b', nameOf(e.from)), h('span.ag-arrow', '→'), h('b', nameOf(e.to)),
        h('span.muted.small', ` ${layerOf(e.from)} → ${layerOf(e.to)} · ${e.file}:${e.line}`)),
      h('code.ag-vcode', { html: highlight(e.text, 'csharp') }),
      h('div.small.ag-why', e.why));
  }

  /** The project references this code needs, layer by layer: what the .csproj files would have to say. */
  function projectRefs() {
    const byFrom = new Map();
    for (const l of data.links) (byFrom.get(l.from) || byFrom.set(l.from, []).get(l.from)).push(l);
    const rows = data.layers.filter(l => data.nodes.some(n => n.layer === l)).map(layer => {
      const out = (byFrom.get(layer) || []).filter(l => !data.frameworks.includes(l.to));
      const fws = (byFrom.get(layer) || []).filter(l => data.frameworks.includes(l.to));
      return h('div.ag-ref',
        h('span.ag-ref-from', layer),
        h('span.ag-ref-to', out.length ? out.map(l => h(`span.ag-pill${l.violation ? '.bad' : ''}`, `${l.to} (${l.count})`)) : h('span.muted.small', 'nothing in the solution'),
          fws.map(l => h(`span.ag-pill.fw${l.violation ? '.bad' : ''}`, l.to))));
    });
    return h('div.ag-refs', h('div.ag-h', 'References each layer needs', h('span.muted.small', ' (as project references and packages)')), rows,
      data.cycles.length ? h('div.small.ag-cycle', `${data.cycles.join(', ')}: each side uses the other, so they could not be separate projects (.NET refuses circular project references).`) : null);
  }

  const key = e => `${e.from}|${e.to}`;

  function svgGraph(nodes, edges, frameworks) {
    const bands = data.layers.filter(l => nodes.some(n => n.layer === l));
    const pos = new Map();
    let y = 8;
    const bandRects = [];
    const widest = Math.max(1, ...bands.map(l => Math.min(PER_ROW, nodes.filter(n => n.layer === l).length)));
    const innerW = widest * (BOX_W + GAP_X) - GAP_X;
    for (const layer of bands) {
      const inBand = nodes.filter(n => n.layer === layer);
      const rows = Math.ceil(inBand.length / PER_ROW);
      const hgt = rows * (BOX_H + GAP_Y) - GAP_Y + BAND_PAD * 2;
      bandRects.push({ layer, y, hgt });
      inBand.forEach((n, i) => {
        const row = Math.floor(i / PER_ROW), inRow = Math.min(PER_ROW, inBand.length - row * PER_ROW);
        const rowW = inRow * (BOX_W + GAP_X) - GAP_X;
        const x = LABEL_W + (innerW - rowW) / 2 + (i % PER_ROW) * (BOX_W + GAP_X);
        pos.set(n.id, { x, y: y + BAND_PAD + row * (BOX_H + GAP_Y), w: BOX_W, h: BOX_H });
      });
      y += hgt + 10;
    }
    const fwX = LABEL_W + innerW + 54;
    const totalH = Math.max(y, 8 + frameworks.length * (BOX_H + GAP_Y) + 30);
    frameworks.forEach((f, i) => pos.set('fw:' + f, { x: fwX, y: 36 + i * (BOX_H + GAP_Y), w: FW_W, h: BOX_H }));
    const width = fwX + (frameworks.length ? FW_W + 8 : 0);

    const svg = s('svg', { viewBox: `0 0 ${width} ${totalH}`, class: 'ag-svg', role: 'img',
      style: `min-width:${Math.min(560, width)}px;max-width:${Math.round(width * (width < 600 ? 1.6 : 1.15))}px`, /* a small graph is not blown up */ 'aria-label': 'Dependency graph of the code, by layer' });
    svg.append(s('defs', {},
      s('marker', { id: 'ag-arrow', viewBox: '0 0 10 10', refX: 9, refY: 5, markerWidth: 7, markerHeight: 7, orient: 'auto-start-reverse' }, s('path', { d: 'M0,0 L10,5 L0,10 z', class: 'ag-head' })),
      s('marker', { id: 'ag-arrow-bad', viewBox: '0 0 10 10', refX: 9, refY: 5, markerWidth: 7, markerHeight: 7, orient: 'auto-start-reverse' }, s('path', { d: 'M0,0 L10,5 L0,10 z', class: 'ag-head bad' }))));
    for (const b of bandRects) {
      svg.append(s('rect', { x: 2, y: b.y, width: LABEL_W + innerW + 16, height: b.hgt, rx: 12, class: `ag-band ag-band-${bands.indexOf(b.layer) % 6}` }),
        s('text', { x: 16, y: b.y + b.hgt / 2 + 4, class: 'ag-band-label' }, b.layer));
    }
    if (frameworks.length) {
      svg.append(s('rect', { x: fwX - 12, y: 6, width: FW_W + 18, height: totalH - 12, rx: 12, class: 'ag-band ag-band-fw' }),
        s('text', { x: fwX + FW_W / 2, y: 24, class: 'ag-band-label mid' }, 'Frameworks'));
    }

    const edgeLayer = s('g', { class: 'ag-edges' }), badLayer = s('g', { class: 'ag-edges bad' });
    const edgeEls = new Map();
    for (const e of edges) {
      const a = pos.get(e.from), b = pos.get(e.to);
      if (!a || !b) continue;
      // Two types that use each other: draw the two arrows side by side, not on top of each other.
      const off = edges.some(o => o.from === e.to && o.to === e.from) ? (e.from < e.to ? -10 : 10) : 0;
      const path = s('path', { d: route(a, b, e.to.startsWith('fw:'), off), class: `ag-edge${e.violation ? ' bad' : ''}`, 'marker-end': `url(#${e.violation ? 'ag-arrow-bad' : 'ag-arrow'})` });
      const hit = s('path', { d: path.getAttribute('d'), class: 'ag-edge-hit' }, s('title', {}, `${nameOf(e.from)} ${KIND_WORD[e.kind] || 'uses'} ${nameOf(e.to)}`));
      hit.addEventListener('click', ev => { ev.stopPropagation(); select('edge', key(e)); });
      const g = s('g', { 'data-from': e.from, 'data-to': e.to }, path, hit);
      edgeEls.set(key(e), g);
      (e.violation ? badLayer : edgeLayer).append(g);
    }
    svg.append(edgeLayer, badLayer);

    const nodeLayer = s('g', {});
    const box = (id, label, sub, extra) => {
      const p = pos.get(id);
      const g = s('g', { class: `ag-node${extra}`, transform: `translate(${p.x},${p.y})`, tabindex: 0, 'data-id': id },
        s('rect', { width: p.w, height: p.h, rx: 8 }),
        s('text', { x: 10, y: 17, class: 'ag-name' }, label.length > 20 ? label.slice(0, 19) + '…' : label),
        s('text', { x: 10, y: 31, class: 'ag-kind' }, sub), s('title', {}, label));
      g.addEventListener('click', () => select('node', id));
      g.addEventListener('keydown', ev => { if (ev.key === 'Enter' || ev.key === ' ') { ev.preventDefault(); select('node', id); } });
      g.addEventListener('mouseenter', () => hover(id, true));
      g.addEventListener('mouseleave', () => hover(id, false));
      nodeLayer.append(g);
    };
    for (const n of nodes) {
      const hasBad = edges.some(e => e.violation && e.from === n.id);
      box(n.id, n.name, n.kind, hasBad ? ' offender' : '');
    }
    for (const f of frameworks) box('fw:' + f, f, 'framework', ' fw');
    svg.append(nodeLayer);

    function hover(id, on) {
      for (const [, g] of edgeEls) {
        const touches = g.dataset.from === id || g.dataset.to === id;
        g.classList.toggle('lit', on && touches);
        g.classList.toggle('dim', on && !touches);
      }
    }
    svg.lit = (ids, edgeKey) => {
      for (const g of nodeLayer.children) g.classList.toggle('sel', ids.includes(g.dataset.id));
      for (const [k, g] of edgeEls) g.classList.toggle('sel', k === edgeKey || (!edgeKey && ids.length === 1 && (g.dataset.from === ids[0] || g.dataset.to === ids[0])));
    };
    return svg;
  }

  /** A gentle curve between two boxes: down or up between bands, an arc within a band, sideways to a framework. */
  function route(a, b, toFw, off = 0) {
    const cx = r => r.x + r.w / 2 + off, cy = r => r.y + r.h / 2;
    if (toFw) {
      const x1 = a.x + a.w, y1 = cy(a), x2 = b.x, y2 = cy(b);
      return `M${x1},${y1} C${x1 + 60},${y1} ${x2 - 60},${y2} ${x2 - 2},${y2}`;
    }
    if (Math.abs(a.y - b.y) < 1) {
      const x1 = cx(a), x2 = cx(b), y1 = a.y;
      return `M${x1},${y1} C${x1},${y1 - 34} ${x2},${y1 - 34} ${x2},${y1 - 2}`;
    }
    const down = b.y > a.y;
    const x1 = cx(a), y1 = down ? a.y + a.h : a.y, x2 = cx(b), y2 = down ? b.y - 2 : b.y + b.h + 2;
    const m = (y1 + y2) / 2;
    return `M${x1},${y1} C${x1},${m} ${x2},${m} ${x2},${y2}`;
  }

  function select(type, id, scroll = true) {
    selected = { type, id };
    const svg = graphBox.querySelector('svg');
    if (type === 'node') {
      const n = data.nodes.find(x => x.id === id);
      const isFw = id.startsWith('fw:');
      const out = data.edges.filter(e => e.from === id), inc = data.edges.filter(e => e.to === id);
      svg?.lit([id]);
      const dep = (e, other) => h('button.ag-dep', { type: 'button', onclick: () => select('edge', key(e)) },
        h(`span.ag-dot${e.violation ? '.bad' : ''}`), h('b', nameOf(other)), h('span.muted.small', ` ${e.kind}${e.count > 1 ? ` ×${e.count}` : ''} · line ${e.line}`));
      fill(detail, 
        h('div.ag-dhead', h('b', isFw ? id.slice(3) : n.name), h('span.muted.small', isFw ? ' framework' : ` ${n.kind} in ${n.layer} · ${n.file}:${n.line}`)),
        !isFw && h('div.muted.small', n.namespace || '(global namespace)'),
        h('div.ag-h', `Depends on (${out.length})`), out.length ? out.map(e => dep(e, e.to)) : h('div.muted.small', 'Nothing in this code.'),
        h('div.ag-h', `Used by (${inc.length})`), inc.length ? inc.map(e => dep(e, e.from)) : h('div.muted.small', 'Nothing in this code.'));
    } else {
      const e = data.edges.find(x => key(x) === id);
      if (!e) return;
      svg?.lit([e.from, e.to], id);
      fill(detail, 
        h('div.ag-dhead', h('b', nameOf(e.from)), h('span', ` ${KIND_WORD[e.kind] || 'uses'} `), h('b', nameOf(e.to))),
        h('div.muted.small', `${layerOf(e.from)} → ${layerOf(e.to)} · ${e.file} line ${e.line}${e.count > 1 ? ` (and ${e.count - 1} more use${e.count > 2 ? 's' : ''})` : ''}`),
        h('pre.code.ag-snip', h('code', { html: highlight(e.text, 'csharp') })),
        e.violation ? h('div.ag-why.bad', { html: inline(e.why) }) : h('div.ag-why.good.small', 'Allowed: this arrow points the way the rules allow.'));
    }
    if (scroll && window.innerWidth < 900) detail.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
  }

  function toggleEdit() {
    if (!editBox.hidden) { editBox.hidden = true; editBtn.textContent = '✎ Edit the code'; return; }
    editBtn.textContent = 'Hide the code';
    editBox.hidden = false;
    if (editors.length) return;
    const tabs = h('div.ag-tabs');
    const slot = h('div.ag-editor');
    editors = files.map((f, i) => createEditor({ value: f.code, path: f.path, minLines: 8, files: () => files.map((g, j) => ({ path: g.path, code: editors[j]?.value ?? g.code })), onRun: () => redraw() }));
    const show = i => { fill(slot, editors[i].el); [...tabs.children].forEach((t, j) => t.classList.toggle('on', i === j)); };
    files.forEach((f, i) => tabs.append(h('button.ag-tab', { type: 'button', onclick: () => show(i) }, f.path)));
    show(0);
    const redraw = () => { files = files.map((f, i) => ({ ...f, code: editors[i].value })); selected = null; draw(); };
    editBox.append(files.length > 1 ? tabs : null, slot,
      h('div.code-tools',
        h('button.btn.ghost', { type: 'button', onclick: redraw }, '⟳ Redraw the graph'),
        h('button.btn.ghost', { type: 'button', onclick: () => { editors.forEach((ed, i) => { ed.value = original[i].code; }); redraw(); } }, 'Reset'),
        h('span.muted.small', splitCode ? 'Change the code, or paste your own (start each file with a // File: Name.cs line), then redraw.' : 'Change any file, then redraw.')));
  }

  draw();
  return h('div.archgraph',
    h('div.ag-top', h('div', h('span.ag-badge', 'Dependency graph'), card.title && h('b.ag-title', ' ' + card.title)), h('span.spacer'), editBtn),
    card.note && h('div.ag-note', { html: md(card.note) }),
    summary,
    h('div.ag-main', graphBox, detail),
    h('div.ag-legend', h('span', h('i.ag-li'), 'allowed dependency'), h('span', h('i.ag-li.bad'), 'breaks the rule'),
      h('span.muted', 'Arrows point from the type that uses to the type it needs. Hover a type to light up its arrows.')),
    listBox, editBox);
}
