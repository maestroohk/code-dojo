// Visuals for the AI topic (tracks/ai), on learn cards as "aiviz" (checked by server/AiViz.cs), and under the results of an
// Anthropic code step (every call the learner's real SDK code made to the fake API, CSharpRunner.Ai.cs):
//   inspector  a request/response inspector like a browser's network panel: the calls on the left, the JSON the SDK sent
//              and received (or the stream of events), the headers, and a strip with the tokens and what the call cost
//   loop       an agent loop as a timeline: model turn -> tool_use -> your code runs -> tool_result -> model turn ...,
//              with tokens accumulating per turn, cache reads in green, and the running cost; step through it
//   context    what fills the context window of one request (system, tools, history, documents, the question, room
//              for the answer) as a bar, with a slider that grows the conversation turn by turn
import { h } from './util.js';

const put = (el, ...kids) => el.replaceChildren(...kids.flat(Infinity).filter(k => k != null && k !== false && k !== ''));

/**
 * Prices in USD per million tokens, from Anthropic's model catalogue as of 2 December 2026. Cache writes cost 1.25x the
 * input price with the 5-minute TTL (2x with 1 hour); cache reads are listed per model. Haiku 5.5's cache read is the
 * usual 0.1x (the catalogue does not list it), and above 100K prompt tokens Haiku 5.5 costs $0.50 / $2.50.
 */
export const PRICES = {
  'claude-opus-5-5': { name: 'Claude Opus 5.5', input: 4, output: 20, cacheRead: 0.2 },
  'claude-sonnet-5-5': { name: 'Claude Sonnet 5.5', input: 2, output: 10, cacheRead: 0.1 },
  'claude-haiku-5-5': { name: 'Claude Haiku 5.5', input: 0.1, output: 0.5, cacheRead: 0.01 },
  'claude-fable-5-2': { name: 'Claude Fable 5.2', input: 8, output: 40, cacheRead: 0.2 },
};
export const PRICES_AS_OF = '2 Dec 2026';

const priceOf = model => PRICES[model] || PRICES['claude-opus-5-5'];

/** Cost in USD of one call's usage. */
export function costOf(usage, model, ttl = '5m') {
  const p = priceOf(model);
  const u = norm(usage);
  const write = p.input * (ttl === '1h' ? 2 : 1.25);
  return (u.input * p.input + u.cacheWrite * write + u.cacheRead * p.cacheRead + u.output * p.output) / 1e6;
}

/** Usage in either the wire shape (input_tokens, ...) or the short shape (input, output, cacheRead, cacheWrite). */
function norm(u = {}) {
  return {
    input: +(u.input ?? u.input_tokens ?? 0),
    output: +(u.output ?? u.output_tokens ?? 0),
    cacheRead: +(u.cacheRead ?? u.cache_read_input_tokens ?? 0),
    cacheWrite: +(u.cacheWrite ?? u.cache_creation_input_tokens ?? 0),
  };
}

const fmtTok = n => (n >= 1e6 ? `${(n / 1e6).toFixed(n >= 1e7 ? 0 : 1)}M` : n >= 10000 ? `${Math.round(n / 1000)}K` : n >= 1000 ? `${(n / 1000).toFixed(1)}K` : String(Math.round(n)));
const fmtUsd = v => (v === 0 ? '$0' : v < 0.0001 ? '<$0.0001' : v < 0.01 ? `$${v.toFixed(4)}` : v < 1 ? `$${v.toFixed(3)}` : `$${v.toFixed(2)}`);

export function aiViz(spec) {
  switch (spec?.kind) {
    case 'inspector': return inspector(spec);
    case 'loop': return loopView(spec);
    case 'context': return contextView(spec);
    default: return h('div.muted.small', `Unknown aiviz kind: ${spec?.kind}`);
  }
}

/** Under a check result: the calls the learner's code made to the fake API, in the inspector. */
export function aiResult(dump) {
  const calls = (dump?.calls || []).filter(c => c && c.request);
  if (!calls.length) return null;
  return h('div.out-section.ai-result',
    h('div.out-title', 'What your code sent to the API'),
    h('p.muted.small', 'The real Anthropic SDK ran your code against a fake API that answers with recorded responses. Nothing left this machine; the key is hidden.'),
    inspector({ calls: calls.map((c, i) => ({ ...c, label: `Call ${i + 1}` })), compact: true }));
}

// ------------------------------------------------------------------ JSON with notes

/** Pretty JSON as highlighted lines; keys that have a note are marked and clickable. */
function jsonView(value, notes = {}, onNote) {
  const pre = h('pre.ai-json');
  const keyEl = (k, path) => {
    const note = notes[path] ?? notes[k];
    return h(`span.ai-k${note ? '.noted' : ''}`, note ? { title: note, onclick: () => onNote?.(path in notes ? path : k) } : {}, JSON.stringify(k));
  };
  const scalar = v => {
    if (v === null) return h('span.ai-n', 'null');
    if (typeof v === 'string') {
      const shown = v.length > 600 ? `${v.slice(0, 600)}… (${v.length} characters)` : v;
      return h('span.ai-s', JSON.stringify(shown));
    }
    if (typeof v === 'number') return h('span.ai-num', String(v));
    if (typeof v === 'boolean') return h('span.ai-b', String(v));
    return h('span', String(v));
  };
  const line = (indent, noted, ...kids) => pre.append(h(`span.ai-line${noted ? '.noted-line' : ''}`, '  '.repeat(indent), ...kids), '\n');
  // prefix: the key and colon of an object member (empty for array items and the root)
  const emit = (v, indent, prefix, noted, last, path) => {
    const comma = last ? '' : ',';
    const isArr = Array.isArray(v);
    const isObj = v && typeof v === 'object' && !isArr;
    if (isArr && v.length) {
      line(indent, noted, ...prefix, '[');
      v.forEach((x, i) => emit(x, indent + 1, [], false, i === v.length - 1, `${path}[${i}]`));
      line(indent, false, ']', comma);
    } else if (isObj && Object.keys(v).length) {
      line(indent, noted, ...prefix, '{');
      const keys = Object.keys(v);
      keys.forEach((k, i) => {
        const p = path ? `${path}.${k}` : k;
        emit(v[k], indent + 1, [keyEl(k, p), ': '], !!(notes[p] ?? notes[k]), i === keys.length - 1, p);
      });
      line(indent, false, '}', comma);
    } else line(indent, noted, ...prefix, isArr ? '[]' : isObj ? '{}' : scalar(v), comma);
  };
  emit(value, 0, [], false, true, '');
  return pre;
}

// ------------------------------------------------------------------ inspector

/** Usage, stop reason and text of a response: a message, or a stream of events. */
function readResponse(res) {
  if (res && Array.isArray(res.stream)) {
    let usage = {}; let stop = null; let text = ''; let model = null;
    for (const e of res.stream) {
      if (e.type === 'message_start') { usage = { ...(e.message?.usage || {}) }; model = e.message?.model; }
      if (e.type === 'content_block_delta' && e.delta?.type === 'text_delta') text += e.delta.text;
      if (e.type === 'message_delta') { stop = e.delta?.stop_reason ?? stop; usage = { ...usage, ...Object.fromEntries(Object.entries(e.usage || {}).filter(([, v]) => v != null)) }; }
    }
    return { usage, stop, text, model, stream: true };
  }
  if (res?.type === 'error') return { error: res.error };
  const text = (res?.content || []).filter(b => b.type === 'text').map(b => b.text).join('');
  return { usage: res?.usage || {}, stop: res?.stop_reason, text, model: res?.model, tools: (res?.content || []).filter(b => b.type === 'tool_use') };
}

function tokenStrip(usage, model, { ttl } = {}) {
  const u = norm(usage);
  const p = priceOf(model);
  const parts = [
    ['input', 'Input', u.input, p.input],
    ['write', 'Cache write', u.cacheWrite, p.input * (ttl === '1h' ? 2 : 1.25)],
    ['read', 'Cache read', u.cacheRead, p.cacheRead],
    ['output', 'Output', u.output, p.output],
  ];
  const total = costOf(usage, model, ttl);
  const prompt = u.input + u.cacheWrite + u.cacheRead;
  return h('div.ai-strip',
    parts.map(([cls, label, n, price]) => h(`div.ai-cell.${cls}${n ? '' : '.zero'}`,
      h('div.ai-cell-label', label),
      h('div.ai-cell-n', fmtTok(n)),
      h('div.ai-cell-cost', n ? `${fmtUsd(n * price / 1e6)} at $${price}/M` : '—'))),
    h('div.ai-cell.total',
      h('div.ai-cell-label', 'This call'),
      h('div.ai-cell-n', fmtUsd(total)),
      h('div.ai-cell-cost', prompt ? `prompt ${fmtTok(prompt)}${u.cacheRead ? `, ${Math.round(100 * u.cacheRead / prompt)}% from cache` : ''}` : '')));
}

function inspector(spec) {
  const calls = spec.calls || [];
  if (!calls.length) return h('div.muted.small', 'No calls.');
  const list = h('div.ai-calls');
  const pane = h('div.ai-pane');
  let at = 0;
  let tab = spec.tab || 'request';
  const show = i => {
    at = i;
    [...list.children].forEach((b, j) => b.classList.toggle('on', j === i));
    const c = calls[i];
    const r = readResponse(c.response);
    const model = c.request?.model || r.model;
    const notes = c.notes || {};
    const noteList = h('div.ai-notes');
    const pick = k => {
      [...noteList.children].forEach(n => n.classList.toggle('on', n.dataset.k === k));
      noteList.querySelector(`[data-k="${CSS.escape(k)}"]`)?.scrollIntoView({ block: 'nearest' });
    };
    put(noteList, Object.entries(notes).map(([k, v]) => h('div.ai-note', { dataset: { k }, onclick: () => pick(k) }, h('code', k), ' ', v)));
    const tabs = h('div.ai-tabs', ['request', 'response', 'headers'].map(t => h(`button.mini${t === tab ? '.on' : ''}`, { type: 'button', onclick: () => { tab = t; show(at); } },
      t === 'request' ? 'Request' : t === 'response' ? (r.stream ? 'Response (stream)' : 'Response') : 'Headers')));
    let body;
    if (tab === 'request') body = jsonView(c.request || {}, notes, pick);
    else if (tab === 'headers') body = jsonView(c.headers || { note: 'not recorded' }, notes, pick);
    else if (r.stream) body = h('div.ai-stream', c.response.stream.map(e => h(`div.ai-ev.${e.type}`, h('span.ai-ev-type', e.type),
      h('code', e.type === 'content_block_delta' ? JSON.stringify(e.delta?.text ?? e.delta?.partial_json ?? '') :
        e.type === 'message_delta' ? `stop_reason: ${e.delta?.stop_reason}, output_tokens: ${e.usage?.output_tokens}` :
        e.type === 'message_start' ? `input_tokens: ${e.message?.usage?.input_tokens}` : ''))),
      h('div.ai-ev-sum', h('span.muted', 'Text so far: '), r.text));
    else body = jsonView(c.response ?? {}, notes, pick);
    const status = +c.status || 200;
    put(pane,
      h('div.ai-head',
        h('span.ai-method', c.method || 'POST'), h('span.ai-path', `${c.host && c.host !== 'api.anthropic.com' ? '' : 'api.anthropic.com'}${c.path || '/v1/messages'}`),
        h(`span.ai-status.${status >= 400 ? 'bad' : 'ok'}`, String(status)),
        c.ms != null && h('span.muted', `${(c.ms / 1000).toFixed(2)} s`),
        model && h('span.ai-model', model),
        r.stop && h(`span.ai-stop.${r.stop}`, `stop_reason: ${r.stop}`),
        r.error && h('span.ai-stop.refusal', r.error.type)),
      tabs,
      h('div.ai-body', body, Object.keys(notes).length > 0 && noteList),
      !r.error && tokenStrip(r.usage, model, { ttl: c.ttl }),
      c.caption && h('p.muted.small.ai-cap', c.caption));
  };
  calls.forEach((c, i) => {
    const r = readResponse(c.response);
    const model = c.request?.model || r.model;
    const status = +c.status || 200;
    const u = norm(r.usage);
    list.append(h('button.ai-call', { type: 'button', onclick: () => show(i) },
      h(`span.ai-dot.${status >= 400 ? 'bad' : r.stop === 'refusal' ? 'warn' : 'ok'}`),
      h('span.ai-call-name', c.label || `Call ${i + 1}`),
      h('span.ai-call-meta', status >= 400 ? `${status} ${r.error?.type || ''}` : `${r.stop || ''} · ${fmtTok(u.input + u.cacheRead + u.cacheWrite)} in · ${fmtTok(u.output)} out${status < 400 ? ` · ${fmtUsd(costOf(r.usage, model, c.ttl))}` : ''}`)));
  });
  const total = calls.reduce((s, c) => { const r = readResponse(c.response); return s + (r.error ? 0 : costOf(r.usage, c.request?.model || r.model, c.ttl)); }, 0);
  const wrap = h(`div.aiviz.ai-inspector${spec.compact ? '.compact' : ''}`,
    spec.title && h('div.ai-title', spec.title),
    h('div.ai-grid', h('div.ai-side', list, calls.length > 1 && h('div.ai-total', `${calls.length} calls · ${fmtUsd(total)}`)), pane),
    h('div.muted.small.ai-foot', `Prices per million tokens as of ${PRICES_AS_OF}; cache writes at 1.25× input (5-minute TTL).`),
    spec.caption && h('p.ai-caption', spec.caption));
  show(Math.min(spec.select || 0, calls.length - 1));
  return wrap;
}

// ------------------------------------------------------------------ agent loop timeline

function loopView(spec) {
  const model = spec.model || 'claude-opus-5-5';
  const turns = spec.turns || [];
  const modelTurns = turns.filter(t => t.type === 'model');
  let upto = spec.start ?? turns.length - 1;
  const lanes = h('div.ai-lanes');
  const chart = h('div.ai-chart');
  const detail = h('div.ai-detail');
  const counter = h('span.ai-counter');
  const play = h('button.mini', { type: 'button' }, '▶ Play');
  let timer = null;

  // Running totals per model turn.
  let acc = { input: 0, output: 0, cacheRead: 0, cacheWrite: 0, cost: 0 };
  const totals = modelTurns.map(t => {
    const u = norm(t.usage);
    acc = { input: acc.input + u.input, output: acc.output + u.output, cacheRead: acc.cacheRead + u.cacheRead, cacheWrite: acc.cacheWrite + u.cacheWrite, cost: acc.cost + costOf(t.usage, model) };
    return acc;
  });
  const maxPrompt = Math.max(1, ...modelTurns.map(t => { const u = norm(t.usage); return u.input + u.cacheRead + u.cacheWrite + u.output; }));

  const render = () => {
    const seen = turns.slice(0, upto + 1);
    put(lanes,
      h('div.ai-lane-label', 'Claude'), h('div.ai-lane-label', 'Your code'),
      turns.map((t, i) => {
        const on = i <= upto;
        const col = { style: { gridColumn: String(i + 2) } };
        if (t.type === 'model') {
          const u = norm(t.usage);
          const prompt = u.input + u.cacheRead + u.cacheWrite;
          const hit = prompt ? u.cacheRead / prompt : 0;
          return h(`button.ai-blk.model${on ? '' : '.later'}${i === upto ? '.now' : ''}${hit > 0.5 ? '.hit' : ''}${t.stop === 'refusal' || t.stop === 'max_tokens' ? '.warn' : ''}`,
            { type: 'button', ...col, style: { gridColumn: String(i + 2), gridRow: '1' }, onclick: () => { upto = i; stop(); render(); } },
            h('span.ai-blk-t', t.stop === 'tool_use' ? `tool_use × ${(t.calls || []).length}` : t.stop || 'end_turn'),
            h('span.ai-blk-s', `${fmtTok(prompt)} in${hit > 0 ? ` · ${Math.round(hit * 100)}% cached` : ''}`));
        }
        return h(`button.ai-blk.tool${on ? '' : '.later'}${i === upto ? '.now' : ''}${(t.results || []).some(r => r.error) ? '.err' : ''}${t.approval ? '.ask' : ''}`,
          { type: 'button', style: { gridColumn: String(i + 2), gridRow: '2' }, onclick: () => { upto = i; stop(); render(); } },
          h('span.ai-blk-t', t.approval ? 'waits for a human' : (t.results || []).map(r => r.name).join(', ') || 'tool_result'),
          h('span.ai-blk-s', (t.results || []).some(r => r.error) ? 'is_error: true' : `${(t.results || []).length} tool_result${(t.results || []).length === 1 ? '' : 's'}`));
      }));
    lanes.style.setProperty('--cols', String(turns.length));

    // Tokens per model turn, stacked, with the running cost.
    const mIdx = turns.map((t, i) => (t.type === 'model' ? i : -1)).filter(i => i >= 0);
    put(chart, mIdx.map((ti, k) => {
      const u = norm(modelTurns[k].usage);
      const on = ti <= upto;
      const seg = (cls, n) => n > 0 && h(`div.ai-seg.${cls}`, { style: { height: `${(100 * n / maxPrompt).toFixed(2)}%` }, title: `${cls}: ${n} tokens` });
      return h(`div.ai-bar${on ? '' : '.later'}`,
        h('div.ai-bar-stack', seg('output', u.output), seg('input', u.input), seg('write', u.cacheWrite), seg('read', u.cacheRead)),
        h('div.ai-bar-label', `#${k + 1}`),
        h('div.ai-bar-cost', on ? fmtUsd(totals[k].cost) : ''));
    }));

    const t = turns[upto];
    const k = mIdx.filter(i => i <= upto).length - 1;
    const sum = k >= 0 ? totals[k] : { input: 0, output: 0, cacheRead: 0, cacheWrite: 0, cost: 0 };
    counter.textContent = `step ${upto + 1} of ${turns.length}`;
    put(detail,
      t?.type === 'model'
        ? [h('div.ai-d-title', `Claude answered: stop_reason "${t.stop}"`),
          t.text && h('p', t.text),
          (t.calls || []).map(c => h('div.ai-d-call', h('code', `tool_use ${c.name}`), ' ', h('code.muted', JSON.stringify(c.input ?? {})))),
          t.note && h('p.muted.small', t.note)]
        : t ? [h('div.ai-d-title', t.approval ? 'Your code paused for a person to approve' : 'Your code ran the tools and sent back tool_result blocks'),
          (t.results || []).map(r => h(`div.ai-d-call${r.error ? '.err' : ''}`, h('code', r.name), r.ms != null && h('span.muted', ` ${r.ms} ms `), h('span', r.output ?? ''))),
          t.note && h('p.muted.small', t.note)] : null,
      h('div.ai-d-sum',
        h('span', `So far: ${fmtTok(sum.input + sum.cacheRead + sum.cacheWrite)} prompt tokens (${fmtTok(sum.cacheRead)} read from cache), ${fmtTok(sum.output)} output`),
        h('strong', fmtUsd(sum.cost)),
        spec.limit && h(`span.ai-limit${modelTurns.length > spec.limit ? '.over' : ''}`, `turn limit ${spec.limit}`)));
  };
  const stop = () => { if (timer) { clearInterval(timer); timer = null; play.textContent = '▶ Play'; } };
  play.onclick = () => {
    if (timer) return stop();
    if (upto >= turns.length - 1) upto = -1;
    play.textContent = '❚❚ Pause';
    timer = setInterval(() => { upto++; render(); if (upto >= turns.length - 1) stop(); }, 900);
    upto++; render();
  };
  const wrap = h('div.aiviz.ai-loop',
    spec.title && h('div.ai-title', spec.title),
    h('div.ai-ctl',
      h('button.mini', { type: 'button', onclick: () => { stop(); upto = Math.max(0, upto - 1); render(); } }, '◀'),
      play,
      h('button.mini', { type: 'button', onclick: () => { stop(); upto = Math.min(turns.length - 1, upto + 1); render(); } }, '▶'),
      counter, h('span.muted.small', ` ${priceOf(model).name}`)),
    h('div.ai-lanes-wrap', lanes),
    h('div.ai-chart-wrap', h('div.ai-chart-title', 'Tokens per request (stacked) and the running cost'), chart,
      h('div.ai-legend', [['read', 'cache read'], ['write', 'cache write'], ['input', 'uncached input'], ['output', 'output']].map(([c, l]) => h('span', h(`i.ai-sw.${c}`), l)))),
    detail,
    spec.caption && h('p.ai-caption', spec.caption));
  wrap.addEventListener('keydown', e => {
    if (e.key === 'ArrowRight') { stop(); upto = Math.min(turns.length - 1, upto + 1); render(); e.preventDefault(); }
    if (e.key === 'ArrowLeft') { stop(); upto = Math.max(0, upto - 1); render(); e.preventDefault(); }
  });
  wrap.tabIndex = 0;
  render();
  return wrap;
}

// ------------------------------------------------------------------ context window

const KIND_LABEL = { system: 'System prompt', tools: 'Tool definitions', history: 'Conversation history', documents: 'Documents', user: 'This turn', thinking: 'Thinking', output: 'Room for the answer (max_tokens)' };

function contextView(spec) {
  const model = spec.model || 'claude-opus-5-5';
  const windowSize = spec.window || 1_000_000;
  const maxTokens = spec.maxTokens || 0;
  const growth = spec.growth;           // { label, perTurn, turns }
  let turn = growth ? (growth.start ?? 1) : 0;
  const bar = h('div.ai-ctx-bar');
  const win = h('div.ai-ctx-win');
  const table = h('div.ai-ctx-table');
  const sum = h('div.ai-ctx-sum');
  const slider = growth && h('input', { type: 'range', min: '1', max: String(growth.turns), value: String(turn), oninput: e => { turn = +e.target.value; render(); } });
  const turnLabel = h('span.small');
  const render = () => {
    const segs = (spec.segments || []).map(s => ({ ...s }));
    if (growth) segs.splice(growth.at ?? segs.length, 0, { label: `${growth.label || 'History'} (${turn} turn${turn === 1 ? '' : 's'})`, kind: 'history', tokens: growth.perTurn * turn, cached: growth.cached });
    const used = segs.reduce((s, x) => s + x.tokens, 0);
    const all = used + maxTokens;
    put(bar, segs.map(s => h(`div.ai-ctx-seg.${s.kind}${s.cached ? '.cached' : ''}`,
      { style: { flexGrow: String(s.tokens) }, title: `${s.label}: ${s.tokens.toLocaleString('en-US')} tokens` },
      s.tokens / all > 0.07 && h('span', s.label))),
      maxTokens > 0 && h('div.ai-ctx-seg.output', { style: { flexGrow: String(maxTokens) }, title: `max_tokens: ${maxTokens}` }, maxTokens / all > 0.07 && h('span', 'answer')));
    const pct = Math.min(100, 100 * all / windowSize);
    put(win, h(`div.ai-ctx-fill${pct > 90 ? '.over' : ''}`, { style: { width: `${Math.max(pct, 0.4)}%` } }),
      h('span.ai-ctx-winlabel', `${fmtTok(all)} of ${fmtTok(windowSize)} (${pct < 1 ? pct.toFixed(2) : Math.round(pct)}%)`));
    const p = priceOf(model);
    const cached = segs.filter(s => s.cached).reduce((s, x) => s + x.tokens, 0);
    const cost = (cached * p.cacheRead + (used - cached) * p.input) / 1e6;
    const uncachedCost = used * p.input / 1e6;
    put(table, segs.concat(maxTokens ? [{ label: KIND_LABEL.output, kind: 'output', tokens: maxTokens, reserved: true }] : []).map(s =>
      h('div.ai-ctx-row', h(`i.ai-sw.${s.kind}`), h('span', s.label || KIND_LABEL[s.kind]), h('span.num', s.tokens.toLocaleString('en-US')),
        h('span.muted', s.reserved ? 'reserved, billed only if used' : s.cached ? 'cached prefix' : ''))));
    put(sum,
      h('span', `Prompt: ${used.toLocaleString('en-US')} tokens`),
      h('span', `Each request costs ${fmtUsd(cost)} to read`),
      cached > 0 && h('span.muted', `(${fmtUsd(uncachedCost)} without the cache)`),
      all > windowSize && h('strong.bad', 'Over the window: the API returns 400 (or the context must be trimmed).'));
    if (slider) turnLabel.textContent = `after turn ${turn}`;
  };
  const wrap = h('div.aiviz.ai-ctx',
    spec.title && h('div.ai-title', spec.title),
    h('div.ai-ctx-label', 'This request'), bar,
    h('div.ai-ctx-label', `The context window of ${priceOf(model).name}`), win,
    growth && h('div.ai-ctl', h('span.small', 'Conversation length'), slider, turnLabel),
    table, sum,
    spec.caption && h('p.ai-caption', spec.caption));
  render();
  return wrap;
}
