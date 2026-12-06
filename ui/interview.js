// Interview prep (tracks/interview). Problems are code steps with a "problem" object (server/Interview.cs) that also
// appear on the Katas page under the Interview filter as "iv-<id>", so timed practice reuses the kata timer, personal
// bests, history and spaced retries (katas.js). This file adds:
//   - problemExtras(step): on a lesson's problem step, the pattern, a link to practise it timed, and after solving the
//     reference solution with its complexity and its trace (Code in motion with a pattern view);
//   - referencePanel(kataId): the same panel on the kata page, fetched from the server;
//   - mockView(page): #/katas/mock, a 45-minute mock interview with two problems and a rubric afterwards.
//
//   state.katas.mocks  = [{ at, day, ms, problems: [{ id, title, pattern, passed, perf, edge, runs, hints, time, space,
//                           timeOk, spaceOk, approach }], self: { key: bool }, score }]   newest last, 30 kept
//   state.katas.mockActive = { startedAt, ids, p: { id: { approach, time, space, locked, runs, hints, last } } }
import { h, md, api, codeBlock, ask } from './util.js';
import * as game from './game.js';
import { createEditor } from './editor.js';
import { renderRunOutput } from './steps.js';
import { codeTrace } from './codetrace.js';
import { clock } from './pacing.js';

export const MOCK_MINUTES = 45;
// Common answers; references like O(h), O(k) or O(V + E) are there too. A space that names another variable is judged by the learner.
const COMPLEXITIES = ['O(1)', 'O(log n)', 'O(k)', 'O(h)', 'O(n)', 'O(n + m)', 'O(V + E)', 'O(n log k)', 'O(n log n)', 'O(n · k)', 'O(n·m)', 'O(n²)', 'O(2ⁿ)', 'O(n!)', 'other'];

/** "O(n log n)" and "O(n log(n))" are the same claim: compare loosely. */
export const sameBigO = (a, b) => {
  const norm = s => String(s || '').toLowerCase().replace(/\s|\(|\)|·|\*/g, '').replace(/²/g, '^2').replace(/ⁿ/g, '^n').replace(/^o/, '');
  return !!a && !!b && norm(a) === norm(b);
};

/** A problem trace is call + solution + types (server/Interview.cs TraceSpec does the same for katas). */
const text = x => (Array.isArray(x) ? x.join('\n') : x);
const traceSpec = (t, solution) => ({ ...t, code: text(t.code) ?? [text(t.call), text(solution), text(t.types)].filter(Boolean).join('\n') });

/** The reference solution, its complexity and its trace. */
function reference({ solution, complexity, trace }) {
  return h('section.iv-ref',
    h('div.iv-ref-head', h('b', 'Reference solution'),
      complexity && h('span.iv-cx', h('span.iv-chip', `Time ${complexity.time}`), h('span.iv-chip', `Space ${complexity.space}`))),
    complexity?.why && h('div.iv-why', { html: md(complexity.why) }),
    h('div', { html: codeBlock(solution, 'csharp') }),
    trace && h('div.iv-trace', h('div.small.muted', 'The same idea on a small input. Press play, or step with ← →.'), codeTrace(trace)));
}

/** On a lesson's problem step: chips and links now, the reference with its trace once the step passes. */
export function problemExtras(step) {
  const p = step.problem;
  const after = h('div.iv-after');
  const el = h('div.iv-extras',
    h('div.iv-bar',
      h('span.iv-chip.pattern', p.pattern),
      h(`span.kata-diff.${p.difficulty}`, p.difficulty),
      h('span.small.muted', `about ${p.minutes} min in an interview`),
      h('span.spacer'),
      h('a.btn.ghost.small', { href: `#/katas/iv-${p.id}`, title: 'The same problem on the Katas page, against the clock, with your personal best' }, '⏱ Practise timed'),
      h('a.btn.ghost.small', { href: '#/katas/mock' }, 'Mock interview')),
    after);
  let shown = false;
  return {
    el,
    solved() {
      if (shown) return;
      shown = true;
      after.replaceChildren(h('details.iv-solved', { open: true }, h('summary', 'Compare with the reference solution'),
        reference({ solution: step.solution, complexity: p.complexity, trace: p.trace && traceSpec(p.trace, step.solution) })));
    },
  };
}

/** On the kata page of an interview problem: the reference, fetched on purpose. */
export async function referencePanel(id) {
  try { return reference(await api(`katas/${encodeURIComponent(id)}/solution`)); }
  catch { return h('p.muted', 'Could not load the reference solution.'); }
}

// ---------------------------------------------------------------- mock interview

const ks = () => {
  const s = game.state.katas ||= {};
  s.attempts ||= {}; s.retry ||= {}; s.mocks ||= [];
  return s;
};

const SELF = [
  ['clarify', 'I asked clarifying questions first (input size, empty input, duplicates, negatives, what to return when there is no answer).'],
  ['example', 'I worked through a small example by hand before coding.'],
  ['brute', 'I described the brute force and its complexity before the better idea.'],
  ['narrate', 'I kept talking while I coded: what each part does and why.'],
  ['test', 'I tested my code by hand with my own cases, including an edge case, before running anything.'],
  ['tradeoff', 'I named a trade-off (time against memory, simplicity against speed) and when I would choose differently.'],
];

function pickProblems(all) {
  const recent = new Set(ks().mocks.slice(-4).flatMap(m => m.problems.map(p => p.id)));
  const fresh = list => { const f = list.filter(k => !recent.has(k.id)); return f.length ? f : list; };
  const rand = list => list[Math.floor(Math.random() * list.length)];
  const first = rand(fresh(all.filter(k => k.difficulty !== 'hard')));
  const second = rand(fresh(all.filter(k => k.difficulty !== 'easy' && k.pattern !== first?.pattern && k.id !== first?.id)));
  return [first, second].filter(Boolean);
}

export async function mockView(page) {
  const s = ks();
  let list;
  try { list = (await api('katas')).filter(k => k.source === 'interview'); }
  catch { page('practice', h('div.empty', h('h2', 'Could not load the problems'), h('p.muted', 'Is the dojo server running?'))); return; }
  if (s.mockActive && Date.now() - s.mockActive.startedAt > (MOCK_MINUTES + 30) * 60_000) { delete s.mockActive; game.save(); }
  if (s.mockActive) return session(page, list);

  const start = () => {
    const picked = pickProblems(list);
    if (picked.length < 2) return;
    s.mockActive = { startedAt: Date.now(), ids: picked.map(k => k.id), p: {} };
    game.save(true);
    session(page, list);
  };
  page('practice',
    h('section.hero',
      h('div',
        h('div.eyebrow', h('a', { href: '#/katas' }, 'Katas'), ' · Interview'),
        h('h1', 'Mock interview'),
        h('p.muted', `Two problems in ${MOCK_MINUTES} minutes, like a real coding round: the first easier, the second harder, from different patterns. Say your approach and its complexity before you code; the editor opens once you have written it down. Afterwards a rubric scores correctness, complexity, edge cases and how you communicated.`)),
      h('div.kata-daily',
        h('b', 'How it runs'),
        h('ol.small.iv-rules',
          h('li', 'Read the problem. Write your clarifying questions and your approach, with its time and space.'),
          h('li', 'Lock it in: the editor opens. Code, test by hand, then run the hidden checks.'),
          h('li', 'Move to the second problem when the first passes, or at about 20 minutes.'),
          h('li', 'Finish, or let the clock run out, and score yourself honestly.')),
        h('button.btn.primary.big', { type: 'button', onclick: start, disabled: list.length < 2 }, 'Start a mock interview'))),
    h('section.panel', h('h2', 'Your mock interviews'), mockHistory(s.mocks)));
}

function mockHistory(mocks) {
  if (!mocks.length) return h('p.muted.small', 'None yet. Your scores and what to work on appear here.');
  return h('div.iv-history',
    h('table.iv-table',
      h('thead', h('tr', h('th', 'Date'), h('th', 'Problems'), h('th', 'Solved'), h('th', 'Time used'), h('th', 'Score'))),
      h('tbody', mocks.slice().reverse().map(m => h('tr',
        h('td', m.day),
        h('td', m.problems.map((p, i) => [i ? ', ' : '', h('a', { href: `#/katas/${p.id}` }, p.title)])),
        h('td', `${m.problems.filter(p => p.passed).length} / ${m.problems.length}`),
        h('td', clock(m.ms)),
        h('td', h(`b.iv-score.${band(m.score)}`, `${m.score}%`)))))),
    mocks.length >= 2 && h('p.small.muted', `Average of your last ${Math.min(5, mocks.length)}: ${Math.round(mocks.slice(-5).reduce((a, m) => a + m.score, 0) / Math.min(5, mocks.length))}%.`));
}

const band = score => (score >= 80 ? 'good' : score >= 55 ? 'mid' : 'low');

async function session(page, list) {
  const s = ks();
  const m = s.mockActive;
  const metas = m.ids.map(id => list.find(k => k.id === id)).filter(Boolean);
  let katas;
  try { katas = await Promise.all(m.ids.map(id => api(`katas/${encodeURIComponent(id)}`))); }
  catch { delete s.mockActive; game.save(); page('practice', h('div.empty', h('h2', 'Could not load the problems'), h('a.btn.primary', { href: '#/katas/mock' }, 'Try again'))); return; }
  const route = location.hash;
  const end = m.startedAt + MOCK_MINUTES * 60_000;
  const timer = h('span.kata-timer.iv-countdown', { role: 'timer' });
  let finished = false;
  const tick = () => {
    const left = end - Date.now();
    timer.textContent = clock(left);
    timer.classList.toggle('warn', left < 10 * 60_000);
    timer.classList.toggle('bad', left < 5 * 60_000);
    if (left <= 0 && !finished) finish(true);
  };
  const interval = setInterval(tick, 1000);
  window.addEventListener('hashchange', () => clearInterval(interval), { once: true });

  const panes = katas.map((k, i) => problemPane(k, metas[i], m));
  const tabs = h('div.iv-tabs', katas.map((k, i) => h(`button.tab${i === 0 ? '.active' : ''}`, { type: 'button', onclick: e => {
    tabs.querySelectorAll('.tab').forEach(t => t.classList.remove('active'));
    e.currentTarget.classList.add('active');
    panes.forEach((p, j) => { p.el.hidden = j !== i; });
  } }, `Problem ${i + 1}: ${k.title}`)));
  panes.forEach((p, j) => { p.el.hidden = j !== 0; });

  async function finish(timeUp) {
    if (finished) return;
    if (!timeUp && !(await ask('Finish the interview and score it?', { ok: 'Finish' }))) return;
    finished = true;
    clearInterval(interval);
    if (location.hash !== route) return;
    rubric(page, katas, metas, m, Math.min(Date.now(), end) - m.startedAt, timeUp);
  }

  page('practice',
    h('div.track-head',
      h('div', h('div.eyebrow', h('a', { href: '#/katas' }, 'Katas'), ' · Mock interview'), h('h2.track-title', `${katas.length} problems, ${MOCK_MINUTES} minutes`)),
      h('div.kata-clock', timer, h('span.small.muted', 'left'), h('button.btn.ghost', { type: 'button', onclick: () => finish(false) }, 'Finish and score'))),
    tabs,
    panes.map(p => p.el));
  tick();
}

function problemPane(kata, meta, m) {
  const st = m.p[kata.id] ||= { approach: '', time: '', space: '', locked: false, runs: 0, hints: 0, last: null };
  const save = () => game.save();
  const draftKey = `mock:${kata.id}`;
  const panel = h('div.output', { hidden: true });
  const status = h('span.muted.small');
  const editorBox = h('div.iv-code', { hidden: !st.locked });

  const approach = h('textarea.iv-approach', {
    rows: 6, placeholder: 'Clarifying questions and answers you assume.\nBrute force: ... (time, space).\nBetter: ... because ...\nEdge cases: empty input, one item, duplicates, ...',
    value: st.approach, disabled: st.locked, oninput: e => { st.approach = e.target.value; save(); lockBtn.disabled = !ready(); },
  });
  const select = (key, label) => h('label.iv-select', label, h('select', { disabled: st.locked, onchange: e => { st[key] = e.target.value; save(); lockBtn.disabled = !ready(); } },
    h('option', { value: '' }, 'choose'), COMPLEXITIES.map(c => h('option', { value: c, selected: st[key] === c }, c))));
  const ready = () => st.approach.trim().length >= 40 && st.time && st.space;
  const lockBtn = h('button.btn.primary', { type: 'button', disabled: !ready() || st.locked, onclick: () => {
    st.locked = true; st.lockedAt = Date.now(); save();
    approach.disabled = true; lockBtn.disabled = true;
    approachBox.querySelectorAll('select').forEach(x => { x.disabled = true; });
    editorBox.hidden = false; editor.focus();
  } }, st.locked ? 'Approach locked in' : 'Lock in my approach and start coding');
  const approachBox = h('div.iv-approach-box',
    h('div.iv-head', h('b', 'Before you code: say it, then write it down'), h('span.small.muted', 'An interviewer wants your plan first. At least a few sentences, and the complexity you expect.')),
    approach,
    h('div.iv-selects', select('time', 'Time'), select('space', 'Space'), lockBtn));

  const editor = createEditor({
    value: game.state.drafts[draftKey] ?? kata.starter ?? '',
    language: 'csharp',
    minLines: 14,
    assist: false,
    onChange: v => { game.state.drafts[draftKey] = v; save(); },
    onRun: () => check(),
  });
  const hintBox = h('div.kata-hints');
  const showHint = i => hintBox.append(h('div.callout', { html: md(`**Hint ${i + 1}.** ${kata.hints[i]}`) }));
  for (let i = 0; i < st.hints; i++) showHint(i);
  const hintBtn = (kata.hints || []).length ? h('button.btn.ghost', { type: 'button', disabled: st.hints >= kata.hints.length, onclick: () => {
    if (st.hints >= kata.hints.length) return;
    showHint(st.hints); st.hints++; save();
    if (st.hints >= kata.hints.length) hintBtn.disabled = true;
  } }, '💡 Ask for a hint') : null;
  const checkBtn = h('button.btn.primary', { type: 'button', onclick: () => check() }, 'Run the hidden checks');
  async function check() {
    if (checkBtn.disabled) return;
    checkBtn.disabled = true; status.textContent = 'Running the hidden tests…';
    try {
      const r = await api(`katas/${encodeURIComponent(kata.id)}/check`, { code: editor.value });
      editor.mark(r.diagnostics);
      renderRunOutput(panel, r, { code: editor.value, task: kata.prompt, lang: 'csharp' });
      st.runs++;
      st.last = { passed: r.passed, compiled: r.compiled, tests: (r.tests || []).map(t => ({ name: t.name, pass: t.pass })) };
      if (r.passed && !st.solvedAt) st.solvedAt = Date.now();
      save();
    } catch { panel.hidden = false; panel.replaceChildren(h('div.diag.error', 'Could not reach the dojo server.')); }
    checkBtn.disabled = false; status.textContent = st.runs ? `${st.runs} run${st.runs === 1 ? '' : 's'} so far` : '';
  }
  status.textContent = st.runs ? `${st.runs} run${st.runs === 1 ? '' : 's'} so far` : '';
  editorBox.append(editor.el, h('div.code-tools', checkBtn, hintBtn, status, h('span.spacer'), h('span.muted.small', 'In a real interview there are no hidden tests: test by hand first.')), hintBox, panel);

  const el = h('div.code-step.iv-pane',
    h('div.iv-bar', h('span.iv-chip.pattern', 'Pattern hidden: name it yourself'), h(`span.kata-diff.${kata.difficulty}`, kata.difficulty), h('span.small.muted', `aim for about ${kata.minutes} min`)),
    h('div.prompt', { html: md(kata.prompt) }),
    approachBox,
    editorBox);
  return { el, meta };
}

async function rubric(page, katas, metas, m, ms, timeUp) {
  const s = ks();
  const refs = await Promise.all(katas.map(k => api(`katas/${encodeURIComponent(k.id)}/solution`).catch(() => ({}))));
  const rows = katas.map((k, i) => {
    const st = m.p[k.id] || {};
    const tests = st.last?.tests || [];
    const perfRows = tests.filter(t => t.name.startsWith('Performance: '));
    const edgeRows = tests.filter(t => t.name.startsWith('Edge case: '));
    const cx = refs[i].complexity || {};
    return {
      id: k.id, title: k.title, pattern: metas[i]?.pattern || '', passed: !!st.last?.passed,
      checks: [tests.filter(t => t.pass).length, tests.length],
      perf: perfRows.length ? perfRows.every(t => t.pass) : null,
      edge: [edgeRows.filter(t => t.pass).length, edgeRows.length],
      runs: st.runs || 0, hints: st.hints || 0, time: st.time || '', space: st.space || '',
      timeOk: sameBigO(st.time, cx.time), spaceOk: sameBigO(st.space, cx.space), approach: (st.approach || '').trim().length >= 40 && !!st.locked,
      ref: cx,
    };
  });
  const self = {};
  // Points: per problem correctness 3, performance 1, edge cases 1, complexity 2, approach first 1, few runs 1; plus 6 self checks.
  const auto = r => (r.passed ? 3 : r.checks[1] ? 3 * r.checks[0] / r.checks[1] * 0.5 : 0) + (r.perf !== false && r.passed ? 1 : 0)
    + (r.edge[1] ? r.edge[0] / r.edge[1] : r.passed ? 1 : 0) + (r.timeOk ? 1 : 0) + (r.spaceOk ? 1 : 0) + (r.approach ? 1 : 0) + (r.runs > 0 && r.runs <= 3 ? 1 : 0) - Math.min(1, r.hints * 0.34);
  const maxAuto = 9;
  const score = () => Math.max(0, Math.round(100 * (rows.reduce((a, r) => a + auto(r), 0) + Object.values(self).filter(Boolean).length) / (rows.length * maxAuto + SELF.length)));
  const scoreEl = h('b.iv-bigscore');
  const paintScore = () => { const v = score(); scoreEl.textContent = `${v}%`; scoreEl.className = `iv-bigscore ${band(v)}`; };

  const mark = (ok, text) => h(`div.iv-item.${ok === null ? 'na' : ok ? 'ok' : 'no'}`, h('span.iv-mark', ok === null ? '–' : ok ? '✓' : '✗'), h('span', { html: md(text) }));
  const problemCard = (r, i) => h('section.panel.iv-rub',
    h('h3', `Problem ${i + 1}: ${r.title}`, h('span.iv-chip.pattern', r.pattern)),
    mark(r.passed, r.checks[1] ? `**Correctness:** ${r.checks[0]} of ${r.checks[1]} hidden checks passed on your last run.` : '**Correctness:** never ran the checks.'),
    mark(r.perf === null ? null : r.perf && r.passed, r.perf === null ? '**Performance:** not reached.' : r.perf ? '**Performance:** the large input finished in time.' : '**Performance:** too slow on the large input. Look for a loop inside a loop.'),
    mark(r.edge[1] ? r.edge[0] === r.edge[1] : null, r.edge[1] ? `**Edge cases:** ${r.edge[0]} of ${r.edge[1]} edge-case checks passed.` : '**Edge cases:** not reached.'),
    mark(r.timeOk, `**Complexity:** you said time ${r.time || '?'}, space ${r.space || '?'}; the reference is time ${r.ref.time || '?'}, space ${r.ref.space || '?'}.${r.timeOk && r.spaceOk ? '' : r.timeOk ? ' The space is written differently: is yours the same bound, or worse?' : ' If yours differs, can you say why in one sentence?'}`),
    mark(r.approach, r.approach ? '**Approach first:** you wrote your plan before coding.' : '**Approach first:** no plan was written before coding.'),
    mark(r.runs > 0 && r.runs <= 3, `**Testing:** ${r.runs} run${r.runs === 1 ? '' : 's'} of the hidden checks${r.runs > 3 ? ': guessing against the tests. Trace your code by hand with a small case first.' : '.'}`),
    r.hints > 0 && mark(false, `**Hints:** ${r.hints} used. Fine in an interview if you ask early and say what you are stuck on.`),
    h('div.iv-links', h('a', { href: `#/katas/${r.id}` }, 'Open it as a kata, with the reference solution and its trace')));

  const selfBox = h('section.panel', h('h3', 'Communication: score yourself honestly'),
    h('p.small.muted', 'Nobody watched, so these are yours to judge. Each one is something interviewers write down.'),
    SELF.map(([key, text]) => h('label.iv-self', h('input', { type: 'checkbox', onchange: e => { self[key] = e.target.checked; paintScore(); } }), h('span', text))));

  const saveBtn = h('button.btn.primary', { type: 'button', onclick: () => {
    s.mocks.push({ at: Date.now(), day: game.dayKey(), ms, score: score(), self: { ...self },
      problems: rows.map(({ ref, ...r }) => ({ ...r, edge: r.edge, checks: r.checks })) });
    if (s.mocks.length > 30) s.mocks.splice(0, s.mocks.length - 30);
    for (const k of katas) delete game.state.drafts[`mock:${k.id}`];
    delete s.mockActive;
    const solvedAll = rows.filter(r => r.passed).length;
    if (solvedAll) game.addXp(20 * solvedAll, 'practice');
    game.save(true);
    mockView(page);   // the hash is already #/katas/mock, so re-render here
  } }, 'Save to my history');
  const discardBtn = h('button.btn.ghost', { type: 'button', onclick: async () => {
    if (!(await ask('Discard this mock interview without saving it?', { ok: 'Discard', danger: true }))) return;
    for (const k of katas) delete game.state.drafts[`mock:${k.id}`];
    delete s.mockActive; game.save(true); mockView(page);   // the hash is already #/katas/mock, so re-render here
  } }, 'Discard');

  page('practice',
    h('div.track-head',
      h('div', h('div.eyebrow', h('a', { href: '#/katas/mock' }, 'Mock interview'), ' · Rubric'),
        h('h2.track-title', timeUp ? 'Time is up' : 'Interview finished'),
        h('p.muted', `${clock(ms)} used of ${MOCK_MINUTES}:00. ${rows.filter(r => r.passed).length} of ${rows.length} solved.`)),
      h('div.iv-scorebox', scoreEl, h('span.small.muted', 'rubric score'))),
    rows.map(problemCard),
    selfBox,
    h('div.iv-actions', saveBtn, discardBtn, h('a.btn.ghost', { href: '#/track/interview' }, 'Back to the problem sets')));
  paintScore();
}
