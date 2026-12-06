// Visuals for the gRPC and GraphQL topic (tracks/rpc), on learn cards as "rpcviz" (run for real by server/RpcViz.cs):
//   wire       a message as JSON and its .proto: the bytes protobuf puts on the wire, each tag, varint, length prefix and
//              payload coloured by field and decoded; hover a byte for its bits. "readAs" reads the same bytes with
//              another version of the schema, the way an old client does (unknown fields kept, renamed fields still match).
//   timeline   a real gRPC call (unary, server, client or bidirectional streaming) drawn as a sequence diagram: what the
//              client and the server each saw and when, with the deadline, cancellation and the final status.
//   resolvers  a real Hot Chocolate execution: the response tree with every resolver call, and the SQL each one ran,
//              naive (the N+1 explosion) against DataLoader batching.
import { h, api } from './util.js';

const SVG = 'http://www.w3.org/2000/svg';
const s = (tag, attrs = {}, ...kids) => {
  const el = document.createElementNS(SVG, tag);
  for (const [k, v] of Object.entries(attrs)) if (v != null) el.setAttribute(k, v);
  for (const k of kids.flat()) if (k != null) el.append(k instanceof Node ? k : document.createTextNode(String(k)));
  return el;
};
const put = (el, ...kids) => el.replaceChildren(...kids.flat(Infinity).filter(k => k != null && k !== false && k !== ''));
const lines = v => (Array.isArray(v) ? v.join('\n') : v ?? '');
const fmt = ms => (ms >= 1000 ? `${(ms / 1000).toFixed(2)} s` : ms >= 10 ? `${Math.round(ms)} ms` : `${(+ms).toFixed(1)} ms`);

export function rpcViz(spec) {
  switch (spec?.kind) {
    case 'wire': return wireView(spec);
    case 'timeline': return timelineView(spec);
    case 'resolvers': return resolversView(spec);
    default: return h('div.muted.small', `Unknown rpcviz kind: ${spec?.kind}`);
  }
}

// ------------------------------------------------------------------ protobuf wire format

// One hue per top-level field number, so a field's tag, length and payload read as one block.
const HUES = [212, 160, 275, 32, 345, 190, 95, 15, 245, 125];
const hue = n => HUES[(Math.max(1, n) - 1) % HUES.length];

function wireView(spec) {
  const root = h('div.rpcviz.rv-wire');
  const protoText = lines(spec.proto);
  const jsonText = typeof spec.json === 'string' ? spec.json : JSON.stringify(spec.json, null, 2);
  const jsonIn = h('textarea.mono.rv-json', { value: jsonText, spellcheck: false, rows: Math.min(14, jsonText.split('\n').length + 1), 'aria-label': 'Message as JSON' });
  const protoIn = h('textarea.mono.rv-proto', { value: protoText, spellcheck: false, rows: Math.min(16, protoText.split('\n').length + 1), 'aria-label': '.proto schema' });
  const status = h('span.small.muted');
  const out = h('div.rv-out');
  let timer = null, seq = 0;

  async function encode() {
    const mine = ++seq;
    let json;
    try { json = JSON.parse(jsonIn.value); } catch (e) { status.className = 'small bad'; status.textContent = 'Not valid JSON yet: ' + e.message; return; }
    status.className = 'small muted'; status.textContent = 'Encoding with protoc and Google.Protobuf…';
    let r;
    try { r = await api('rpcviz', { kind: 'wire', proto: protoIn.value, type: spec.type, json, readAs: spec.readAs }); }
    catch { r = { error: 'Could not reach the dojo server.' }; }
    if (mine !== seq) return;
    if (r.error) { status.className = 'small bad'; status.textContent = r.error; return; }
    status.className = 'small muted';
    status.textContent = '';
    put(out, wireResult(r, spec));
  }
  const later = () => { clearTimeout(timer); timer = setTimeout(encode, 450); };
  jsonIn.addEventListener('input', later);
  protoIn.addEventListener('input', later);

  put(root,
    h('div.rv-head', h('b.rv-title', spec.title || 'Protocol Buffers on the wire'), h('span.muted.small', `message ${spec.type}`)),
    spec.caption && h('p.small.muted.rv-caption', spec.caption),
    h('div.rv-inputs',
      h('label.rv-field', h('span.rv-label', 'Message (JSON, as protobuf maps it)'), jsonIn),
      h('details.rv-schema', { open: spec.openProto !== false }, h('summary.rv-label', 'Schema (.proto): edit it and watch the bytes change'), protoIn)),
    status, out);
  encode();
  return root;
}

function wireResult(r, spec) {
  const segs = r.segments || [];
  const bytes = (r.hex.match(/../g) || []).map(x => parseInt(x, 16));
  const detail = h('div.rv-detail');
  const strip = byteStrip(bytes, segs, detail);
  const tree = segTree(segs, strip, detail);
  const ratio = r.jsonSize ? Math.round((1 - r.size / r.jsonSize) * 100) : 0;
  const blocks = [
    h('div.rv-stats',
      h('span', h('b', r.size), ' bytes on the wire'),
      h('span', h('b', r.jsonSize), ' bytes as compact JSON'),
      r.size < r.jsonSize && h('span.good', `${ratio}% smaller`),
      h('span.muted', r.type)),
    h('div.rv-legend',
      h('span', h('i.rv-key.tag'), 'tag: field number and wire type'),
      h('span', h('i.rv-key.len'), 'length prefix'),
      h('span', h('i.rv-key.val'), 'value / payload'),
      h('span', h('i.rv-key.unk'), 'unknown to this schema')),
    strip.el, detail,
    h('div.rv-cols', h('div', h('div.rv-sub', 'Decoded, as a parser reads it'), tree), h('div', h('div.rv-sub', 'Schema'), schemaTable(r.schema, segs))),
  ];
  if (r.readAs) {
    const d2 = h('div.rv-detail');
    const strip2 = byteStrip(bytes, r.readAs.segments, d2);
    const unknown = r.readAs.segments.filter(x => x.unknown && x.role === 'tag');
    blocks.push(h('div.rv-readas',
      h('div.rv-sub', `The same ${r.size} bytes, read by ${r.readAs.label || r.readAs.type}`),
      unknown.length
        ? h('p.small', h('span.warn', `${unknown.length} field${unknown.length > 1 ? 's' : ''} this version does not know (${unknown.map(u => '#' + u.field).join(', ')}). `),
          unknown.length > 1 ? 'The parser skips them by their wire type and keeps their bytes as unknown fields: re-serializing the message writes them back unchanged.' : 'The parser skips it by its wire type and keeps its bytes as an unknown field: re-serializing the message writes it back unchanged.')
        : h('p.small.good', 'Every field number is known to this version: it reads the message without loss.'),
      strip2.el, d2,
      h('div.rv-cols', h('div', segTree(r.readAs.segments, strip2, d2)), h('div', schemaTable(r.readAs.schema, r.readAs.segments)))));
  }
  return blocks;
}

/** The bytes as hex cells, coloured by field, with tags, lengths and payloads told apart. */
function byteStrip(bytes, segs, detail) {
  // The innermost segment that covers each byte (payload containers like "message" and "packed" are only frames).
  const leaf = segs.filter(x => !['message', 'packed'].includes(x.role));
  const owner = bytes.map((_, i) => leaf.filter(x => i >= x.start && i < x.end).sort((a, b) => b.depth - a.depth)[0]);
  const topField = i => { const top = segs.filter(x => i >= x.start && i < x.end && x.depth === 0)[0]; return top ? top.field : 0; };
  const cells = bytes.map((b, i) => {
    const sg = owner[i];
    const cls = !sg ? '' : sg.role === 'tag' ? 'tag' : sg.role === 'len' ? 'len' : 'val';
    return h(`span.rv-byte.${cls || 'none'}${sg?.unknown ? '.unk' : ''}`, {
      style: { '--h': hue(topField(i)) }, tabIndex: 0, title: sg ? `${sg.path}: ${sg.value}` : '',
      onmouseenter: () => select(sg, i), onfocus: () => select(sg, i),
    }, b.toString(16).padStart(2, '0').toUpperCase());
  });
  function select(sg, i) {
    cells.forEach((c, j) => c.classList.toggle('on', !!sg && j >= sg.start && j < sg.end));
    if (!sg) return;
    showDetail(detail, sg, bytes, i);
  }
  const el = h('div.rv-strip', { role: 'list', 'aria-label': 'Encoded bytes' }, cells);
  return { el, select: sg => select(sg, sg.start), cells };
}

function showDetail(detail, sg, bytes, at) {
  const own = bytes.slice(sg.start, sg.end);
  const bitsView = ['tag', 'len', 'varint'].includes(sg.role) && own.length <= 10
    ? h('div.rv-bits', own.map((b, k) => h('span.rv-bitbyte',
        h('span.rv-cont', { title: k < own.length - 1 ? 'top bit 1: another byte follows' : 'top bit 0: last byte' }, (b >> 7).toString()),
        h('span.rv-payload', (b & 0x7f).toString(2).padStart(7, '0')))),
        h('span.muted.small', ' continuation bit, then 7 payload bits (low groups first)'))
    : null;
  const tagSplit = sg.role === 'tag' && own.length === 1
    ? h('div.small.mono', `${own[0].toString(2).padStart(8, '0')} = field ${own[0] >> 3} (bits 7..3) | wire type ${own[0] & 7} (bits 2..0)`)
    : null;
  put(detail,
    h('div.rv-dhead', h('b.mono', sg.path.replace(/^[^.]+\./, '')), h('span.rv-pill', sg.role), sg.unknown && h('span.rv-pill.warn', 'unknown field'),
      h('span.muted.small', `bytes ${sg.start}..${sg.end - 1}`)),
    h('div', sg.value), tagSplit, bitsView, sg.note && h('div.small.muted', sg.note));
}

function segTree(segs, strip, detail) {
  const rows = segs.filter(x => x.role !== 'tag').map(x => {
    const tag = x.path.endsWith(']') ? null : segs.filter(t => t.role === 'tag' && t.path === x.path && t.end <= x.start).sort((a, b) => b.end - a.end)[0];
    const label = x.role === 'len' ? null : x;
    return label && h('div.rv-row' + (x.unknown ? '.unk' : ''), {
      style: { '--h': hue(x.depth === 0 ? x.field : +(x.path.split('.')[1] && segs.find(t => t.depth === 0 && x.start >= t.start && x.start < t.end)?.field || x.field)), paddingLeft: `${8 + x.depth * 16}px` },
      tabIndex: 0, onmouseenter: () => { strip.select(x); }, onfocus: () => strip.select(x), onclick: () => strip.select(x),
    },
      h('span.rv-num', x.path.endsWith(']') ? '' : `#${x.field}`),
      h('span.mono', x.unknown ? `unknown ${x.field}` : x.path.split('.').pop()),
      h('span.rv-wt', ['varint', 'fixed32', 'fixed64'].includes(x.role) ? x.role : x.role === 'message' ? 'LEN · message' : x.role === 'packed' ? 'LEN · packed' : 'LEN · ' + x.role),
      h('span.mono.rv-v', x.role === 'message' ? '{' : x.value),
      h('span.muted.small', `${x.end - (tag ? tag.start : x.start)} B`));
  });
  return h('div.rv-tree', rows);
}

function schemaTable(schema, segs) {
  const present = new Set(segs.filter(x => x.depth === 0 && x.role === 'tag').map(x => x.field));
  return h('table.rv-table', h('tbody', (schema || []).map(f => h('tr' + (present.has(f.number) ? '' : '.absent'),
    h('td.mono', `${f.number}`), h('td.mono.rv-nowrap', f.name), h('td.mono.muted', [f.label, f.type].filter(Boolean).join(' ')),
    h('td.small', present.has(f.number) ? '' : h('span.muted', 'not on the wire'))))));
}

// ------------------------------------------------------------------ gRPC call timeline

const MODES = [['unary', 'Unary'], ['server', 'Server streaming'], ['client', 'Client streaming'], ['bidi', 'Bidirectional']];

function timelineView(spec) {
  const st = { mode: spec.mode || 'unary', messages: spec.messages ?? 3, serverDelayMs: spec.serverDelayMs ?? 40, clientDelayMs: spec.clientDelayMs ?? 40,
    deadlineMs: spec.deadlineMs ?? 0, cancelAfterMs: spec.cancelAfterMs ?? 0, honorCancellation: spec.honorCancellation ?? true,
    failAt: spec.failAt ?? 0, failCode: spec.failCode || 'Unavailable' };
  const root = h('div.rpcviz.rv-timeline');
  const tabs = h('div.rv-tabs');
  const out = h('div.rv-out');
  const status = h('span.small.muted');
  const num = (key, label, max, step = 10) => {
    const input = h('input.mono', { type: 'number', min: 0, max, step, value: st[key], 'aria-label': label,
      onchange: e => { st[key] = Math.max(0, Math.min(max, Number(e.target.value) || 0)); } });
    return h('label.rv-ctl', h('span', label), input);
  };
  const honor = h('input', { type: 'checkbox', checked: st.honorCancellation, onchange: e => { st.honorCancellation = e.target.checked; } });
  const draw = () => put(tabs, MODES.map(([id, label]) => h('button.mini' + (st.mode === id ? '.on' : ''), { type: 'button', onclick: () => { st.mode = id; draw(); run(); } }, label)));
  async function run(fresh = true) {
    status.textContent = 'Running a real gRPC call over HTTP/2…';
    let r;
    try { r = await api('rpcviz', { kind: 'timeline', ...st, ...(fresh ? { fresh: true } : {}) }); } catch { r = { error: 'Could not reach the dojo server.' }; }
    status.textContent = '';
    if (r.error) { put(out, h('div.bad.small', r.error)); return; }
    put(out, sequence(r));
  }
  draw();
  put(root,
    h('div.rv-head', h('b.rv-title', spec.title || 'A gRPC call, recorded'), h('span.muted.small', 'grpc-dotnet client and server, HTTP/2 on loopback')),
    spec.caption && h('p.small.muted.rv-caption', spec.caption),
    tabs,
    h('div.rv-ctls',
      num('messages', 'messages', 8, 1), num('serverDelayMs', 'server work per reply (ms)', 1500), num('clientDelayMs', 'client gap between sends (ms)', 1500),
      num('deadlineMs', 'deadline (ms, 0 = none)', 3000), num('cancelAfterMs', 'client cancels after (ms, 0 = never)', 3000),
      h('label.rv-ctl.rv-check', honor, h('span', 'server passes context.CancellationToken on')),
      h('button.btn.primary.small', { type: 'button', onclick: () => run() }, '▶ Run the call')),
    status, out);
  run(false);
  return root;
}

function sequence(r) {
  const ev = r.events || [];
  const tEnd = Math.max(r.clientEndMs || 0, r.serverEndMs || 0, ...ev.map(e => e.t), r.deadlineMs || 0, r.cancelAfterMs || 0, 1);
  const W = 880, top = 34, rowH = 22, cx = 255, sx = W - 255;
  // Time runs down the page, but every event also gets its own row so nothing overlaps: y = max(time scale, previous + row).
  const scale = Math.max(0.35, Math.min(2.2, (ev.length * rowH * 1.25) / tEnd));
  const ys = [];
  ev.forEach((e, i) => { const y = top + e.t * scale; ys.push(Math.max(y, i ? ys[i - 1] + rowH : top)); });
  const yAt = t => { // a time between events: interpolate on the stretched axis
    let prev = { t: 0, y: top };
    for (let i = 0; i < ev.length; i++) { if (ev[i].t >= t) { const a = prev, b = { t: ev[i].t, y: ys[i] }; return a.y + (b.y - a.y) * ((t - a.t) / Math.max(b.t - a.t, 0.001)); } prev = { t: ev[i].t, y: ys[i] }; }
    return prev.y + (t - prev.t) * scale;
  };
  const H = Math.max(...ys, yAt(tEnd)) + 46;
  const g = s('svg', { viewBox: `0 0 ${W} ${H}`, class: 'rv-seq', role: 'img', 'aria-label': 'Sequence diagram of the call' });
  g.append(s('defs', {}, s('marker', { id: 'rv-arrow', viewBox: '0 0 10 10', refX: 9, refY: 5, markerWidth: 7, markerHeight: 7, orient: 'auto-start-reverse' }, s('path', { d: 'M0,0 L10,5 L0,10 z', class: 'rv-arrowhead' }))));
  g.append(s('text', { x: cx, y: 18, class: 'rv-lane-title', 'text-anchor': 'middle' }, 'Client (GrpcChannel)'));
  g.append(s('text', { x: sx, y: 18, class: 'rv-lane-title', 'text-anchor': 'middle' }, 'Server (Kestrel + your service)'));
  g.append(s('line', { x1: cx, y1: top - 6, x2: cx, y2: H - 30, class: 'rv-lane' }));
  g.append(s('line', { x1: sx, y1: top - 6, x2: sx, y2: H - 30, class: 'rv-lane' }));
  // Deadline and cancellation as lines across both lanes.
  if (r.deadlineMs > 0) { const y = yAt(r.deadlineMs); g.append(s('line', { x1: 40, y1: y, x2: W - 40, y2: y, class: 'rv-deadline' }), s('text', { x: W / 2, y: y - 4, class: 'rv-mark bad', 'text-anchor': 'middle' }, `deadline ${r.deadlineMs} ms`)); }
  if (r.cancelAfterMs > 0) { const y = yAt(r.cancelAfterMs); g.append(s('line', { x1: 40, y1: y, x2: W - 40, y2: y, class: 'rv-cancel' }), s('text', { x: W / 2, y: y - 4, class: 'rv-mark warn', 'text-anchor': 'middle' }, `client cancels at ${r.cancelAfterMs} ms`)); }
  // Messages: a send on one side and the matching receive on the other, joined by an arrow.
  const used = new Set();
  ev.forEach((e, i) => {
    if (e.kind !== 'send') return;
    const j = ev.findIndex((x, k) => k > i && !used.has(k) && x.kind === 'recv' && x.side !== e.side && x.seq === e.seq);
    const fromX = e.side === 'client' ? cx : sx, toX = e.side === 'client' ? sx : cx;
    if (j < 0) { g.append(s('line', { x1: fromX, y1: ys[i], x2: (fromX + toX) / 2, y2: ys[i] + 8, class: 'rv-msg lost' })); return; }
    used.add(j);
    g.append(s('line', { x1: fromX, y1: ys[i], x2: toX + (toX > fromX ? -4 : 4), y2: ys[j], class: `rv-msg ${e.side}`, 'marker-end': 'url(#rv-arrow)' }));
  });
  // Start: the HEADERS frame.
  const start = ev.findIndex(e => e.side === 'client' && e.kind === 'start');
  const arrive = ev.findIndex(e => e.side === 'server' && e.kind === 'start');
  if (start >= 0 && arrive >= 0) g.append(s('line', { x1: cx, y1: ys[start], x2: sx - 4, y2: ys[arrive], class: 'rv-msg headers', 'marker-end': 'url(#rv-arrow)' }));
  // Server work bars.
  ev.forEach((e, i) => {
    if (e.side !== 'server' || e.kind !== 'work') return;
    const next = ev.findIndex((x, k) => k > i && x.side === 'server' && x.kind !== 'work' && x.kind !== 'cancel');
    const y2 = next >= 0 ? ys[next] : ys[i] + rowH;
    g.append(s('rect', { x: sx - 5, y: ys[i], width: 10, height: Math.max(4, y2 - ys[i]), rx: 2, class: 'rv-work' }));
  });
  // Every event as a dot and a label on its own side.
  ev.forEach((e, i) => {
    const x = e.side === 'client' ? cx : sx;
    const left = e.side === 'client';
    const cls = `rv-ev ${e.kind}`;
    g.append(s('circle', { cx: x, cy: ys[i], r: e.kind === 'status' || e.kind === 'cancel' ? 5 : 3.5, class: cls }));
    g.append(s('text', { x: left ? x - 10 : x + 10, y: ys[i] + 4, class: `rv-evtext ${e.kind}`, 'text-anchor': left ? 'end' : 'start' },
      clip(e.text, 34)));
    g.append(s('text', { x: left ? x + 8 : x - 8, y: ys[i] + 4, class: 'rv-time', 'text-anchor': left ? 'start' : 'end' }, fmt(e.t)));
  });
  const ok = r.status === 'OK';
  const wasted = (r.serverEndMs || 0) - (r.clientEndMs || 0);
  return [
    h('div.rv-stats',
      h('span', 'status ', h(`b.${ok ? 'good' : 'bad'}`, statusName(r.status)), r.detail && h('span.muted', ` (${r.detail})`)),
      h('span', 'client done at ', h('b', fmt(r.clientEndMs))),
      r.serverEndMs > 0 && h('span', 'server done at ', h('b', fmt(r.serverEndMs))),
      wasted > 20 && h('span.warn', `the server kept working ${fmt(wasted)} after the client had given up`)),
    h('div.rv-seqwrap', g),
    h('details.rv-log', h('summary.small', `All ${ev.length} events, as recorded`),
      h('table.rv-table', h('tbody', ev.map(e => h('tr', h('td.mono.muted', fmt(e.t)), h('td', e.side), h('td.mono', e.text)))))),
  ];
}

const clip = (t, n) => (t.length > n ? t.slice(0, n - 1) + '…' : t);
const STATUS = { OK: 'OK', DeadlineExceeded: 'DEADLINE_EXCEEDED', Cancelled: 'CANCELLED', Unavailable: 'UNAVAILABLE', InvalidArgument: 'INVALID_ARGUMENT', NotFound: 'NOT_FOUND', Internal: 'INTERNAL', ResourceExhausted: 'RESOURCE_EXHAUSTED', PermissionDenied: 'PERMISSION_DENIED', Unauthenticated: 'UNAUTHENTICATED', FailedPrecondition: 'FAILED_PRECONDITION', Aborted: 'ABORTED', Unimplemented: 'UNIMPLEMENTED', AlreadyExists: 'ALREADY_EXISTS' };
const statusName = x => STATUS[x] || x;

// ------------------------------------------------------------------ GraphQL resolvers and the N+1 problem

function resolversView(spec) {
  const root = h('div.rpcviz.rv-resolvers');
  const q = lines(spec.query);
  const queryIn = h('textarea.mono.rv-query', { value: q, spellcheck: false, rows: Math.min(14, q.split('\n').length + 1), 'aria-label': 'GraphQL query' });
  let mode = spec.mode || 'naive';
  const tabs = h('div.rv-tabs');
  const out = h('div.rv-out');
  const compare = h('div.rv-compare');
  const status = h('span.small.muted');
  const results = {};
  const draw = () => put(tabs,
    h('button.mini' + (mode === 'naive' ? '.on' : ''), { type: 'button', onclick: () => { mode = 'naive'; draw(); show(); } }, 'Naive resolvers'),
    h('button.mini' + (mode === 'dataloader' ? '.on' : ''), { type: 'button', onclick: () => { mode = 'dataloader'; draw(); show(); } }, 'With DataLoader'));
  async function runBoth() {
    status.textContent = 'Executing on a real Hot Chocolate server over SQLite…';
    for (const m of ['naive', 'dataloader']) {
      try { results[m] = await api('rpcviz', { kind: 'resolvers', query: queryIn.value, mode: m }); } catch { results[m] = { error: 'Could not reach the dojo server.' }; }
    }
    status.textContent = '';
    show();
  }
  function show() {
    const a = results.naive, b = results.dataloader;
    if (a && b && !a.error && !b.error) {
      const max = Math.max(a.sql.length, b.sql.length, 1);
      put(compare,
        countBar('Naive resolvers', a.sql.length, max, 'bad', a.totalMs),
        countBar('With DataLoader', b.sql.length, max, 'good', b.totalMs));
    } else put(compare);
    const r = results[mode];
    if (!r) return;
    if (r.error) { put(out, h('div.bad.small', r.error)); return; }
    put(out, resolverResult(r));
  }
  draw();
  put(root,
    h('div.rv-head', h('b.rv-title', spec.title || 'Resolvers at work'), h('span.muted.small', 'Hot Chocolate 16 · SQLite · every resolver and SQL command recorded')),
    spec.caption && h('p.small.muted.rv-caption', spec.caption),
    h('div.rv-qrow', h('label.rv-field', h('span.rv-label', 'Query'), queryIn), h('div.rv-qside', compare,
      h('button.btn.primary.small', { type: 'button', onclick: runBoth }, '▶ Execute'))),
    tabs, status, out);
  runBoth();
  return root;
}

function countBar(label, n, max, tone, ms) {
  return h('div.rv-count', h('div.rv-count-label', label, h('span.muted.small', ` · ${fmt(ms)}`)),
    h('div.rv-count-track', h(`div.rv-count-bar.${tone}`, { style: { width: `${Math.max(3, (n / max) * 100)}%` } })),
    h(`b.rv-count-n.${tone}`, `${n} SQL quer${n === 1 ? 'y' : 'ies'}`));
}

function resolverResult(r) {
  const fields = r.fields || [], sql = r.sql || [];
  const errors = r.result?.errors || [];
  const resolvers = fields.filter(f => !f.trivial);
  const trivial = fields.length - resolvers.length;
  // The tree of list/object fields, nested by path ("authors[0].books[1].reviews").
  const byPath = new Map(resolvers.map(f => [f.path, f]));
  const kids = new Map();
  for (const f of resolvers) {
    let p = f.path, parent = null;
    while ((p = p.includes('.') ? p.slice(0, p.lastIndexOf('.')) : '')) { const base = p.replace(/\[\d+\]$/, ''); if (byPath.has(p)) { parent = p; break; } if (byPath.has(base)) { parent = base; break; } }
    (kids.get(parent) || kids.set(parent, []).get(parent)).push(f);
  }
  const sqlBy = new Map();
  for (const q of sql) (sqlBy.get(q.by) || sqlBy.set(q.by, []).get(q.by)).push(q);
  const t1 = Math.max(r.totalMs || 0, ...sql.map(q => q.end), ...fields.map(f => f.end), 1);
  const node = (f, depth, parent = '') => {
    const mine = sqlBy.get(f.path) || [];
    const short = f.path.replace(/^.*?([^.]+)$/, '$1');
    return [h('div.rv-node', { style: { paddingLeft: `${6 + depth * 18}px` } },
      h('span.mono', parent && f.path.startsWith(parent) ? f.path.slice(parent.length) : short),
      h('span.rv-coord.muted.small', f.coord),
      mine.length > 0 && h('span.rv-pill.sql', `${mine.length} SQL`),
      h('span.rv-bartrack', h('span.rv-bar', { style: { left: `${(f.start / t1) * 100}%`, width: `${Math.max(0.6, ((f.end - f.start) / t1) * 100)}%` } })),
      h('span.muted.small.mono', fmt(f.end - f.start))),
    ...(kids.get(f.path) || []).map(k => node(k, depth + 1, f.path))];
  };
  const shapes = new Map();
  for (const q of sql) { const shape = q.text.replace(/\b\d+\b/g, '?').replace(/\(\?(, \?)*\)/, '(…)'); shapes.set(shape, (shapes.get(shape) || 0) + 1); }
  const repeated = [...shapes].filter(([, n]) => n > 1);
  return [
    errors.length > 0 && h('div.bad.small', errors.map(e => e.message).join(' · ')),
    h('div.rv-stats',
      h('span', h('b', resolvers.length), ' resolver calls that load data'),
      h('span', h('b', trivial), ' property reads'),
      h('span', h('b.' + (sql.length > 4 ? 'bad' : 'good'), sql.length), ' SQL commands'),
      repeated.length > 0 && h('span.warn', `${repeated.reduce((a, [, n]) => a + n, 0)} of them are the same query with a different id: N+1`)),
    h('div.rv-cols.rv-cols-wide',
      h('div', h('div.rv-sub', 'Resolver tree (by response path) and when each one ran'), h('div.rv-tree', (kids.get(null) || []).map(f => node(f, 0)))),
      h('div', h('div.rv-sub', 'SQL the resolvers sent to the database'),
        h('div.rv-sql', sql.map(q => h('div.rv-sqlrow' + (shapes.get(q.text.replace(/\b\d+\b/g, '?').replace(/\(\?(, \?)*\)/, '(…)')) > 1 ? '.dup' : ''),
          h('span.rv-num', q.id), h('code.mono', q.text),
          h('span.muted.small', q.by.includes('DataLoader') ? `${q.by}, ${q.keys} keys` : q.by),
          h('span.rv-bartrack', h('span.rv-bar.sql', { style: { left: `${(q.start / t1) * 100}%`, width: `${Math.max(0.6, ((q.end - q.start) / t1) * 100)}%` } }))))))),
    h('details.rv-log', h('summary.small', 'The response JSON'), h('pre.code', h('code', JSON.stringify(r.result, null, 2)))),
  ];
}
