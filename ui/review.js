// "Review my solution": once a code step passes (or a playground program runs), a button that asks for a reviewer's
// read of the code, drawn like a pull-request review: the learner's code with line numbers, comments anchored under
// the lines they are about, a severity on each, and a suggested change where there is one.
// The offline reviewer (server/CodeReview*.cs: Roslyn for C#, smaller rule sets for SQL, Python, TypeScript and
// JavaScript) always works. With an Anthropic API key saved in Settings the AI reviewer (through server/Tutor.cs) can
// add a second opinion in the same shape. Where the step has a reference solution, "Compare with the reference
// solution" shows the two side by side; the server grades the code again before it hands the reference out.
// steps.js calls attachReview() from renderRunOutput(), so lessons and the playground share it.
import { h, inline, api, highlight, esc } from './util.js';

const SEVERITY = {
  'must-fix': { label: 'Must fix', cls: 'must', plural: 'must fix' },
  'should-fix': { label: 'Should fix', cls: 'should', plural: 'should fix' },
  nit: { label: 'Nit', cls: 'nit', plural: 'nits' },
};
const ORDER = ['must-fix', 'should-fix', 'nit'];
const VERDICT = {
  approved: { label: 'Approved', cls: 'good' },
  'approved-with-suggestions': { label: 'Approved with suggestions', cls: 'good' },
  'changes-requested': { label: 'Changes requested', cls: 'bad' },
  'not-reviewed': { label: 'Not reviewed', cls: 'muted' },
};
const LANGUAGE = { csharp: 'C#', sql: 'SQL', python: 'Python', typescript: 'TypeScript', javascript: 'JavaScript' };
/** Languages the offline reviewer has rules for (CodeReview.Handles on the server). */
const REVIEWED = new Set(['csharp', 'cs', 'sql', 'sqlite', 'python', 'py', 'typescript', 'ts', 'javascript', 'js']);

let uid = 0;
/** replaceChildren that, like h(), skips null and false. */
const put = (el, ...items) => el.replaceChildren(...items.flat().filter(x => x != null && x !== false));

/**
 * Adds the "Review my solution" bar under a run or check result.
 * `opts.review`: { track, module, lesson, step, dream, uses } for a lesson step (shown once the checks pass), or
 * { language, code, free: true } for a free run (shown when the program ran without an error). The code is
 * `opts.review.code` or `opts.code`.
 */
export function attachReview(panel, r, opts = {}) {
  const target = opts.review;
  if (!panel || !r || !target) return;
  const code = String(target.code ?? (typeof opts.code === 'function' ? opts.code() : opts.code) ?? '');
  if (!code.trim()) return;
  if (target.free) {
    const failed = (r.diagnostics || []).some(d => d.severity === 'error') || r.stderr || r.timedOut;
    if (failed || !REVIEWED.has(String(target.language || '').toLowerCase())) return;
  } else if (!r.passed) return;

  const id = `rv-${++uid}`;
  const box = h('section.rv', { id, hidden: true, 'aria-label': 'Code review of your solution' });
  const btn = h('button.btn.ghost.small.rv-btn', { type: 'button', 'aria-expanded': 'false', 'aria-controls': id },
    h('span.rv-icon', { 'aria-hidden': 'true' }), target.free ? 'Review this code' : 'Review my solution');
  let loaded = false;
  btn.addEventListener('click', async () => {
    const open = box.hidden;
    box.hidden = !open;
    btn.setAttribute('aria-expanded', String(open));
    if (!open || loaded) return;
    loaded = true;
    box.replaceChildren(h('p.muted.small', { role: 'status' }, 'Reading your code…'));
    const request = target.free
      ? { language: target.language, code, task: opts.task }
      : { track: target.track, module: target.module, lesson: target.lesson, step: target.step, dream: target.dream, uses: target.uses, code };
    try {
      const res = await api('review', request);
      if (res.unsupported) {
        box.replaceChildren(h('p.muted.small', 'The reviewer has no rules for this language yet. It reads C#, SQL, Python, TypeScript and JavaScript.'));
        return;
      }
      render(box, { res, code, request, free: !!target.free });
    } catch {
      loaded = false;
      box.replaceChildren(h('p.diag.error', 'Could not reach the dojo server.'));
    }
  });
  panel.append(h('div.rv-bar', btn,
    h('span.muted.small', target.free ? 'What a reviewer would say about it at work' : 'It passes. Now: what would a reviewer say about it at work?'), box));
}

// ---------------------------------------------------------------- the review

function render(box, ctx) {
  const { res, code, request } = ctx;
  const language = res.language || 'csharp';
  const state = { findings: (res.findings || []).slice(), ai: null };

  const head = h('div.rv-head');
  const good = h('div.rv-good');
  const file = h('div.rv-file');
  const actions = h('div.rv-actions');
  const extra = h('div.rv-extra');
  box.replaceChildren(head, good, file, actions, extra);

  const draw = () => {
    const all = state.findings.concat(state.ai?.findings || []);
    drawHead(head, res, state, all, file);
    drawGood(good, res, state);
    drawFile(file, code, language, all, res);
  };
  draw();

  // Compare with the reference solution: only on a lesson step that has one.
  if (res.hasReference && !ctx.free) {
    const out = h('div.rv-compare', { hidden: true });
    const compare = h('button.btn.ghost.small', { type: 'button', 'aria-expanded': 'false' }, 'Compare with the reference solution');
    let asked = false;
    compare.addEventListener('click', async () => {
      const open = out.hidden;
      out.hidden = !open;
      compare.setAttribute('aria-expanded', String(open));
      if (!open || asked) return;
      asked = true;
      out.replaceChildren(h('p.muted.small', { role: 'status' }, 'Checking your code once more, then lining the two up…'));
      try {
        const cmp = await api('review/compare', request);
        if (cmp.error) { asked = false; out.replaceChildren(h('p.diag.warning', cmp.error)); return; }
        drawCompare(out, cmp, language);
      } catch {
        asked = false;
        out.replaceChildren(h('p.diag.error', 'Could not reach the dojo server.'));
      }
    });
    actions.append(compare);
    extra.append(out);
  }

  // The AI reviewer: only offered when a key is saved.
  if (res.aiAvailable) {
    const status = h('span.muted.small', { role: 'status' });
    const askAi = h('button.btn.ghost.small', { type: 'button' }, 'Ask the AI reviewer');
    askAi.addEventListener('click', async () => {
      askAi.disabled = true;
      status.textContent = `Sending your code and the findings above to ${res.model || 'the AI reviewer'}…`;
      try {
        const answer = await api('review/ai', request);
        if (answer.error || !answer.review) {
          status.textContent = answer.error || 'The AI reviewer did not answer. The offline review above still stands.';
          askAi.disabled = false;
          return;
        }
        state.ai = { ...answer.review, model: answer.model, findings: (answer.review.findings || []).map(f => ({ ...f, source: 'ai' })) };
        status.textContent = state.ai.findings.length
          ? `${state.ai.findings.length} comment${state.ai.findings.length === 1 ? '' : 's'} added from the AI reviewer, marked AI.`
          : 'The AI reviewer had nothing to add to the comments above.';
        askAi.textContent = 'AI review added';
        draw();
      } catch {
        status.textContent = 'Could not reach the dojo server.';
        askAi.disabled = false;
      }
    });
    actions.append(askAi, status);
  } else {
    actions.append(h('p.small.muted.rv-ai-off', 'Want a second opinion on this exact code? Add an Anthropic API key in ',
      h('a', { href: '#/profile' }, 'Profile → Settings'), ' to ask the AI reviewer. Without one, everything here works offline.'));
  }
}

function drawHead(head, res, state, all, file) {
  const verdict = VERDICT[res.verdict] || VERDICT['not-reviewed'];
  const counts = ORDER.map(sev => [sev, all.filter(f => f.severity === sev).length]).filter(([, n]) => n > 0);
  const jump = sev => {
    const first = file.querySelector(`.rv-comment.${SEVERITY[sev].cls}`);
    if (first) { first.focus({ preventScroll: true }); first.scrollIntoView({ block: 'center', behavior: 'smooth' }); }
  };
  put(head,
    h('div.rv-verdict-row',
      h(`span.rv-verdict.${verdict.cls}`, verdict.label),
      counts.map(([sev, n]) => h(`button.rv-count.${SEVERITY[sev].cls}`, { type: 'button', title: `Go to the first one`, onclick: () => jump(sev) },
        h('strong', String(n)), ' ', n === 1 ? SEVERITY[sev].label.toLowerCase() : SEVERITY[sev].plural)),
      h('span.rv-by.muted.small', `Offline reviewer · ${res.rules} ${LANGUAGE[res.language] || res.language} rules${state.ai ? ` · AI: ${state.ai.model || 'on'}` : ''}`)),
    h('p.rv-summary', { html: inline(res.summary || '') }),
    res.note && h('p.rv-note.small', { html: inline(res.note) }),
    state.ai?.summary && h('div.rv-ai-summary', h('span.rv-src', 'AI'), h('p', { html: inline(state.ai.summary) })));
}

function drawGood(good, res, state) {
  const items = (res.good || []).map(text => ({ text })).concat((state.ai?.good || []).map(text => ({ text, ai: true })));
  good.hidden = !items.length;
  if (!items.length) return;
  good.replaceChildren(
    h('div.rv-sub', 'What is good'),
    h('ul.rv-good-list', items.map(g => h('li', h('span.rv-tick', { 'aria-hidden': 'true' }, '✓'), h('span', { html: inline(g.text) }, g.ai && h('span.rv-src', 'AI'))))));
}

/** Highlighted code as one HTML string per line; a span left open at a line break (a block comment) is closed and reopened. */
function highlightedLines(code, language) {
  let html;
  try { html = highlight(code, language === 'csharp' ? 'csharp' : language); } catch { html = esc(code); }
  const out = [];
  let open = [], line = '';
  const tag = /<span[^>]*>|<\/span>|\n/g;
  let last = 0, m;
  while ((m = tag.exec(html))) {
    line += html.slice(last, m.index);
    last = tag.lastIndex;
    if (m[0] === '\n') {
      out.push(line + '</span>'.repeat(open.length));
      line = open.join('');
    } else if (m[0] === '</span>') { open.pop(); line += m[0]; }
    else { open.push(m[0]); line += m[0]; }
  }
  out.push(line + html.slice(last) + '</span>'.repeat(open.length));
  return out;
}

function drawFile(file, code, language, findings, res) {
  const source = code.replace(/\r\n/g, '\n').replace(/\n+$/, '');
  const lines = highlightedLines(source, language);
  const byLine = new Map();
  const general = [];
  for (const f of findings.slice().sort((a, b) => a.line - b.line || ORDER.indexOf(a.severity) - ORDER.indexOf(b.severity))) {
    if (!(f.line >= 1 && f.line <= lines.length)) { general.push(f); continue; }
    if (!byLine.has(f.line)) byLine.set(f.line, []);
    byLine.get(f.line).push(f);
  }
  // Lines a comment covers (line..endLine) carry a mark in the gutter, like a selected range in a PR.
  const marked = new Map();
  for (const f of findings) {
    if (!(f.line >= 1)) continue;
    for (let n = f.line; n <= Math.min(Math.max(f.endLine || f.line, f.line), f.line + 40, lines.length); n++) {
      const prev = marked.get(n);
      if (!prev || ORDER.indexOf(f.severity) < ORDER.indexOf(prev)) marked.set(n, f.severity);
    }
  }
  const total = findings.length;
  const body = h('div.rv-code', { role: 'group', 'aria-label': 'Your code with review comments' });
  for (const f of general) body.append(comment(f, language));
  lines.forEach((html, i) => {
    const n = i + 1;
    const sev = marked.get(n);
    body.append(h(`div.rv-line${sev ? '.marked.' + SEVERITY[sev].cls : ''}`,
      h('span.rv-no', { 'aria-hidden': 'true' }, String(n)),
      h('code.rv-src-line', { html: html || ' ' })));
    for (const f of byLine.get(n) || []) body.append(comment(f, language));
  });
  put(file,
    h('div.rv-file-head',
      h('span.rv-file-name', 'Your solution'),
      h('span.muted.small', `${lines.length} line${lines.length === 1 ? '' : 's'} · ${total ? `${total} comment${total === 1 ? '' : 's'}` : 'no comments'}`)),
    body,
    res.hidden > 0 && h('p.rv-hidden.muted.small', `${res.hidden} more small point${res.hidden === 1 ? '' : 's'} left out: a review that lists everything gets read by nobody.`));
}

function comment(f, language) {
  const sev = SEVERITY[f.severity] || SEVERITY.nit;
  const where = !(f.line >= 1) ? 'General' : f.endLine > f.line ? `Lines ${f.line}–${f.endLine}` : `Line ${f.line}`;
  const el = h(`article.rv-comment.${sev.cls}`, { tabIndex: -1, 'aria-label': `${sev.label}, ${where.toLowerCase()}: ${String(f.title || '').replace(/`/g, '')}` },
    h('header.rv-comment-head',
      h(`span.rv-sev.${sev.cls}`, sev.label),
      f.source === 'ai' && h('span.rv-src', { title: 'From the AI reviewer' }, 'AI'),
      h('strong.rv-title', { html: inline(f.title || '') }),
      h('span.rv-where.muted.small', where)),
    f.why && h('p.rv-why', { html: inline(f.why) }));
  if (f.suggestion) {
    const replace = f.suggestionKind === 'replace' && f.snippet;
    el.append(h('div.rv-suggest',
      h('div.rv-suggest-head', replace ? 'Suggested change' : 'For example'),
      replace
        ? h('div.rv-suggest-body',
            diffLines('-', f.snippet, language, 'del', 'Remove'),
            diffLines('+', f.suggestion, language, 'add', 'Add'))
        : h('div.rv-suggest-body', diffLines(' ', f.suggestion, language, 'ctx'))));
  }
  if (f.rule) el.append(h('div.rv-rule.muted', f.source === 'ai' ? 'AI reviewer' : f.rule));
  return el;
}

function diffLines(sign, text, language, cls, spoken) {
  return String(text).replace(/\r\n/g, '\n').split('\n').map((line, i, all) => {
    let html;
    try { html = all.length === 1 ? highlight(line, language) : esc(line); } catch { html = esc(line); }
    return h(`div.rv-sline.${cls}`,
      h('span.rv-sign', { 'aria-hidden': 'true' }, sign),
      spoken && h('span.rv-sr', `${spoken}: `),
      h('code', { html: html || ' ' }));
  });
}

// ---------------------------------------------------------------- compare with the reference

function drawCompare(out, cmp, language) {
  const rows = cmp.rows || [];
  const cell = (side, no, text, kind) => {
    const empty = text == null;
    const tone = empty ? 'blank' : kind === 'same' ? 'same' : side === 'left' ? 'del' : 'add';
    let html = '';
    if (!empty) { try { html = highlight(text, language); } catch { html = esc(text); } }
    return h(`div.rv-cell.${side}.${tone}`,
      h('span.rv-no', { 'aria-hidden': 'true' }, empty ? '' : String(no)),
      h('span.rv-sign', { 'aria-hidden': 'true' }, tone === 'del' ? '-' : tone === 'add' ? '+' : ''),
      h('code.rv-src-line', { html: html || ' ' }));
  };
  put(out,
    h('div.rv-sub', 'Your solution and the reference'),
    cmp.note && h('p.rv-compare-note', { html: inline(cmp.note) }),
    cmp.differences?.length > 0 && h('ul.rv-diffs', cmp.differences.map(d => h('li', { html: inline(d) }))),
    !cmp.same && h('div.rv-diff', { role: 'group', 'aria-label': 'Your solution on the left, the reference solution on the right' },
      h('div.rv-diff-head', h('span', 'Yours'), h('span', 'Reference')),
      rows.map(r => h(`div.rv-diff-row.${r.kind}`,
        cell('left', r.left, r.leftText, r.kind),
        cell('right', r.right, r.rightText, r.kind)))),
    !cmp.same && h('p.muted.small.rv-compare-foot', 'A reference is one good answer, not the only one. Different is not wrong: your code passed the same checks.'));
}
