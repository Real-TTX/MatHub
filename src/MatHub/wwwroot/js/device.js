/* MatHub – the pages of the devices. A piece of a page (data-part = its address) is loaded from the server when it is needed and again after every change; the device answers it, so the page stands first.
   A button with data-post does something (it asks first with data-ask), says how it went and loads its piece again; work that goes on as a job is followed until it is done. A link with data-modal shows
   its page in a dialog. Everything comes from pages of MatHub itself; what a device says is written as text there. */
import { t, el, icon, token, request, toast, confirm, uid } from './util.js';

const refresh = scope => window.MatUi?.refresh?.(scope);
const reload = part => part && load(part);

/* ---- Pieces ---------------------------------------------------------------------------------------------------------- */

async function load(part) {
  const mark = part.dataset.load = uid();
  part.setAttribute('aria-busy', 'true');
  let html = null;
  try {
    const answer = await fetch(part.dataset.part, { headers: { Accept: 'text/html' }, credentials: 'same-origin', cache: 'no-store' });
    if (answer.redirected && new URL(answer.url).pathname.startsWith('/Account')) { location.reload(); return; }
    if (answer.ok) html = await answer.text();
  } catch { /* said below */ }
  if (part.dataset.load !== mark || !part.isConnected) return;
  part.removeAttribute('aria-busy');
  if (html === null) {
    if (part.hasAttribute('data-part-quiet')) return;
    part.replaceChildren(el('div', { class: 'mat-alert mat-alert--warning', role: 'status' }, icon('alert'), el('div', { class: 'mat-alert__body' }, el('p', { text: t('Live.Network') }),
      el('div', { class: 'mat-alert__actions' }, el('button', { type: 'button', class: 'mat-btn mat-btn--secondary mat-btn--sm', 'data-part-again': true }, icon('refresh'), el('span', { text: t('Device.Again') }))))));
    return;
  }
  const box = new DOMParser().parseFromString(html, 'text/html').body;
  part.replaceChildren(...Array.from(box.childNodes, n => document.importNode(n, true)));
  part.dataset.loaded = '1';
  refresh(part);
  wire(part);
}

function wire(scope) {
  for (const part of scope.querySelectorAll('[data-part]:not([data-load])')) load(part);
  for (const box of scope.querySelectorAll('[data-features]')) features(box);
  for (const box of scope.querySelectorAll('[data-load-of]:not([data-wired])')) charts(box);
  for (const box of scope.querySelectorAll('[data-screen]')) screen(box);
  for (const pre of scope.querySelectorAll('[data-scroll-end]')) pre.scrollTop = pre.scrollHeight;
}

/* ---- Doing something ------------------------------------------------------------------------------------------------- */

async function post(url, body) {
  try {
    const answer = await fetch(url, { method: 'POST', headers: { RequestVerificationToken: token(), Accept: 'application/json' }, body, credentials: 'same-origin' });
    return answer.ok ? await answer.json() : { ok: false, error: t('Live.Refused') };
  } catch {
    return { ok: false, error: t('Live.Network') };
  }
}

async function act(button) {
  if (button.dataset.ask && !await confirm(button.dataset.ask, { danger: button.hasAttribute('data-danger'), ok: button.dataset.askOk })) return;
  const body = new URLSearchParams();
  for (const [k, v] of Object.entries(JSON.parse(button.dataset.values || '{}'))) if (v !== null) body.set(k, v);
  const part = button.closest('[data-part]') || document.querySelector('[data-part]:not([data-part-quiet])');
  button.disabled = true;
  button.setAttribute('aria-busy', 'true');
  const answer = await post(button.dataset.post, body);
  button.disabled = false;
  button.removeAttribute('aria-busy');
  if (!answer.ok) { toast(answer.error, 'danger'); return; }
  if (answer.job) { follow(answer.job, answer.message, part); return; }
  if (button.dataset.after === 'nothing') return;
  toast(answer.message, 'success');
  if (button.dataset.after === 'item') button.closest('li')?.remove();
  else if (button.dataset.after === 'page') setTimeout(() => location.reload(), 2500);
  else reload(part);
}

/** A strip at the bottom while a job runs; then the piece again. */
async function follow(job, name, part) {
  document.querySelector(`[data-follow="${job}"]`)?.remove();
  const strip = el('section', { class: 'mh-uploads mh-busy', role: 'status', 'aria-live': 'polite', 'data-follow': job },
    el('div', { class: 'mh-uploads__head' }, el('span', { class: 'mat-spinner mat-spinner--sm', 'aria-hidden': 'true' }), el('strong', { class: 'mh-uploads__title', text: name }),
      el('a', { class: 'mat-btn mat-btn--ghost mat-btn--sm', href: '/jobs/' + job, text: t('Device.Job.Show') })));
  document.body.append(strip);
  for (;;) {
    await new Promise(r => setTimeout(r, document.hidden ? 8000 : 2500));
    let state;
    try { state = await request('GET', '/live/devices/jobs/' + job); } catch (e) { if (e.status) { strip.remove(); return; } continue; }
    if (!state.done) continue;
    strip.remove();
    toast(state.ok ? t('Device.Job.Done', name) : t('Device.Job.Failed', name, state.error || ''), state.ok ? 'success' : 'danger');
    reload(part);
    return;
  }
}

/* ---- A page in a dialog ---------------------------------------------------------------------------------------------- */

async function modal(url, size) {
  let page;
  try {
    const answer = await fetch(url, { headers: { Accept: 'text/html' }, credentials: 'same-origin', cache: 'no-store' });
    page = answer.ok && new DOMParser().parseFromString(await answer.text(), 'text/html');
  } catch { page = null; }
  const content = page && page.querySelector('[data-modal-content]');
  if (!content) { location.href = url; return; }
  const title = page.querySelector('h1')?.textContent || '';
  const id = uid('dlg');
  const node = document.importNode(content, true);
  if (node.tagName === 'FORM' && !node.getAttribute('action')) node.setAttribute('action', url);
  const box = el('dialog', { class: `mat-dialog mat-dialog--${size || 'sm'} mh-modal`, 'aria-labelledby': id },
    el('div', { class: 'mat-dialog__form' },
      el('div', { class: 'mat-dialog__head' }, el('h2', { class: 'mat-dialog__title', id, text: title }),
        el('button', { type: 'button', class: 'mat-btn mat-btn--ghost mat-btn--icon mat-dialog__close', 'data-dialog-close': true, 'aria-label': t('Editor.Close') }, icon('x'))),
      el('div', { class: 'mat-dialog__body' }, node)));
  box.addEventListener('click', e => { if (e.target.closest('.mh-btn-row > a')) { e.preventDefault(); window.MatUi.dialog.close(box); } });
  box.addEventListener('close', () => setTimeout(() => box.remove(), 0));
  document.body.append(box);
  refresh(box);
  window.MatUi.dialog.open(box);
  wire(box);
}

/** The address of a link or of a button in a list: with the ticked rows. */
function address(source) {
  if (source.href) return source.href;
  const url = new URL(source.getAttribute('formaction'), location.href);
  if (source.name) url.searchParams.set(source.name, source.value);
  for (const c of source.form.querySelectorAll('input[name="client"]:checked')) url.searchParams.append('client', c.value);
  return url.toString();
}

/* ---- Features: tick, see what comes along, apply --------------------------------------------------------------------- */

function features(box) {
  if (box.dataset.wired) return;
  box.dataset.wired = '1';
  const id = box.dataset.features;
  const server = box.dataset.server === 'true';
  const rows = Array.from(box.querySelectorAll('[data-feature]'));
  const byName = new Map(rows.map(r => [r.dataset.feature, r]));
  const search = box.querySelector('[data-feature-search]');
  const list = box.querySelector('[data-changes]');
  const note = box.querySelector('[data-change-note]');
  let view = box.querySelector('[data-feature-view][aria-pressed="true"]').dataset.featureView;
  let asked = 0;

  const show = () => {
    const text = search.value.trim().toLowerCase();
    let any = false;
    for (const r of rows) {
      const fits = text ? r.dataset.text.includes(text) : view === 'on' ? r.dataset.on === 'true' : r.dataset.kind === view;
      r.hidden = !fits;
      any ||= fits;
    }
    box.querySelector('[data-feature-none]').hidden = any;
  };
  const changed = () => rows.filter(r => r.querySelector('input').checked !== (r.dataset.on === 'true'));

  const update = async () => {
    const now = changed();
    list.replaceChildren(...now.map(r => el('li', { class: r.querySelector('input').checked ? 'is-add' : 'is-remove' }, icon(r.querySelector('input').checked ? 'plus' : 'minus'), el('span', { text: r.querySelector('.mat-item__title').textContent }))));
    list.hidden = !now.length;
    box.querySelector('[data-change-empty]').hidden = now.length > 0;
    box.querySelector('[data-change-options]').hidden = !now.length;
    note.hidden = true;
    const mark = ++asked;
    if (!now.length || !server) return;
    await new Promise(r => setTimeout(r, 700));
    if (mark !== asked) return;
    note.hidden = false;
    note.textContent = t('Features.Asking');
    let answer;
    try { answer = await request('POST', `/live/devices/${id}/features/preview`, choice()); } catch { answer = null; }
    if (mark !== asked) return;
    if (!answer?.ok) { note.hidden = !answer?.error; note.textContent = answer?.error || ''; return; }
    const lines = [];
    if (answer.data.with?.length) lines.push(t('Features.With', answer.data.with.join(', ')));
    if (answer.data.without?.length) lines.push(t('Features.Without', answer.data.without.join(', ')));
    if (answer.data.restart) lines.push(t('Features.NeedsRestart'));
    note.hidden = !lines.length;
    note.textContent = lines.join(' ');
    if (answer.data.restart) box.querySelector('[data-change-restart]').checked = true;
  };
  const choice = () => ({
    add: changed().filter(r => r.querySelector('input').checked).map(r => r.dataset.feature),
    remove: changed().filter(r => !r.querySelector('input').checked).map(r => r.dataset.feature),
    when: box.querySelector('input[name="feature-when"]:checked')?.value, point: box.querySelector('[data-change-point]').checked, restart: box.querySelector('[data-change-restart]').checked,
    others: Array.from(document.querySelectorAll('[data-feature-others] input[name="other"]:checked'), i => Number(i.value)),
  });

  box.addEventListener('change', e => {
    const row = e.target.closest('[data-feature]');
    if (!row) return;
    if (e.target.checked) {
      // a part needs what it belongs to
      for (let up = byName.get(row.dataset.parent); up; up = byName.get(up.dataset.parent)) up.querySelector('input').checked = true;
    } else {
      const off = name => rows.filter(r => r.dataset.parent === name).forEach(r => { r.querySelector('input').checked = false; off(r.dataset.feature); });
      off(row.dataset.feature);
    }
    update();
  });
  box.addEventListener('click', async e => {
    const seg = e.target.closest('[data-feature-view]');
    if (seg) {
      view = seg.dataset.featureView;
      box.querySelectorAll('[data-feature-view]').forEach(b => b.setAttribute('aria-pressed', String(b === seg)));
      show();
      return;
    }
    const apply = e.target.closest('[data-change-apply]');
    if (!apply) return;
    apply.disabled = true;
    apply.setAttribute('aria-busy', 'true');
    let answer;
    try { answer = await request('POST', `/live/devices/${id}/features/apply`, choice()); } catch { answer = { ok: false, error: t('Live.Network') }; }
    apply.disabled = false;
    apply.removeAttribute('aria-busy');
    if (!answer.ok) { toast(answer.error, 'danger'); return; }
    const part = box.closest('[data-part]');
    if (answer.job) follow(answer.job, answer.message, part);
    else { toast(t('Features.Planned'), 'success'); reload(part); }
  });
  search.addEventListener('input', show);
  show();
}

/* ---- The last hour of a device: processor, memory, network -------------------------------------------------------------- */

const NS = 'http://www.w3.org/2000/svg';
const svg = (tag, attrs) => { const n = document.createElementNS(NS, tag); for (const [k, v] of Object.entries(attrs)) n.setAttribute(k, v); return n; };
const rate = b => (b >= 1e6 ? (b / 1e6).toLocaleString(document.documentElement.lang, { maximumFractionDigits: 1 }) + ' MBit/s' : Math.round(b / 1000) + ' kBit/s');
const gb = b => (b / 1073741824).toLocaleString(document.documentElement.lang, { maximumFractionDigits: 1 });

function line(card, points, value, top, seconds) {
  const box = card.querySelector('[data-plot]');
  const w = 300, h = 64, n = points.length;
  const x = i => (n < 2 ? w : i * w / (n - 1));
  const y = v => h - 2 - Math.min(1, v / top) * (h - 6);
  const values = points.map(value);
  const d = values.map((v, i) => `${i ? 'L' : 'M'}${x(i).toFixed(1)} ${y(v).toFixed(1)}`).join('');
  const chart = svg('svg', { viewBox: `0 0 ${w} ${h}`, preserveAspectRatio: 'none', 'aria-hidden': 'true', class: 'mh-line' });
  const cross = svg('line', { class: 'mh-line__cross', x1: 0, x2: 0, y1: 0, y2: h, visibility: 'hidden' });
  chart.append(svg('path', { class: 'mh-line__area', d: `${d}L${w} ${h}L0 ${h}Z` }), svg('path', { class: 'mh-line__path', d }), cross);
  box.replaceChildren(chart);
  const main = card.querySelector('[data-value]');
  const hint = card.querySelector('[data-when]');
  const last = main.textContent;
  const point = e => {
    const r = chart.getBoundingClientRect();
    const i = Math.max(0, Math.min(n - 1, Math.round((e.clientX - r.left) / r.width * (n - 1))));
    cross.setAttribute('x1', x(i)); cross.setAttribute('x2', x(i)); cross.setAttribute('visibility', 'visible');
    main.textContent = card.format(points[i]);
    const minutes = Math.round((n - 1 - i) * seconds / 60);
    hint.textContent = minutes ? t('Load.Ago', minutes) : t('Load.Now');
  };
  const leave = () => { cross.setAttribute('visibility', 'hidden'); main.textContent = last; hint.textContent = ''; };
  chart.addEventListener('pointermove', point);
  chart.addEventListener('pointerleave', leave);
}

async function charts(box) {
  box.dataset.wired = '1';
  for (;;) {
    if (!box.isConnected) return;
    if (!document.hidden) {
      let answer;
      try { answer = await request('GET', `/live/devices/${box.dataset.loadOf}/load`); } catch { answer = null; }
      const h = answer?.ok ? answer.data : null;
      if (h?.points?.length) {
        const now = h.points[h.points.length - 1];
        const peak = Math.max(1e6, ...h.points.map(p => p.network));
        const cards = { cpu: [p => p.cpu, 100, p => p.cpu + ' %'], memory: [p => p.memory, 100, p => `${gb(p.memory / 100 * h.memory)} / ${gb(h.memory)} GB`], network: [p => p.network, peak, p => rate(p.network)] };
        for (const [key, [value, top, format]] of Object.entries(cards)) {
          const card = box.querySelector(`[data-load="${key}"]`);
          if (card.matches(':hover')) continue;
          card.format = format;
          card.querySelector('[data-value]').textContent = format(now);
          line(card, h.points, value, top, h.seconds);
        }
        box.dataset.state = 'ready';
      } else if (!box.dataset.state) box.dataset.state = 'none';
    }
    await new Promise(r => setTimeout(r, 15000));
  }
}

/* ---- The screen of a virtual machine ---------------------------------------------------------------------------------- */

async function screen(box) {
  if (box.dataset.wired) return;
  box.dataset.wired = '1';
  const img = box.querySelector('img');
  const note = box.querySelector('[data-screen-note]');
  const field = box.querySelector('input');
  const type = box.querySelector('button[data-post]');
  const text = () => { type.dataset.values = JSON.stringify({ ...JSON.parse(type.dataset.values), text: field.value }); };
  field.addEventListener('input', text);
  type.addEventListener('click', e => { if (field.value) setTimeout(() => { field.value = ''; text(); field.focus(); }); else { e.preventDefault(); e.stopPropagation(); field.focus(); } });
  box.querySelector('form').addEventListener('submit', e => { e.preventDefault(); if (field.value) type.click(); });
  while (box.isConnected) {
    if (!document.hidden) {
      const r = await fetch(box.dataset.screen, { credentials: 'same-origin', cache: 'no-store' }).then(a => a.ok ? a.json() : null).catch(() => null);
      note.hidden = Boolean(r && r.ok);
      note.textContent = r && !r.ok ? r.error : r ? '' : t('Live.Network');
      if (r && r.ok) { img.src = `data:image/png;base64,${r.data.image}`; img.width = r.data.width; img.height = r.data.height; img.hidden = false; }
    }
    await new Promise(done => setTimeout(done, 1500));
  }
}

/* ---- Events ---------------------------------------------------------------------------------------------------------- */

document.addEventListener('click', e => {
  const again = e.target.closest('[data-part-again]');
  if (again) { reload(again.closest('[data-part]')); return; }
  const button = e.target.closest('button[data-post]');
  if (button) { e.preventDefault(); act(button); return; }
  const link = e.target.closest('[data-modal]');
  if (link && !e.ctrlKey && !e.metaKey && !e.shiftKey && e.button === 0) { e.preventDefault(); modal(address(link), link.dataset.modal); }
});
document.addEventListener('change', e => { if (e.target.closest('[data-part-submit]')) e.target.form.requestSubmit(); });

// a piece that another script puts into the page (the preview beside a list)
new MutationObserver(list => { for (const m of list) for (const n of m.addedNodes) if (n.nodeType === 1 && !n.closest('[data-part]')) wire(n.parentElement || n); }).observe(document.body, { childList: true, subtree: true });

wire(document);
// the page after "Connect": on to MatGate (a form may not lead to another site, the page may)
const go = document.querySelector('a[data-go]');
if (go) location.replace(go.href);
const started = new URLSearchParams(location.search).get('job');
if (started) {
  const clean = new URL(location.href);
  clean.searchParams.delete('job');
  history.replaceState(null, '', clean);
  follow(started, t('Device.Job'), document.querySelector('[data-part]:not([data-part-quiet])'));
}
