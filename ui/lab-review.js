// The code review lab (#/labs/review): every "review" exercise from the lessons in one list, and a page to do one on.
// The viewer and the grading are the lesson step's (reviewstep.js, server/ReviewSteps.cs). Here a review is one shot,
// as at work: submit it and the senior reviewer's comments appear, whatever you found.
import { h, md, api, loader } from './util.js';
import * as game from './game.js';
import { prViewer, recordReview, put } from './reviewstep.js';

const LANG = { csharp: 'C#', typescript: 'TypeScript', javascript: 'JavaScript', python: 'Python', sql: 'SQL', yaml: 'YAML', hcl: 'Terraform', bash: 'Dockerfile / shell', xml: 'XML' };
const stars = n => '★'.repeat(n) + '☆'.repeat(3 - n);

export function reviewLab(host, solved, sub) {
  let viewer = null, dead = false;
  const saved = () => game.state.labs.review || {};

  async function list() {
    put(host, loader('the pull requests'));
    let data;
    try { data = await api('review/list'); } catch { put(host, h('div.diag.error', 'Could not reach the dojo server. Is it still running?')); return; }
    if (dead) return;
    const all = data.exercises || [];
    if (!all.length) { put(host, h('div.empty', h('p.muted', 'There are no review exercises yet.'))); return; }
    const done = all.filter(e => saved().solved?.[e.id]).length;
    const groups = [];
    for (const e of all) {
      const key = `${e.track}/${e.module}`;
      let g = groups.find(x => x.key === key);
      if (!g) groups.push(g = { key, title: e.moduleTitle, topic: e.trackTitle, project: e.project, items: [] });
      g.items.push(e);
    }
    const next = all.find(e => !saved().solved?.[e.id]);
    put(host, 
      h('div.prl-top',
        h('div', h('b', `${done} of ${all.length}`), h('span.muted', ' pull requests reviewed')),
        h('span.spacer'),
        next && h('a.btn.primary.small', { href: `#/labs/review/${next.id}` }, done ? 'Next pull request' : 'Start with the first one'),
        h('a.btn.ghost.small', { href: `#/track/${all[0].track}` }, 'Learn how to review first')),
      groups.map(g => h('section.prl-group',
        h('h3', g.project ? `Project: ${g.title}` : g.title, h('span.muted.small', ` · ${g.topic}`)),
        h('ul.prl-list', g.items.map(e => {
          const got = saved().stars?.[e.id] || 0, best = saved().best?.[e.id];
          return h('li', h(`a.prl-item${saved().solved?.[e.id] ? '.done' : ''}`, { href: `#/labs/review/${e.id}` },
            h('span.prl-state', { 'aria-hidden': 'true' }, saved().solved?.[e.id] ? '✓' : '○'),
            h('span.prl-main',
              h('span.prl-title', e.prTitle || e.title, e.number != null && h('span.muted', ` #${e.number}`)),
              h('span.prl-meta.muted.small', [e.author, `${e.files} file${e.files === 1 ? '' : 's'}`, `+${e.additions} −${e.deletions}`, (e.langs || []).map(l => LANG[l] || l).join(', ')].filter(Boolean).join(' · '))),
            h('span.prl-score', got ? h('span.prl-stars', { 'aria-label': `${got} of 3 stars` }, stars(got)) : best != null ? h('span.muted.small', `best ${best}`) : h('span.muted.small', 'not reviewed'))));
        })))));
  }

  async function open(id) {
    put(host, loader('the pull request'));
    let data;
    try { data = await api(`review/exercise/${encodeURIComponent(id)}`); }
    catch { put(host, h('div.empty', h('p', 'That review exercise does not exist (any more).'), h('a.btn.primary', { href: '#/labs/review' }, 'All pull requests'))); return; }
    if (dead) return;
    const { step, info } = data;
    let busy = false, result = null;
    const status = h('span.muted.small', { role: 'status' });
    const extra = h('div.prl-submit');
    viewer = prViewer(step, { draftKey: `prv:${step.id}`, onChange: () => paintExtra() });

    async function submit() {
      if (busy || !viewer.ready()) return;
      busy = true; paintExtra();
      try {
        result = await api('review/check', { id: step.id, ...viewer.review(), reveal: true });
        const gained = recordReview(step.id, result);
        if (gained > 0) { const xp = gained * 12; game.addXp(xp); game.save(true); solved?.(xp, `${step.title} ${stars(result.stars)}`); }
        viewer.showResult(result);
      } catch { status.textContent = 'Could not reach the dojo server. Is it still running?'; }
      busy = false; paintExtra();
    }

    function paintExtra() {
      if (!result) {
        if (!busy || !status.textContent.startsWith('Could not')) status.textContent = busy ? 'Comparing with the senior review…' : viewer.ready() ? 'One shot, as at work: after you submit, the senior reviewer\'s comments appear.' : 'Pick a verdict to submit.';
        put(extra, h('button.btn.primary', { type: 'button', disabled: busy || !viewer.ready(), onclick: submit }, 'Submit review'), status);
        return;
      }
      put(extra, 
        step.explain && h('div.prl-takeaway', h('div.field-label', 'The takeaway'), h('div', { html: md(step.explain) })),
        h('div.prl-after',
          h('button.btn.ghost', { type: 'button', onclick: () => { result = null; viewer.reset(); paintExtra(); window.scrollTo({ top: 0, behavior: 'smooth' }); } }, 'Review it again from scratch'),
          data.next && h('a.btn.primary', { href: `#/labs/review/${data.next}` }, 'Next pull request →'),
          h('a.btn.ghost', { href: `#/lesson/${info.track}/${info.module}/${info.lesson}` }, `The lesson: ${info.lessonTitle}`)));
    }
    viewer.extra = () => extra;
    put(host, 
      h('div.prl-crumbs', h('a', { href: '#/labs/review' }, '← All pull requests'), h('span.muted.small', `${info.moduleTitle} · ${info.lessonTitle}`)),
      h('div.review-step', h('h2', step.title), h('div.prompt', { html: md(step.prompt || '') }), viewer.el));
    paintExtra();
  }

  if (sub) open(sub); else list();
  return () => { dead = true; viewer?.destroy(); };
}
