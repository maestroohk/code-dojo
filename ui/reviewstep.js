// Code review practice: a pull request viewer the learner reviews like the real thing.
//
//   reviewStep(step, ctx)   the "review" lesson step (registered in steps.js)
//   prViewer(step, opts)    the viewer itself: PR header, files as unified or split diffs, line comments with a category,
//                           a verdict, and after submitting the senior reviewer's comments drawn into the diff
//   prDiffCard(card)        "prdiff" on a learn card: a read-only diff with example review comments on its lines
//
// The server parses the diffs and grades the review (server/ReviewSteps.cs): the step arrives with its files already
// split into hunks and rows and without its issues, and POST /api/review/check answers with what was caught.
import { h, md, inline, api, highlight } from './util.js';
import * as game from './game.js';

export const CATEGORIES = [
  { id: 'bug', label: 'Bug', hint: 'It does the wrong thing for some input, timing or state' },
  { id: 'security', label: 'Security', hint: 'It can be abused, or it leaks something' },
  { id: 'performance', label: 'Performance', hint: 'Slow or wasteful once the data is real' },
  { id: 'design', label: 'Design', hint: 'API shape, structure, naming of public things, compatibility' },
  { id: 'tests', label: 'Tests', hint: 'Missing, weak or flaky tests' },
  { id: 'readability', label: 'Readability / nit', hint: 'Optional polish: the author may take it or leave it' },
];
const CAT_LABEL = Object.fromEntries(CATEGORIES.map(c => [c.id, c.label]));
const SEVERITY = { blocking: 'Blocking', 'should-fix': 'Should fix', nit: 'Nit' };
const VERDICTS = [
  { id: 'comment', label: 'Comment', text: 'Feedback without approving. The author can still merge.' },
  { id: 'approve', label: 'Approve', text: 'Good to merge. Any comments are optional.' },
  { id: 'request-changes', label: 'Request changes', text: 'Something must be fixed before this merges.' },
];
const STATUS = { modified: ['M', 'Modified'], added: ['A', 'Added'], deleted: ['D', 'Deleted'], renamed: ['R', 'Renamed'] };

const narrow = () => window.matchMedia('(max-width: 760px)').matches;
/** replaceChildren that takes what h() takes: nested arrays, and null or false for "nothing here". */
export const put = (el, ...items) => el.replaceChildren(...items.flat(Infinity).filter(x => x != null && x !== false && x !== ''));
const plural = (n, word) => `${n} ${word}${n === 1 ? '' : 's'}`;
const isDel = row => row.kind === 'del';
const lineOf = row => (isDel(row) ? row.old : row.new);
const sideOf = row => (isDel(row) ? 'old' : 'new');

/** A round badge with a person's initials, coloured by their name. */
function avatar(name) {
  const words = String(name || '?').trim().split(/\s+/);
  const initials = (words[0][0] + (words.length > 1 ? words[words.length - 1][0] : '')).toUpperCase();
  let hue = 0;
  for (const ch of String(name)) hue = (hue * 31 + ch.charCodeAt(0)) % 360;
  return h('span.prv-avatar', { 'aria-hidden': 'true', style: { '--h': String(hue) } }, initials);
}

const catChip = id => h(`span.prv-chip.cat-${id}`, CAT_LABEL[id] || id);
const sevChip = id => h(`span.prv-chip.sev-${id}`, SEVERITY[id] || id);

/** GitHub's five little squares: how much of the change is additions. */
function statBlocks(adds, dels) {
  const total = adds + dels;
  const green = total === 0 ? 0 : Math.max(adds > 0 ? 1 : 0, Math.min(dels > 0 ? 4 : 5, Math.round((adds / total) * 5)));
  const red = total === 0 ? 0 : 5 - green;
  return h('span.prv-blocks', { 'aria-hidden': 'true' }, [...Array(5)].map((_, i) => h(`i${i < green ? '.add' : i < green + red ? '.del' : ''}`)));
}

/** A GitHub-style suggestion: the lines it replaces in red, the proposed lines in green. */
function suggestionBlock(original, suggestion, lang) {
  const line = (kind, text) => h(`div.prv-sline.${kind}`, h('span.prv-sign', kind === 'add' ? '+' : '-'), h('span.prv-text', { html: highlight(text, lang) }));
  return h('div.prv-sugg', h('div.prv-sugg-head', 'Suggested change'),
    h('div.prv-sugg-body', (original || []).map(t => line('del', t)), String(suggestion).replace(/\n$/, '').split('\n').map(t => line('add', t))));
}

/** A comment's text: Markdown, with ```suggestion blocks drawn as suggested changes against the lines commented on. */
function commentBody(text, original, lang) {
  const parts = String(text || '').split(/```suggestion[^\n]*\n([\s\S]*?)```/);
  return h('div.prv-body', parts.map((part, i) => (i % 2 ? suggestionBlock(original, part, lang) : part.trim() && h('div.prv-md', { html: md(part.trim()) }))));
}

/** Rows of a hunk paired for the split view: context on both sides, a run of removals beside the additions that replace it. */
function pairs(rows) {
  const out = [];
  for (let i = 0; i < rows.length;) {
    if (rows[i].kind === 'ctx') { out.push([rows[i], rows[i]]); i++; continue; }
    const dels = [], adds = [];
    while (i < rows.length && rows[i].kind === 'del') dels.push(rows[i++]);
    while (i < rows.length && rows[i].kind === 'add') adds.push(rows[i++]);
    for (let k = 0; k < Math.max(dels.length, adds.length); k++) out.push([dels[k] || null, adds[k] || null]);
  }
  return out;
}

/**
 * One file's diff as a table. `threads` maps a row index to the nodes shown under that row (comments, a form).
 * `pick(row, event)` makes line numbers clickable; leave it out for a read-only diff.
 */
function diffTable(file, { split = false, threads = new Map(), pick = null } = {}) {
  const html = row => (row.html ??= highlight(row.text, file.lang));
  const cols = split ? 4 : 3;
  const under = indexes => [...new Set(indexes)].filter(i => threads.has(i)).map(i =>
    h('tr.prv-thread', h('td', { colSpan: cols }, h('div.prv-thread-in', threads.get(i)))));
  const num = (row, n) => h(`td.prv-ln${pick && row ? '.pick' : ''}`, row && pick ? { onclick: e => pick(row, e), title: 'Comment on this line (Shift+click for a range)' } : null, n ?? '');
  const plus = row => pick && h('button.prv-plus', { type: 'button', tabIndex: -1, 'aria-label': `Comment on line ${lineOf(row)}`, title: 'Comment on this line (Shift+click another line for a range)', onclick: e => pick(row, e) }, '+');
  const code = (row, extra = '') => (row
    ? h(`td.prv-code.${row.kind}${extra}`, split ? { dataset: { row: row.index } } : null, plus(row), h('span.prv-sign', { 'aria-hidden': 'true' }, row.kind === 'add' ? '+' : row.kind === 'del' ? '-' : ' '), h('span.prv-text', { html: html(row) }))
    : h(`td.prv-code.none${extra}`));

  const body = [];
  for (const hunk of file.hunks) {
    body.push(h('tr.prv-hunk', h('td', { colSpan: cols }, h('span.prv-hunk-in', hunk.header))));
    if (!split) {
      for (const row of hunk.rows)
        body.push(h(`tr.prv-row.${row.kind}`, { dataset: { row: row.index } }, num(row, row.old), num(row, row.new), code(row)), ...under([row.index]));
    } else {
      for (const [left, right] of pairs(hunk.rows)) {
        body.push(h('tr.prv-row.split',
          num(left, left?.old), code(left, '.left'), num(right, right?.new), code(right, '.right')),
          ...under([left?.index, right?.index].filter(i => i != null)));
      }
    }
  }
  return h(`table.prv-diff${split ? '.split' : ''}`, h('tbody', body));
}

/** Keeps --prv-w (the visible width of a scrolling diff) current, so comment threads stay in view while code scrolls sideways. */
function trackWidth(scroller) {
  const set = () => scroller.style.setProperty('--prv-w', `${scroller.clientWidth}px`);
  const ro = new ResizeObserver(set);
  ro.observe(scroller);
  set();
  return () => ro.disconnect();
}

// ------------------------------------------------------------------------------------------------ the viewer

/**
 * @param step  a review step as the server sends it: { id, pr, files: [{ path, lang, status, hunks: [{ header, rows }] }] }
 * @param opts  { draftKey, onChange } draftKey keeps comments and the verdict across reloads; onChange fires when the review changes
 */
export function prViewer(step, { draftKey = null, onChange = () => {} } = {}) {
  const files = step.files || [];
  const pr = step.pr || {};
  const reviewer = step.reviewer || 'Senior reviewer';
  const flat = files.map(f => f.hunks.flatMap(hk => hk.rows));
  const rowAt = (f, index) => flat[f].find(r => r.index === index);
  const findRow = (f, side, line) => flat[f].find(r => (side === 'old' ? r.old === line && r.kind !== 'add' : r.new === line));
  const cleanups = [];

  const st = {
    comments: [],            // { id, f (file index, -1 = the whole pull request), first, last (row indexes), category, text }
    verdict: null,
    split: (() => { try { return localStorage.getItem('prv:split') === '1'; } catch { return false; } })(),
    collapsed: new Set(), viewed: new Set(),
    sel: null,               // { f, a, b }: a line range being picked (anchor and head row indexes)
    cursor: null,            // { f, row }: the keyboard's line
    form: null,              // { f, first, last, category, text, editing }
    result: null, outcomes: new Map(), locked: false,
  };
  let nextId = 1;

  // ---- draft
  try {
    const saved = draftKey && JSON.parse(localStorage.getItem(draftKey) || 'null');
    if (saved) {
      st.verdict = VERDICTS.some(v => v.id === saved.verdict) ? saved.verdict : null;
      for (const c of saved.comments || []) {
        const f = c.file == null ? -1 : files.findIndex(x => x.path === c.file);
        if (f === -1 && c.file != null) continue;
        if (f >= 0 && (!rowAt(f, c.first) || !rowAt(f, c.last))) continue;
        st.comments.push({ id: nextId++, f, first: c.first, last: c.last, category: c.category, text: String(c.text || '') });
      }
    }
  } catch { /* a broken draft is no draft */ }
  const persist = () => {
    if (!draftKey) return;
    try { localStorage.setItem(draftKey, JSON.stringify({ verdict: st.verdict, comments: st.comments.map(c => ({ file: c.f < 0 ? null : files[c.f].path, first: c.first, last: c.last, category: c.category, text: c.text })) })); } catch { /* private mode */ }
  };

  const whereText = c => {
    if (c.f < 0) return 'on the pull request';
    const a = rowAt(c.f, c.first), b = rowAt(c.f, c.last);
    const name = r => `${lineOf(r)}${isDel(r) ? ' (removed)' : ''}`;
    return c.first === c.last ? `line ${name(a)}` : `lines ${name(a)} to ${name(b)}`;
  };
  const originalOf = (f, first, last) => (f < 0 ? [] : flat[f].filter(r => r.index >= first && r.index <= last && r.new != null).map(r => r.text));

  // ---- elements
  const resultEl = h('div.prv-result', { hidden: true, tabIndex: -1, 'aria-live': 'polite' });
  const filesNav = h('div.prv-filenav', { role: 'navigation', 'aria-label': 'Files changed' });
  const boxEl = h('section.prv-box', { 'aria-label': 'Finish your review' });
  const splitBtn = h('div.prv-view', { role: 'group', 'aria-label': 'Diff layout' },
    ['Unified', 'Split'].map((name, i) => h('button.prv-viewbtn', { type: 'button', onclick: () => { st.split = !!i; try { localStorage.setItem('prv:split', i ? '1' : '0'); } catch { /* ignore */ } paintAll(); } }, name)));
  const fileEls = files.map((file, f) => {
    const scroller = h('div.prv-scroll', {
      tabIndex: 0, role: 'group',
      'aria-label': `Diff of ${file.path}. Arrow keys move line by line, J and K jump between changes, Enter comments on the line.`,
      onkeydown: e => onKey(e, f),
      onfocus: () => { if (st.cursor?.f !== f) { st.cursor = { f, row: firstChange(f) }; paintMarks(); } },
    });
    cleanups.push(trackWidth(scroller));
    const count = h('span.prv-count', { hidden: true });
    const viewed = h('input', { type: 'checkbox', onchange: e => { e.target.checked ? (st.viewed.add(f), st.collapsed.add(f)) : (st.viewed.delete(f), st.collapsed.delete(f)); paintFile(f); paintNav(); } });
    const caret = h('button.prv-caret', { type: 'button', 'aria-expanded': 'true', 'aria-label': `Collapse ${file.path}`, onclick: () => { st.collapsed.has(f) ? st.collapsed.delete(f) : st.collapsed.add(f); paintFile(f); } }, '▾');
    const [letter, word] = STATUS[file.status] || STATUS.modified;
    const el = h('section.prv-file', { id: `prv-file-${f}` },
      h('header.prv-file-head', caret,
        h(`span.prv-status.${file.status}`, { title: word }, letter),
        h('span.prv-path.mono', file.oldPath && file.oldPath !== file.path ? [h('span.muted', file.oldPath), ' → '] : null, file.path),
        count, h('span.spacer'),
        h('span.prv-stat', h('span.add', `+${file.additions}`), ' ', h('span.del', `−${file.deletions}`), statBlocks(file.additions, file.deletions)),
        h('label.prv-viewed', viewed, 'Viewed')),
      scroller);
    return { el, scroller, count, caret, viewed };
  });

  const checks = pr.checks || [];
  const el = h('div.prv',
    resultEl,
    h('header.prv-head',
      h('div.prv-title', h('h3', pr.title || step.title, pr.number != null && h('span.prv-num', ` #${pr.number}`))),
      h('div.prv-meta',
        h('span.prv-state', 'Open'),
        avatar(pr.author), h('span', h('b', pr.author || 'Someone'), ' wants to merge into ', h('code', pr.base || 'main'), pr.branch && [' from ', h('code', pr.branch)])),
      h('div.prv-facts',
        pr.ticket && h('span.prv-fact', { title: 'Linked ticket' }, h('span.prv-fact-k', 'Ticket'), pr.ticket),
        checks.length > 0 && h('span.prv-fact', { title: 'What the pipeline says. Green checks mean it builds and the existing tests pass, not that it is right.' },
          h('span.prv-fact-k', 'Checks'), checks.map(c => h(`span.prv-check.${c.status}`, { title: c.status }, { pass: '✓', fail: '✕', pending: '●', skipped: '–' }[c.status] || '', ' ', c.name))),
        h('span.prv-fact', h('span.prv-fact-k', 'Changes'), `${plural(files.length, 'file')} `, h('span.add', `+${files.reduce((n, f) => n + f.additions, 0)}`), ' ', h('span.del', `−${files.reduce((n, f) => n + f.deletions, 0)}`))),
      h('details.prv-desc', { open: true }, h('summary', 'Description'), h('div.prv-md', { html: md(Array.isArray(pr.body) ? pr.body.join('\n') : pr.body || '*No description provided.*') }))),
    h('div.prv-toolbar', filesNav, h('span.spacer'), splitBtn),
    h('p.prv-keys.muted.small', 'Click a line number to comment, Shift+click another for a range. With a diff focused: ',
      h('kbd', 'j'), ' ', h('kbd', 'k'), ' next and previous change, ', h('kbd', '↑'), ' ', h('kbd', '↓'), ' line by line (Shift for a range), ', h('kbd', 'Enter'), ' comment.'),
    (step.problems || []).map(p => h('div.callout.warn', p)),
    fileEls.map(x => x.el),
    boxEl);

  // ---- picking lines, the keyboard
  const firstChange = f => (flat[f].find(r => r.kind !== 'ctx') || flat[f][0]).index;
  /** Where each run of changed lines starts: the stops of j and k, across all files. */
  const stops = files.flatMap((_, f) => flat[f].filter((r, i, all) => r.kind !== 'ctx' && (i === 0 || all[i - 1].kind === 'ctx' || all[i - 1].index !== r.index - 1)).map(r => ({ f, row: r.index })));

  function pick(f, row, e) {
    if (st.locked) return;
    st.sel = e?.shiftKey && st.sel?.f === f ? { f, a: st.sel.a, b: row.index } : { f, a: row.index, b: row.index };
    st.cursor = { f, row: row.index };
    openForm();
  }

  function openForm(editing = null) {
    const before = st.form;
    if (editing) st.form = { f: editing.f, first: editing.first, last: editing.last, category: editing.category, text: editing.text, editing: editing.id };
    else if (st.sel) {
      const [first, last] = [Math.min(st.sel.a, st.sel.b), Math.max(st.sel.a, st.sel.b)];
      // Picking another line while a comment is being written moves the comment there, text and all.
      st.form = { f: st.sel.f, first, last, category: before && !before.editing ? before.category : null, text: before && !before.editing ? before.text : '', editing: null };
    } else st.form = { f: -1, first: 0, last: 0, category: null, text: '', editing: null };
    if (before && before.f >= 0 && before.f !== st.form.f) paintFile(before.f);
    if (st.form.f >= 0) { st.collapsed.delete(st.form.f); paintFile(st.form.f); } else paintBox();
    if (before?.f === -1 && st.form.f !== -1) paintBox();
    el.querySelector('.prv-form textarea')?.focus({ preventScroll: false });
  }

  function closeForm(refocus = true) {
    const fm = st.form;
    if (!fm) return;
    st.form = null; st.sel = null;
    if (fm.f >= 0) { paintFile(fm.f); if (refocus) fileEls[fm.f].scroller.focus({ preventScroll: true }); } else paintBox();
  }

  function saveForm() {
    const fm = st.form;
    if (!fm || !fm.category || fm.text.trim().length < 3) return;
    const existing = fm.editing && st.comments.find(c => c.id === fm.editing);
    if (existing) { Object.assign(existing, { category: fm.category, text: fm.text.trim() }); st.outcomes.delete(existing.id); }
    else st.comments.push({ id: nextId++, f: fm.f, first: fm.first, last: fm.last, category: fm.category, text: fm.text.trim() });
    changed();
    closeForm();
    paintNav(); paintBox();
  }

  function changed() { persist(); onChange(); }

  function moveCursor(f, row, { extend = false, scroll = 'nearest' } = {}) {
    if (extend && !st.locked) st.sel = st.sel?.f === f ? { ...st.sel, b: row } : { f, a: st.cursor?.f === f ? st.cursor.row : row, b: row };
    else if (!st.form) st.sel = null;
    st.cursor = { f, row };
    if (st.collapsed.has(f)) { st.collapsed.delete(f); paintFile(f); }
    paintMarks();
    fileEls[f].scroller.querySelector(`[data-row="${row}"]`)?.scrollIntoView({ block: scroll, behavior: 'smooth' });
  }

  function onKey(e, f) {
    if (e.target.closest('textarea, input, button, a, select') || e.ctrlKey || e.metaKey || e.altKey) return;
    const rows = flat[f];
    const at = Math.max(0, rows.findIndex(r => r.index === (st.cursor?.f === f ? st.cursor.row : firstChange(f))));
    const key = e.key.length === 1 ? e.key.toLowerCase() : e.key;
    if (key === 'ArrowDown' || key === 'ArrowUp') {
      const next = rows[Math.min(rows.length - 1, Math.max(0, at + (key === 'ArrowDown' ? 1 : -1)))];
      moveCursor(f, next.index, { extend: e.shiftKey });
    } else if (key === 'j' || key === 'k') {
      const here = stops.findIndex(s => s.f === f && s.row === rows[at].index);
      const pos = stops.filter(s => s.f < f || (s.f === f && s.row <= rows[at].index)).length;   // stops at or before the cursor
      const target = key === 'j' ? stops[pos] : stops[(here >= 0 ? pos - 1 : pos) - 1];
      if (!target) return;
      moveCursor(target.f, target.row, { scroll: 'center' });
      fileEls[target.f].scroller.focus({ preventScroll: true });
    } else if (key === 'Enter' || key === 'c') {
      if (st.locked) return;
      if (!st.sel || st.sel.f !== f) st.sel = { f, a: rows[at].index, b: rows[at].index };
      openForm();
    } else if (key === 'Escape') {
      if (st.form) closeForm(); else { st.sel = null; paintMarks(); }
    } else return;
    e.preventDefault();
    e.stopPropagation();   // the lesson player's own Enter means "Check": not while a diff has the focus
  }

  // ---- cards
  function outcomeNote(c) {
    const o = st.outcomes.get(c.id);
    if (!o || o.outcome === 'invalid') return null;
    if (o.outcome === 'hit') {
      const issue = st.result?.full && st.result.issues.find(i => i.id === o.issue);
      const other = issue && issue.category !== c.category && !issue.categoryOk;
      return h('div.prv-outcome.good', h('b', '✓ A senior reviewer raises this too.'), issue ? ' Compare your wording with theirs.' : '',
        other ? ` They file it under ${CAT_LABEL[issue.category]}, not ${CAT_LABEL[c.category]}.` : '');
    }
    if (o.outcome === 'fine') return h('div.prv-outcome.info', h('b', 'This code is fine. '), h('span', { html: md(o.note || '') }));
    if (o.outcome === 'general') return h('div.prv-outcome.muted', 'A summary comment: fine to leave, and not scored.');
    return h('div.prv-outcome.muted', c.category === 'readability'
      ? 'Not something the senior reviewer raised. As a nit that is harmless: the author may take it or leave it.'
      : 'Not something the senior reviewer raised. If you are sure, keep it; if you are not, ask it as a question; if it is taste, mark it as a nit.');
  }

  function myCard(c) {
    const lang = c.f >= 0 ? files[c.f].lang : 'plain';
    return h('div.prv-card.mine', avatar('You'),
      h('div.prv-card-main',
        h('div.prv-card-head', h('b', 'You'), catChip(c.category), h('span.muted.small', whereText(c)), h('span.spacer'),
          !st.locked && h('button.mini', { type: 'button', onclick: () => openForm(c) }, 'Edit'),
          !st.locked && h('button.mini', { type: 'button', 'aria-label': `Delete your comment ${whereText(c)}`, onclick: () => { st.comments = st.comments.filter(x => x !== c); st.outcomes.delete(c.id); changed(); c.f >= 0 ? paintFile(c.f) : 0; paintNav(); paintBox(); } }, 'Delete')),
        commentBody(c.text, originalOf(c.f, c.first, c.last), lang),
        outcomeNote(c)));
  }

  function seniorCard(issue, lang) {
    return h(`div.prv-card.senior.sev-${issue.severity}${issue.found ? '.found' : '.missed'}`, { dataset: { issue: issue.id }, tabIndex: -1 }, avatar(reviewer),
      h('div.prv-card-main',
        h('div.prv-card-head', h('b', reviewer), sevChip(issue.severity), catChip(issue.category), h('span.spacer'),
          h(`span.prv-caught.${issue.found ? 'yes' : 'no'}`, issue.found ? '✓ You caught it' : 'You missed it')),
        h('div.prv-issue-title', { html: inline(issue.title) }),
        h('div.prv-md', { html: md(issue.why) }),
        issue.suggestion != null && suggestionBlock(issue.original, issue.suggestion, lang)));
  }

  const fineCard = fine => h('div.prv-card.fine', h('span.prv-fine-mark', { 'aria-hidden': 'true' }, '✓'),
    h('div.prv-card-main', h('div.prv-card-head', h('b', 'Looks suspicious, is fine')), h('div.prv-md', { html: md(fine.why) })));

  function formEl() {
    const fm = st.form;
    const general = fm.f < 0;
    const save = h('button.btn.primary.small', { type: 'button', onclick: saveForm }, fm.editing ? 'Save comment' : 'Add comment');
    const need = h('span.muted.small');
    const sync = () => {
      const ok = fm.category && fm.text.trim().length >= 3;
      save.disabled = !ok;
      need.textContent = ok ? 'Ctrl+Enter to add' : !fm.category ? 'Pick what kind of comment it is.' : 'Write the comment.';
    };
    const ta = h('textarea.prv-ta', {
      rows: 4, 'aria-label': 'Your comment', value: fm.text,
      placeholder: general ? 'Something about the pull request as a whole: missing tests, its size, its description…' : 'What is wrong, why it matters, and what you would do instead.',
      oninput: e => { fm.text = e.target.value; sync(); },
      onkeydown: e => {
        if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) { e.preventDefault(); saveForm(); }
        else if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); closeForm(); }
      },
    });
    const chips = CATEGORIES.map(c => h(`button.prv-cat.cat-${c.id}`, {
      type: 'button', role: 'radio', 'aria-checked': String(fm.category === c.id), title: c.hint,
      onclick: () => { fm.category = c.id; chips.forEach((b, i) => b.setAttribute('aria-checked', String(CATEGORIES[i].id === c.id))); sync(); ta.focus(); },
    }, c.label));
    const original = originalOf(fm.f, fm.first, fm.last);
    const suggest = !general && original.length > 0 && h('button.mini', {
      type: 'button', title: 'Insert the selected lines as a suggestion block and edit them into what you propose',
      onclick: () => {
        const block = `${ta.value && !ta.value.endsWith('\n') ? '\n' : ''}\`\`\`suggestion\n${original.join('\n')}\n\`\`\`\n`;
        ta.setRangeText(block, ta.selectionStart, ta.selectionEnd, 'end');
        fm.text = ta.value; sync(); ta.focus();
      },
    }, '± Suggest a change');
    sync();
    return h('div.prv-form',
      h('div.prv-form-head', h('b', fm.editing ? 'Edit your comment ' : 'Comment '), general ? 'on the whole pull request' : `on ${whereText(fm)}`),
      h('div.prv-cats', { role: 'radiogroup', 'aria-label': 'What kind of comment is it?' }, chips),
      ta,
      h('div.prv-form-foot', suggest, need, h('span.spacer'), h('button.btn.ghost.small', { type: 'button', onclick: () => closeForm() }, 'Cancel'), save));
  }

  // ---- painting
  function threadsFor(f) {
    const map = new Map();
    const put = (index, node) => { if (!map.has(index)) map.set(index, []); map.get(index).push(node); };
    for (const c of st.comments) if (c.f === f && !(st.form?.editing === c.id)) put(c.last, myCard(c));
    if (st.result?.full) {
      for (const issue of st.result.issues) if (issue.file === files[f].path) { const row = findRow(f, issue.side, issue.end); if (row) put(row.index, seniorCard(issue, files[f].lang)); }
      for (const fine of st.result.fine) if (fine.file === files[f].path) { const row = findRow(f, fine.side, fine.end); if (row) put(row.index, fineCard(fine)); }
    }
    if (st.form && st.form.f === f) put(st.form.last, formEl());
    return map;
  }

  function paintFile(f) {
    const x = fileEls[f];
    const closed = st.collapsed.has(f);
    x.el.classList.toggle('collapsed', closed);
    x.caret.textContent = closed ? '▸' : '▾';
    x.caret.setAttribute('aria-expanded', String(!closed));
    x.caret.setAttribute('aria-label', `${closed ? 'Expand' : 'Collapse'} ${files[f].path}`);
    x.viewed.checked = st.viewed.has(f);
    x.scroller.hidden = closed;
    const mine = st.comments.filter(c => c.f === f).length;
    x.count.hidden = mine === 0;
    x.count.textContent = plural(mine, 'comment');
    if (!closed) put(x.scroller, diffTable(files[f], { split: st.split && !narrow(), threads: threadsFor(f), pick: st.locked ? null : (row, e) => pick(f, row, e) }));
    paintMarks();
  }

  /** Classes that change without rebuilding a table: the keyboard's line, the range being picked, lines with comments or issues. */
  function paintMarks() {
    fileEls.forEach((x, f) => {
      const marks = new Map();
      const mark = (first, last, cls) => { for (const r of flat[f]) if (r.index >= first && r.index <= last) marks.set(r.index, `${marks.get(r.index) || ''} ${cls}`); };
      for (const c of st.comments) if (c.f === f) mark(c.first, c.last, 'noted');
      if (st.result?.full) for (const i of st.result.issues) if (i.file === files[f].path) {
        const a = findRow(f, i.side, i.start), b = findRow(f, i.side, i.end);
        if (a && b) mark(a.index, b.index, `flag flag-${i.severity}`);
      }
      const range = st.form?.f === f ? [st.form.first, st.form.last] : st.sel?.f === f ? [Math.min(st.sel.a, st.sel.b), Math.max(st.sel.a, st.sel.b)] : null;
      if (range) mark(range[0], range[1], 'sel');
      if (st.cursor?.f === f) mark(st.cursor.row, st.cursor.row, 'cursor');
      for (const node of x.scroller.querySelectorAll('[data-row]')) {
        const base = node.dataset.base ??= node.className;
        node.className = base + (marks.get(Number(node.dataset.row)) || '');
      }
    });
  }

  function paintNav() {
    put(filesNav, 
      h('span.prv-nav-label', `Files changed (${files.length})`),
      files.map((file, f) => {
        const mine = st.comments.filter(c => c.f === f).length;
        return h(`button.prv-navfile${st.viewed.has(f) ? '.viewed' : ''}`, { type: 'button', title: file.path, onclick: () => { st.collapsed.delete(f); paintFile(f); fileEls[f].el.scrollIntoView({ block: 'start', behavior: 'smooth' }); fileEls[f].scroller.focus({ preventScroll: true }); } },
          h(`span.prv-status.${file.status}`, (STATUS[file.status] || STATUS.modified)[0]), file.path.split('/').pop(), mine > 0 && h('span.prv-count', String(mine)));
      }));
    [...splitBtn.children].forEach((b, i) => b.classList.toggle('on', st.split === !!i));
  }

  function paintBox() {
    const counts = CATEGORIES.map(c => [c, st.comments.filter(x => x.category === c.id).length]).filter(([, n]) => n > 0);
    const general = st.comments.filter(c => c.f < 0);
    const needsWords = (st.verdict === 'request-changes' || st.verdict === 'comment') && st.comments.length === 0;
    put(boxEl, 
      h('h3', 'Finish your review'),
      h('p.prv-tally', st.comments.length === 0
        ? h('span.muted', 'No comments yet. Click a line number in a diff to leave one.')
        : [h('b', plural(st.comments.length, 'comment')), ': ', counts.map(([c, n], i) => [i > 0 && ', ', `${n} ${c.label.toLowerCase()}`])]),
      general.filter(c => st.form?.editing !== c.id).map(myCard),
      st.result?.full && st.result.issues.filter(i => !i.file).map(i => seniorCard(i, 'plain')),
      st.form?.f === -1 ? formEl()
        : !st.locked && h('button.btn.ghost.small', { type: 'button', onclick: () => { st.sel = null; openForm(); } }, '+ Comment on the whole pull request'),
      h('div.prv-verdicts', { role: 'radiogroup', 'aria-label': 'Your verdict' }, VERDICTS.map(v =>
        h(`button.prv-verdict.v-${v.id}${st.verdict === v.id ? '.on' : ''}`, {
          type: 'button', role: 'radio', 'aria-checked': String(st.verdict === v.id), disabled: st.locked,
          onclick: () => { st.verdict = v.id; changed(); paintBox(); },
        }, h('span.prv-radio', { 'aria-hidden': 'true' }), h('span', h('b', v.label), h('span.prv-verdict-text', v.text))))),
      needsWords && h('p.small.prv-need', `${st.verdict === 'comment' ? 'Comment' : 'Request changes'} needs at least one comment saying what you want.`),
      api_.extra?.());
  }

  function paintResult() {
    const r = st.result;
    resultEl.hidden = !r;
    if (!r) return;
    const jump = issue => {
      const f = files.findIndex(x => x.path === issue.file);
      if (f >= 0 && st.collapsed.has(f)) { st.collapsed.delete(f); paintFile(f); }
      const card = el.querySelector(`.prv-card.senior[data-issue="${issue.id}"]`);
      if (!card) return;
      card.scrollIntoView({ block: 'center', behavior: 'smooth' });
      card.classList.remove('flash'); void card.offsetWidth; card.classList.add('flash');
      card.focus({ preventScroll: true });
    };
    const verdictLine = h(`div.prv-verdict-line.${r.verdict.ok ? 'good' : 'bad'}`,
      h('b', `${r.verdict.ok ? '✓' : '✕'} Verdict: ${VERDICTS.find(v => v.id === r.verdict.given)?.label || 'none'}. `), r.verdict.note);
    if (!r.full) {
      const where = r.missing.map(m => `${m.count} in ${m.file ? m.file.split('/').pop() : 'the pull request as a whole (tests, size, description)'}`);
      resultEl.className = 'prv-result partial';
      put(resultEl, 
        h('div.prv-result-head', h('h3', 'Not there yet'), h('span.muted', r.summary)),
        r.missing.length > 0 && h('p', h('b', 'Still without a comment: '), where.join(', '), '.',
          r.blockingFound < r.blockingTotal ? ' At least one of them must not ship.' : ''),
        verdictLine,
        h('p.muted.small', 'The notes under your comments say which ones landed. Add what is missing, fix the verdict if it needs it, and check again.'));
      return;
    }
    const order = { blocking: 0, 'should-fix': 1, nit: 2 };
    const issues = [...r.issues].sort((a, b) => order[a.severity] - order[b.severity]);
    const alarms = r.comments.filter(c => c.outcome === 'fine' || c.outcome === 'extra').length;
    resultEl.className = `prv-result full ${r.passed ? 'passed' : 'failed'}`;
    put(resultEl, 
      h('div.prv-result-head',
        h('div.prv-score', { title: 'How complete your review was: issues caught (blocking ones weigh most) and the verdict' }, h('b', String(r.score)), h('span', '/ 100')),
        h('div',
          h('h3', r.passed ? 'Review complete' : 'The senior review', r.stars > 0 && h('span.prv-stars', { 'aria-label': `${r.stars} of 3 stars` }, ` ${'★'.repeat(r.stars)}${'☆'.repeat(3 - r.stars)}`)),
          h('div.muted', r.summary))),
      verdictLine,
      issues.length > 0 && h('div.prv-findings',
        h('div.field-label', 'What a senior reviewer flags'),
        h('ul', issues.map(i => h(`li.${i.found ? 'found' : 'missed'}`,
          h('span.prv-mark', { 'aria-hidden': 'true' }, i.found ? '✓' : '○'), sevChip(i.severity),
          h('button.prv-jump', { type: 'button', html: inline(i.title), onclick: () => jump(i) }),
          h('span.muted.small', i.file ? `${i.file.split('/').pop()}:${i.start}` : 'whole pull request'),
          h('span.sr-only', i.found ? ' (you caught it)' : ' (you missed it)'))))),
      issues.length === 0 && h('p', 'Nothing in this pull request needs flagging. Knowing when to approve and move on is a review skill too.'),
      alarms > 0 && h('p.muted.small', `${plural(alarms, 'comment')} of yours ${alarms === 1 ? 'is' : 'are'} on code the senior reviewer left alone: the note under each says why.`),
      r.fine.length > 0 && h('p.muted.small', 'Green ticks in the diff mark code that looks suspicious but is fine, with the reason.'));
  }

  function paintAll() { files.forEach((_, f) => paintFile(f)); paintNav(); paintBox(); paintResult(); }

  const onResize = () => { if (st.split) files.forEach((_, f) => paintFile(f)); };
  const mq = window.matchMedia('(max-width: 760px)');
  mq.addEventListener('change', onResize);
  cleanups.push(() => mq.removeEventListener('change', onResize));

  const api_ = {
    el,
    extra: null,   // lets the host add its own controls at the end of the review box (the lab's Submit button)
    /** The review as the server wants it. */
    review() {
      if (st.form?.category && st.form.text.trim().length >= 3) saveForm();   // a comment still open in its form counts
      return {
        verdict: st.verdict,
        comments: st.comments.map(c => {
          if (c.f < 0) return { file: null, category: c.category, text: c.text };
          const a = rowAt(c.f, c.first), b = rowAt(c.f, c.last);
          return { file: files[c.f].path, side: sideOf(a), line: lineOf(a), endSide: c.first === c.last ? null : sideOf(b), endLine: c.first === c.last ? null : lineOf(b), category: c.category, text: c.text };
        }),
      };
    },
    ready: () => !!st.verdict && !((st.verdict === 'request-changes' || st.verdict === 'comment') && st.comments.length === 0),
    /** Draws a graded review. A full result (passed, or revealed) puts the senior's comments into the diff. */
    showResult(r) {
      st.result = r;
      st.outcomes = new Map(r.comments.map(o => [st.comments[o.index]?.id, o]));
      if (r.full) { st.form = null; st.sel = null; st.locked = true; st.collapsed.clear(); }
      paintAll();
      resultEl.scrollIntoView({ block: 'start', behavior: 'smooth' });
      resultEl.focus({ preventScroll: true });
    },
    lock(on) { if (st.locked === on || (st.result?.full && !on)) return; st.locked = on; if (on) { st.form = null; st.sel = null; } paintAll(); },
    /** Start over: no comments, no verdict, no result. */
    reset() {
      Object.assign(st, { comments: [], verdict: null, sel: null, form: null, result: null, outcomes: new Map(), locked: false });
      st.collapsed.clear(); st.viewed.clear();
      changed(); paintAll();
    },
    focus() { fileEls[0]?.scroller.focus({ preventScroll: true }); },
    destroy() { cleanups.forEach(fn => fn()); },
  };
  paintAll();
  return api_;
}

// ------------------------------------------------------------------------------------------------ progress

/** Records a graded review in the learner's state (state.labs.review). Returns how many new stars it earned. */
export function recordReview(id, result) {
  if (!id || !result) return 0;
  const saved = game.state.labs.review ||= {};
  saved.stars ||= {}; saved.solved ||= {}; saved.best ||= {};
  const before = saved.stars[id] || 0;
  saved.best[id] = Math.max(saved.best[id] || 0, result.score || 0);
  if (result.passed) saved.solved[id] ||= game.dayKey();
  if (result.stars > before) saved.stars[id] = result.stars;
  game.save();
  return Math.max(0, (result.stars || 0) - before);
}

// ------------------------------------------------------------------------------------------------ the lesson step

export function reviewStep(step, ctx) {
  const where = { track: ctx.track, module: ctx.module, lesson: ctx.lesson, step: ctx.idx };
  const viewer = prViewer(step, { draftKey: `prv:${step.id || ctx.draftKey}`, onChange: () => ctx.onChange() });
  let busy = false;
  return {
    el: h('div.review-step', step.title && h('h2', step.title), h('div.prompt', { html: md(step.prompt || '') }), viewer.el),
    ready: () => !busy && viewer.ready(),
    async check() {
      busy = true; ctx.onChange();
      try {
        const r = await api('review/check', { ...where, ...viewer.review() });
        viewer.showResult(r);
        if (r.passed) {
          // The step's own XP comes from the lesson player; new stars on this exercise add a little, once.
          const gained = recordReview(step.id, r);
          if (gained > 0) ctx.bonus?.(gained * 6, 'review');
          return { correct: true };
        }
        const verdictWrong = !r.verdict.ok;
        const missing = r.total - r.found;
        return {
          correct: false,
          detail: [missing > 0 ? `${plural(missing, 'issue')} a senior would raise ${missing === 1 ? 'has' : 'have'} no comment yet` : '', verdictWrong ? 'the verdict does not fit what is in this pull request' : '']
            .filter(Boolean).join(', and ').replace(/^./, c => c.toUpperCase()) + '. The panel above the pull request has the details.',
        };
      } catch {
        return { correct: false, noPenalty: true, detail: 'Could not reach the dojo server. Is it still running?' };
      } finally { busy = false; ctx.onChange(); }
    },
    reveal() {
      api('review/check', { ...where, ...viewer.review(), reveal: true }).then(r => viewer.showResult(r)).catch(() => { /* the player says what happened */ });
    },
    lock(on) { viewer.lock(on); },
    destroy() { viewer.destroy(); },
  };
}

// ------------------------------------------------------------------------------------------------ learn-card visual

/**
 * "prdiff" on a learn card: a diff with example review comments under its lines, to show what a good (or a useless)
 * comment looks like in place. Notes: { file, match, kind: good | bad | info, label, author, category, severity, text }.
 */
export function prDiffCard(card) {
  const files = card.files || [];
  const el = h('div.prv.prv-card-visual',
    card.title && h('div.prv-visual-title', card.title),
    (card.problems || []).map(p => h('div.callout.warn', p)),
    files.map(file => {
      const threads = new Map();
      for (const note of card.notes || []) {
        if (note.at?.file !== file.path) continue;
        const original = file.hunks.flatMap(hk => hk.rows).filter(r => r.index >= note.at.first && r.index <= note.at.last && r.new != null).map(r => r.text);
        const who = note.author || 'Reviewer';
        const node = h(`div.prv-card.note${note.kind ? `.${note.kind}` : ''}`, avatar(who),
          h('div.prv-card-main',
            h('div.prv-card-head', h('b', who), note.severity && sevChip(note.severity), note.category && catChip(note.category), h('span.spacer'),
              (note.label || note.kind === 'good' || note.kind === 'bad') && h(`span.prv-caught.${note.kind === 'bad' ? 'no' : 'yes'}`, note.label || (note.kind === 'good' ? '✓ Useful' : '✕ Not useful'))),
            commentBody(Array.isArray(note.text) ? note.text.join('\n') : note.text, original, file.lang)));
        if (!threads.has(note.at.last)) threads.set(note.at.last, []);
        threads.get(note.at.last).push(node);
      }
      const scroller = h('div.prv-scroll', { tabIndex: 0, role: 'group', 'aria-label': `Diff of ${file.path}` }, diffTable(file, { threads }));
      trackWidth(scroller);   // a learn card has no destroy hook; the observer goes when the card does
      for (const note of card.notes || []) {
        if (note.at?.file !== file.path) continue;
        for (const node of scroller.querySelectorAll('[data-row]')) { const i = Number(node.dataset.row); if (i >= note.at.first && i <= note.at.last) node.classList.add('noted'); }
      }
      const [letter, word] = STATUS[file.status] || STATUS.modified;
      return h('section.prv-file', h('header.prv-file-head', h(`span.prv-status.${file.status}`, { title: word }, letter), h('span.prv-path.mono', file.path), h('span.spacer'),
        h('span.prv-stat', h('span.add', `+${file.additions}`), ' ', h('span.del', `−${file.deletions}`), statBlocks(file.additions, file.deletions))), scroller);
    }));
  return el;
}
