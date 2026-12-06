// Learner profiles and sign-in (server: Profiles.cs).
//   loadProfiles()        at boot: which profile this browser is on, and whether it must sign in first
//   whoScreen(root)       "Who's learning?": pick a profile, type its password if it has one, or add a new one
//   profileChip()         the header avatar: switch profile, sign out, manage
//   profilesPanel(redraw) the Profile page section: name, colour, password, other profiles
// Switching saves pending progress, pins the browser to the new profile and reloads the page, so every view
// (and every module's cached state) starts clean for the new learner.
import { h, api, ask, setProfileId } from './util.js';
import * as game from './game.js';

let info = { current: 'main', profiles: [], colors: [] };

export const current = () => info.profiles.find(p => p.id === info.current) || null;
export const all = () => info.profiles;

/** Reads the profile list. Returns true when the current profile is signed out and needs its password. */
export async function loadProfiles() {
  try { info = await api('profiles'); } catch { info = { current: 'main', profiles: [], colors: [] }; }
  setProfileId(info.current);
  return !!current()?.locked;
}

const initials = name => (name || '?').split(/\s+/).filter(Boolean).slice(0, 2).map(w => [...w][0].toUpperCase()).join('') || '?';
export const avatar = (p, size = '') => h(`span.pf-avatar${size ? '.' + size : ''}`, { style: { background: p.color }, 'aria-hidden': 'true' }, initials(p.name));

async function post(path, body, method = 'POST') {
  const res = await fetch('/api/' + path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) });
  return res.json().catch(() => ({ ok: false, error: `The dojo answered ${res.status}.` }));
}

/** Switch to a profile. Resolves to { ok } or { needsPassword, error } without reloading when a password is needed. */
async function use(id, password) {
  await game.flush().catch(() => { });
  const res = await post(`profiles/${encodeURIComponent(id)}/use`, password === undefined ? {} : { password });
  if (res.ok) { sessionStorage.removeItem('track'); location.hash = '#/'; location.reload(); }
  return res;
}

// ---------------------------------------------------------------- who's learning

/** The full-page profile picker; shown at boot when the current profile is locked, and from the chip's "Switch". */
export function whoScreen(root, { reason } = {}) {
  const list = h('div.pf-who-grid');
  const draw = () => list.replaceChildren(
    ...info.profiles.map(p => profileCard(p)),
    h('button.pf-card.pf-add', { type: 'button', onclick: () => list.replaceChildren(newProfileForm(() => draw())) },
      h('span.pf-avatar.lg.pf-plus', '+'), h('span.pf-name', 'Add a profile')));
  draw();
  root.replaceChildren(h('main.pf-who',
    h('div.pf-who-head',
      h('span.brand-mark', '{ }'),
      h('h1', "Who's learning?"),
      h('p.muted', reason || 'Each profile keeps its own progress, streak, notes and settings on this machine.')),
    list));
}

function profileCard(p) {
  const card = h('div.pf-card', { role: 'group', 'aria-label': p.name });
  const open = () => {
    if (!p.locked) { card.classList.add('busy'); use(p.id); return; }
    const input = h('input.pf-pass', { type: 'password', placeholder: 'Password', autocomplete: 'current-password', 'aria-label': `Password for ${p.name}` });
    const msg = h('div.pf-err', { role: 'alert' });
    const go = async e => {
      e.preventDefault();
      const res = await use(p.id, input.value);
      if (!res.ok) { msg.textContent = res.error || 'That password is not right.'; input.select(); }
    };
    card.replaceChildren(avatar(p, 'lg'), h('span.pf-name', p.name),
      h('form.pf-signin', { onsubmit: go }, input, h('button.btn.primary', { type: 'submit' }, 'Sign in'), msg));
    input.focus();
  };
  card.append(
    h('button.pf-card-btn', { type: 'button', onclick: open, 'aria-label': `${p.locked ? 'Sign in as' : 'Continue as'} ${p.name}` },
      avatar(p, 'lg'), h('span.pf-name', p.name),
      h('span.pf-sub.muted.small', p.hasPassword ? (p.locked ? '🔒 Password' : 'Signed in') : p.id === info.current ? 'Current' : 'No password')));
  return card;
}

function newProfileForm(onCancel, { inline = false } = {}) {
  let color = info.colors[info.profiles.length % Math.max(1, info.colors.length)] || '#d9773f';
  const name = h('input', { type: 'text', maxlength: 40, placeholder: 'Name', autocomplete: 'off', 'aria-label': 'Profile name' });
  const pass = h('input', { type: 'password', placeholder: 'Password (optional)', autocomplete: 'new-password', 'aria-label': 'Password, optional' });
  const msg = h('div.pf-err', { role: 'alert' });
  const swatches = h('div.pf-swatches', { role: 'radiogroup', 'aria-label': 'Colour' });
  const drawSwatches = () => swatches.replaceChildren(...info.colors.map(c => h(`button.pf-swatch${c === color ? '.on' : ''}`, {
    type: 'button', role: 'radio', 'aria-checked': String(c === color), 'aria-label': c, style: { background: c },
    onclick: () => { color = c; drawSwatches(); },
  })));
  drawSwatches();
  const submit = async e => {
    e.preventDefault();
    const res = await post('profiles', { name: name.value, color, password: pass.value || null });
    if (!res.ok) { msg.textContent = res.error; return; }
    await use(res.profile);
  };
  setTimeout(() => name.focus());
  return h(`form.pf-new${inline ? '.inline' : ''}`, { onsubmit: submit },
    h('h3', 'New profile'),
    name, swatches, pass,
    h('p.muted.small', 'With a password, nobody else on this machine can open this profile from the dojo. Without one, anyone can pick it.'),
    msg,
    h('div.pf-row', h('button.btn.primary', { type: 'submit' }, 'Create and switch'), h('button.btn.ghost', { type: 'button', onclick: onCancel }, 'Cancel')));
}

// ---------------------------------------------------------------- header chip

export function profileChip() {
  const me = current();
  if (!me) return null;
  const btn = h('button.pf-chip', { type: 'button', 'aria-haspopup': 'menu', 'aria-expanded': 'false', title: `Signed in as ${me.name}` }, avatar(me));
  const menu = h('div.pf-menu', { role: 'menu', hidden: true });
  const close = () => { menu.hidden = true; btn.setAttribute('aria-expanded', 'false'); document.removeEventListener('mousedown', onDoc); };
  const onDoc = e => { if (!menu.contains(e.target) && !btn.contains(e.target)) close(); };
  const item = (label, onclick, extra) => h('button.pf-menu-item', { type: 'button', role: 'menuitem', onclick: () => { close(); onclick(); } }, extra, h('span', label));
  btn.onclick = () => {
    if (!menu.hidden) return close();
    const others = info.profiles.filter(p => p.id !== me.id);
    menu.replaceChildren(
      h('div.pf-menu-me', avatar(me, 'md'), h('div', h('strong', me.name), h('div.muted.small', me.hasPassword ? 'Signed in' : 'No password set'))),
      others.length ? h('div.pf-menu-label', 'Switch to') : null,
      ...others.map(p => item(p.name, () => (p.locked ? whoScreen(document.getElementById('app'), { reason: `Sign in to ${p.name}.` }) : use(p.id)), avatar(p, 'sm'))),
      h('div.pf-menu-sep'),
      item('Add a profile…', () => whoScreen(document.getElementById('app'))),
      item('Manage profiles', () => { location.hash = '#/profile'; setTimeout(() => document.getElementById('profiles')?.scrollIntoView({ behavior: 'smooth' }), 50); }),
      me.hasPassword ? item('Sign out', signOut) : null);
    const r = btn.getBoundingClientRect();
    menu.style.top = `${Math.round(r.bottom + 6)}px`;
    menu.style.right = `${Math.round(Math.max(8, innerWidth - r.right))}px`;
    menu.hidden = false;
    btn.setAttribute('aria-expanded', 'true');
    document.addEventListener('mousedown', onDoc);
    menu.querySelector('button')?.focus();
  };
  menu.addEventListener('keydown', e => { if (e.key === 'Escape') { close(); btn.focus(); } });
  return h('div.pf-chip-wrap', btn, menu);
}

async function signOut() {
  await game.flush().catch(() => { });
  await post(`profiles/${encodeURIComponent(info.current)}/signout`);
  location.hash = '#/';
  location.reload();
}

// ---------------------------------------------------------------- profile page section

export function profilesPanel(redraw) {
  const me = current();
  if (!me) return null;
  const refresh = async () => { await loadProfiles(); redraw(); };
  const msg = h('div.pf-err', { role: 'alert' });
  const say = (text, good) => { msg.textContent = text || ''; msg.classList.toggle('good', !!good); };

  const name = h('input', { type: 'text', value: me.name, maxlength: 40, 'aria-label': 'Profile name' });
  const saveName = async () => {
    if (name.value.trim() === me.name) return;
    const res = await post(`profiles/${encodeURIComponent(me.id)}`, { name: name.value }, 'PUT');
    if (!res.ok) return say(res.error);
    await refresh();
  };
  name.addEventListener('change', saveName);
  const swatches = h('div.pf-swatches', { role: 'radiogroup', 'aria-label': 'Colour' }, info.colors.map(c => h(`button.pf-swatch${c === me.color ? '.on' : ''}`, {
    type: 'button', role: 'radio', 'aria-checked': String(c === me.color), 'aria-label': c, style: { background: c },
    onclick: async () => { const res = await post(`profiles/${encodeURIComponent(me.id)}`, { color: c }, 'PUT'); if (res.ok) await refresh(); else say(res.error); },
  })));

  // Password: set, change or remove.
  const cur = h('input', { type: 'password', placeholder: 'Current password', autocomplete: 'current-password', 'aria-label': 'Current password' });
  const next = h('input', { type: 'password', placeholder: me.hasPassword ? 'New password (empty removes it)' : 'New password', autocomplete: 'new-password', 'aria-label': 'New password' });
  const setPass = async e => {
    e.preventDefault();
    if (!me.hasPassword && !next.value) return say('Type a password first.');
    if (me.hasPassword && !next.value && !(await ask(`Remove the password? Anyone on this machine will be able to open ${me.name}.`, { ok: 'Remove password', danger: true }))) return;
    const res = await post(`profiles/${encodeURIComponent(me.id)}/password`, { current: me.hasPassword ? cur.value : null, next: next.value || null }, 'PUT');
    if (!res.ok) return say(res.error);
    await refresh();
  };

  const others = info.profiles.filter(p => p.id !== me.id);
  const remove = async p => {
    if (!(await ask(`Remove ${p.name}? Their progress moves to .state/profiles-removed, so it can be brought back by hand, but it leaves the dojo.`, { ok: `Remove ${p.name}`, danger: true }))) return;
    const res = await post(`profiles/${encodeURIComponent(p.id)}`, null, 'DELETE');
    if (!res.ok) return say(res.locked ? `Sign in to ${p.name} first to remove it.` : res.error);
    await refresh();
  };

  return h('section.panel.pf-panel', { id: 'profiles' },
    h('h2', 'Profiles'),
    h('p.muted', 'Everyone who learns on this machine can have a profile with their own progress, streak, notes and settings. A password keeps others out of yours.'),
    h('div.pf-me', avatar(me, 'lg'),
      h('div.pf-me-fields',
        h('label.pf-field', h('span.small.muted', 'Name'), name),
        h('div.pf-field', h('span.small.muted', 'Colour'), swatches))),
    h('form.pf-pass-form', { onsubmit: setPass },
      h('h3', me.hasPassword ? 'Change password' : 'Add a password'),
      me.hasPassword ? cur : null, next,
      h('button.btn.ghost', { type: 'submit' }, me.hasPassword ? 'Update password' : 'Set password')),
    msg,
    h('h3', 'Other profiles'),
    others.length
      ? h('ul.pf-list', others.map(p => h('li', avatar(p, 'sm'), h('span.grow', p.name), h('span.muted.small', p.hasPassword ? '🔒' : ''),
          h('button.btn.ghost.small', { type: 'button', onclick: () => (p.locked ? whoScreen(document.getElementById('app'), { reason: `Sign in to ${p.name}.` }) : use(p.id)) }, 'Switch'),
          p.id !== 'main' ? h('button.btn.ghost.small.danger-text', { type: 'button', onclick: () => remove(p) }, 'Remove') : null)))
      : h('p.muted.small', 'Only you so far.'),
    h('div.pf-row',
      h('button.btn.ghost', { type: 'button', onclick: () => whoScreen(document.getElementById('app')) }, 'Add a profile'),
      me.hasPassword ? h('button.btn.ghost', { type: 'button', onclick: signOut }, 'Sign out') : null));
}
