// The commit graph on Git learn cards ("gitgraph", checked by server/GitGraph.cs): the history drawn the way
// `git log --graph --oneline --all` and every Git GUI draw it (newest on top, one lane per line of work, branch and
// tag labels on the commit they point at), as a series of frames: before a command, and after it. What a command
// creates is marked "new"; what it leaves behind without a branch stays visible, faded, as the reflog would still
// find it. Frames can also carry bisect marks (good, bad, testing, skip: the commits no longer suspect are dimmed)
// and the reflog lines of that moment.
//
// { "type": "learn", ..., "gitgraph": {
//     "commits": [ { "id": "a1b2c3d", "parents": [], "msg": "Start the service", "author": "Priya Shah" },
//                  { "id": "9f8e7d6", "parents": ["a1b2c3d"], "msg": "Add zones", "from": "1234abc" } ],   // oldest first
//     "frames": [ { "title": "Before", "refs": { "main": "9f8e7d6", "origin/main": "a1b2c3d" }, "tags": { "v1.0": "a1b2c3d" },
//                   "head": "main",                       // a branch name, or a commit id (detached HEAD)
//                   "cmd": "git rebase main",             // the command that led to this frame
//                   "note": "Markdown-ish sentence under the graph.",
//                   "dangling": ["1234abc"],              // tips no ref reaches any more (drawn faded, with their ancestors)
//                   "marks": { "a1b2c3d": "good", "9f8e7d6": "bad" },   // bisect: good | bad | test | skip
//                   "reflog": ["9f8e7d6 HEAD@{0}: commit: Add zones"] } ] } }
import { h, inline } from './util.js';

const NS = 'http://www.w3.org/2000/svg';
const S = (tag, attrs = {}) => {
  const e = document.createElementNS(NS, tag);
  for (const [k, v] of Object.entries(attrs)) if (v != null && v !== false) e.setAttribute(k, v);
  return e;
};
const ROW = 30, LANE = 18, PAD = 14, DOT = 5;
const LANES = ['#36b3ff', '#22c98a', '#e8956b', '#c9a0f2', '#ffb020', '#f27f79', '#4fd1b8'];
const MARKS = { good: 'good', bad: 'bad', test: 'testing', skip: 'skip' };

/** Every commit reachable from the given tips (the tips included). */
function closure(byId, tips) {
  const seen = new Set();
  const todo = [...tips];
  while (todo.length) {
    const id = todo.pop();
    if (seen.has(id) || !byId.has(id)) continue;
    seen.add(id);
    todo.push(...byId.get(id).parents);
  }
  return seen;
}

/** What one frame shows: its rows (newest first) with a lane each, and the edges between them. Exported for tests. */
export function layout(spec, frame) {
  const byId = new Map(spec.commits.map(c => [c.id, { ...c, parents: c.parents || [] }]));
  const tips = [...Object.values(frame.refs || {}), ...Object.values(frame.tags || {})];
  if (frame.head && byId.has(frame.head)) tips.push(frame.head);
  const reachable = closure(byId, tips);
  const dangling = new Set([...closure(byId, frame.dangling || [])].filter(id => !reachable.has(id)));
  const rows = spec.commits.filter(c => reachable.has(c.id) || dangling.has(c.id)).reverse().map(c => byId.get(c.id));
  const rowOf = new Map(rows.map((c, i) => [c.id, i]));
  const lanes = [];           // lanes[i] = the commit id that lane is waiting for, or null when free
  const edges = [];
  let width = 1;
  const free = () => { const i = lanes.indexOf(null); if (i >= 0) return i; lanes.push(null); return lanes.length - 1; };
  for (const c of rows) {
    let col = lanes.indexOf(c.id);
    if (col < 0) col = free();
    for (let i = 0; i < lanes.length; i++) if (lanes[i] === c.id) lanes[i] = null;   // every lane waiting for it ends here
    c.col = col;
    c.parents.forEach((p, k) => {
      if (!rowOf.has(p)) return;
      let lane = lanes.indexOf(p);
      if (lane < 0) {
        lane = k === 0 && lanes[col] == null ? col : free();
        lanes[lane] = p;
      }
      edges.push({ from: c.id, to: p, lane, gone: dangling.has(c.id) });
    });
    width = Math.max(width, lanes.length);
  }
  for (const e of edges) { e.r1 = rowOf.get(e.from); e.c1 = byId.get(e.from).col; e.r2 = rowOf.get(e.to); e.c2 = byId.get(e.to).col; }
  return { rows, edges, width, reachable, dangling, byId };
}

/** Bisect: the commits that can still be the first bad one (ancestors of a bad commit that no good commit contains). */
export function suspects(byId, marks) {
  const bad = Object.keys(marks || {}).filter(id => marks[id] === 'bad');
  if (!bad.length) return null;
  const good = closure(byId, Object.keys(marks).filter(id => marks[id] === 'good'));
  let set = null;
  for (const b of bad) {
    const anc = closure(byId, [b]);
    set = set ? new Set([...set].filter(id => anc.has(id))) : anc;
  }
  return new Set([...set].filter(id => !good.has(id)));
}

const X = col => PAD + col * LANE;
const Y = row => row * ROW + ROW / 2;

function edgePath(e) {
  const x1 = X(e.c1), y1 = Y(e.r1), x2 = X(e.c2), y2 = Y(e.r2), xl = X(e.lane);
  const bend = (ax, ay, bx, by) => `C${ax},${ay + ROW * 0.6} ${bx},${by - ROW * 0.6} ${bx},${by}`;
  if (x1 === x2 && xl === x1) return `M${x1},${y1} L${x2},${y2}`;
  if (e.r2 - e.r1 === 1) return `M${x1},${y1} ${bend(x1, y1, x2, y2)}`;
  let d = `M${x1},${y1} `;
  d += xl === x1 ? `L${xl},${y1 + ROW} ` : `${bend(x1, y1, xl, y1 + ROW)} `;
  d += `L${xl},${y2 - ROW} `;
  d += xl === x2 ? `L${x2},${y2}` : bend(xl, y2 - ROW, x2, y2);
  return d;
}

function frameView(spec, index) {
  const frame = spec.frames[index];
  const { rows, edges, width, dangling, byId } = layout(spec, frame);
  const before = index > 0 ? layout(spec, spec.frames[index - 1]) : null;
  const isNew = id => before && !dangling.has(id) && !before.reachable.has(id) && !before.dangling.has(id);
  const sus = suspects(byId, frame.marks);
  const gw = PAD * 2 + (width - 1) * LANE;

  const svg = S('svg', { class: 'gg-svg', width: gw, height: rows.length * ROW, viewBox: `0 0 ${gw} ${rows.length * ROW}`, 'aria-hidden': 'true' });
  for (const e of edges) {
    svg.append(S('path', { d: edgePath(e), class: `gg-edge${e.gone ? ' gone' : ''}`, stroke: e.gone ? null : LANES[e.lane % LANES.length] }));
  }
  const headId = frame.head && (frame.refs?.[frame.head] ?? (byId.has(frame.head) ? frame.head : null));
  for (const [i, c] of rows.entries()) {
    const gone = dangling.has(c.id);
    const colour = gone ? null : LANES[c.col % LANES.length];
    if (c.id === headId) svg.append(S('circle', { cx: X(c.col), cy: Y(i), r: DOT + 4, class: 'gg-head-ring' }));
    svg.append(S('circle', {
      cx: X(c.col), cy: Y(i), r: DOT, class: `gg-dot${gone ? ' gone' : ''}${c.parents.length > 1 ? ' merge' : ''}`,
      fill: gone || c.parents.length > 1 ? null : colour, stroke: colour,
    }));
  }

  const labelsFor = id => {
    const out = [];
    const detached = frame.head && byId.has(frame.head) && !(frame.refs && frame.head in frame.refs);
    if (detached && frame.head === id) out.push(h('span.gg-ref.head', 'HEAD'));
    for (const [name, at] of Object.entries(frame.refs || {})) {
      if (at !== id) continue;
      const remote = /^(origin|upstream)\//.test(name);
      out.push(h(`span.gg-ref.${remote ? 'remote' : 'branch'}${frame.head === name ? '.current' : ''}`,
        frame.head === name && h('span.gg-headptr', 'HEAD → '), name));
    }
    for (const [name, at] of Object.entries(frame.tags || {})) if (at === id) out.push(h('span.gg-ref.tag', 'tag: ' + name));
    return out;
  };

  const list = h('div.gg-rows', { style: `padding-left:${gw}px` });
  const rowEls = new Map();
  for (const c of rows) {
    const gone = dangling.has(c.id);
    const mark = frame.marks?.[c.id];
    const dim = sus && !sus.has(c.id) && !mark;
    const row = h(`div.gg-row${gone ? '.gone' : ''}${isNew(c.id) ? '.new' : ''}${dim ? '.dim' : ''}${mark ? '.mark-' + mark : ''}`,
      h('code.gg-id', c.id.slice(0, 7)),
      mark && h(`span.gg-mark.${mark}`, MARKS[mark] || mark),
      labelsFor(c.id),
      h('span.gg-msg', c.msg),
      isNew(c.id) && h('span.gg-tag.new', c.from ? `new: copy of ${c.from.slice(0, 7)}` : 'new'),
      gone && h('span.gg-tag.gone', 'no branch: reflog only'),
      c.author && h('span.gg-author', c.author));
    if (c.from) {
      row.addEventListener('mouseenter', () => rowEls.get(c.from)?.classList.add('src'));
      row.addEventListener('mouseleave', () => rowEls.get(c.from)?.classList.remove('src'));
    }
    rowEls.set(c.id, row);
    list.append(row);
  }

  let verdict = null;
  if (sus) {
    const n = sus.size;
    verdict = h('div.gg-bisect', n > 1
      ? `${n} commits can still be the first bad one: about ${Math.ceil(Math.log2(n))} more test${Math.ceil(Math.log2(n)) === 1 ? '' : 's'}.`
      : n === 1 ? `One suspect left: ${[...sus][0].slice(0, 7)} is the first bad commit.` : 'No suspects left.');
  }

  return h('div.gg-frame',
    frame.cmd && h('div.gg-cmd', h('span.gg-prompt', '$ '), [].concat(frame.cmd).join('\n$ ')),
    h('div.gg-graph', svg, list),
    verdict,
    frame.reflog?.length && h('div.gg-reflog', h('div.gg-reflog-head', frame.reflogTitle || 'git reflog'),
      h('pre', frame.reflog.map(line => {
        const m = /^([0-9a-f]{7,40})\s(.*)$/.exec(line);
        return h('div', m ? [h('span.gg-id', m[1]), ' ' + m[2]] : line);
      }))),
    frame.note && h('div.gg-note', { html: inline(frame.note) }));
}

export function gitGraph(spec) {
  const frames = spec?.frames || [];
  if (!frames.length || !Array.isArray(spec.commits)) return h('div.muted.small', 'gitgraph: nothing to draw');
  let at = 0;
  const body = h('div.gg-body');
  const tabs = h('div.gg-tabs', { role: 'tablist' });
  const prev = h('button.mini', { type: 'button', onclick: () => show(at - 1) }, '‹ Back');
  const next = h('button.mini', { type: 'button', onclick: () => show(at + 1) }, 'Next ›');
  function show(i) {
    at = Math.max(0, Math.min(frames.length - 1, i));
    body.replaceChildren(frameView(spec, at));
    [...tabs.children].forEach((b, k) => { b.classList.toggle('on', k === at); b.setAttribute('aria-selected', k === at); });
    prev.disabled = at === 0;
    next.disabled = at === frames.length - 1;
  }
  frames.forEach((f, i) => tabs.append(h('button.gg-tab', { type: 'button', role: 'tab', onclick: () => show(i) }, f.title || `Step ${i + 1}`)));
  const root = h('div.gitgraph',
    h('div.gg-head', tabs, frames.length > 1 && h('div.gg-nav', prev, next)),
    body,
    h('div.gg-legend.muted.small',
      h('span', h('i.gg-key.branch'), 'branch'), h('span', h('i.gg-key.remote'), 'remote-tracking'), h('span', h('i.gg-key.tag'), 'tag'),
      h('span', h('i.gg-key.newc'), 'created by the command'), h('span', h('i.gg-key.gonec'), 'unreachable, still in the reflog')));
  show(0);
  return root;
}
