/* MatHub – the live tab of a client: processes, services, events, a PowerShell and a message. Every view asks the agent over the server
   (POST /live/clients/{id}/{kind}); what comes back is written as text only, never as HTML. */
import { t, el, icon, token, stamp, confirm, toast } from './util.js';

const root = document.querySelector('[data-live-client]');
if (root) start(root);

function start(root) {
  const id = root.dataset.liveClient;
  const table = root.querySelector('[data-live-table]');
  const info = root.querySelector('[data-live-info]');
  const filter = root.querySelector('[data-live-filter]');
  const error = root.querySelector('[data-live-error]');
  const output = root.querySelector('[data-live-output]');
  const forms = { console: root.querySelector('[data-live-form="console"]'), message: root.querySelector('[data-live-form="message"]') };
  const rows = {};
  const history = [];
  let place = 0;
  let view = 'processes';
  let round = 0;

  async function ask(kind, argument) {
    const body = new URLSearchParams();
    if (argument !== undefined) body.set('argument', argument);
    let response;
    try {
      response = await fetch(`/live/clients/${id}/${kind}`, { method: 'POST', headers: { RequestVerificationToken: token(), Accept: 'application/json' }, body, credentials: 'same-origin' });
    } catch {
      return { ok: false, error: t('Live.Network') };
    }
    return response.ok ? response.json() : { ok: false, error: t('Live.Refused') };
  }

  function fail(text) {
    error.hidden = !text;
    error.querySelector('.mat-alert__body').textContent = text || '';
  }

  const bytes = n => (n >= 1073741824 ? (n / 1073741824).toFixed(1) + ' GB' : Math.round(n / 1048576) + ' MB');
  const cell = (label, cls, ...content) => el('td', { 'data-label': label, class: cls || null }, ...content);
  const button = (name, label, run, danger) => el('button', {
    type: 'button', class: 'mat-btn mat-btn--ghost mat-btn--icon mat-btn--sm' + (danger ? ' mh-danger' : ''), 'aria-label': label, 'data-tip': label, onclick: run,
  }, icon(name));

  const views = {
    processes: {
      heads: [['Live.Col.Name'], ['Live.Col.Id', 'mat-num'], ['Live.Col.Memory', 'mat-num'], ['Live.Col.Cpu', 'mat-num mat-hide-sm'], ['Live.Col.Started', 'mat-hide-md']],
      text: p => `${p.name} ${p.id}`,
      cells: p => [
        cell(t('Live.Col.Name'), 'mat-table__primary', p.name), cell(t('Live.Col.Id'), 'mat-num mat-mono', p.id), cell(t('Live.Col.Memory'), 'mat-num mat-mono', bytes(p.memory)),
        cell(t('Live.Col.Cpu'), 'mat-num mat-mono mat-hide-sm', p.cpu ?? '–'), cell(t('Live.Col.Started'), 'mat-hide-md mh-nowrap', p.started ? stamp(p.started) : '–'),
      ],
      actions: p => [button('x-circle', t('Live.Kill', p.name), () => change('process-kill', String(p.id), t('Live.Kill.Confirm', p.name), t('Live.Killed', p.name)), true)],
    },
    services: {
      heads: [['Live.Col.Name'], ['Live.Col.State'], ['Live.Col.Start', 'mat-hide-sm'], ['Live.Col.Service', 'mat-hide-md']],
      text: s => `${s.title} ${s.name}`,
      cells: s => [
        cell(t('Live.Col.Name'), 'mat-table__primary', s.title),
        cell(t('Live.Col.State'), '', el('span', { class: `mat-pill mat-pill--${s.running ? 'ok' : s.start === 'automatic' ? 'warn' : 'plain'}`, text: t(s.running ? 'Live.Running' : 'Live.Stopped') })),
        cell(t('Live.Col.Start'), 'mat-hide-sm', ['automatic', 'manual', 'disabled'].includes(s.start) ? t('Live.Start.' + s.start) : s.start), cell(t('Live.Col.Service'), 'mat-mono mat-hide-md', s.name),
      ],
      actions: s => (s.running
        ? [button('refresh', t('Live.Restart', s.title), () => change('service-restart', s.name, t('Live.Restart.Confirm', s.title), t('Live.Restarted', s.title))),
          button('pause', t('Live.Stop', s.title), () => change('service-stop', s.name, t('Live.Stop.Confirm', s.title), t('Live.StoppedNow', s.title)), true)]
        : s.start === 'disabled' ? [] : [button('play', t('Live.Start', s.title), () => change('service-start', s.name, null, t('Live.Started', s.title)))]),
    },
    events: {
      heads: [['Live.Col.Time'], ['Live.Col.Level'], ['Live.Col.Source', 'mat-hide-sm'], ['Live.Col.Message']],
      text: e => `${e.source} ${e.id} ${e.message} ${e.log}`,
      cells: e => [
        cell(t('Live.Col.Time'), 'mh-nowrap', stamp(e.time)),
        cell(t('Live.Col.Level'), '', el('span', { class: `mat-pill mat-pill--${e.level <= 2 ? 'error' : 'warn'}`, text: t(e.level === 1 ? 'Live.Level.Critical' : e.level === 2 ? 'Live.Level.Error' : 'Live.Level.Warning') })),
        cell(t('Live.Col.Source'), 'mat-hide-sm', e.source, el('span', { class: 'mh-subline mat-mono', text: `${e.log} · ${e.id}` })), cell(t('Live.Col.Message'), 'mh-event', e.message || '–'),
      ],
      actions: null,
    },
  };

  function draw() {
    const v = views[view];
    if (!v) return;
    const all = rows[view] || [];
    const words = filter.value.trim().toLowerCase();
    const shown = words ? all.filter(r => v.text(r).toLowerCase().includes(words)) : all;
    info.textContent = shown.length === all.length ? t('Live.Count', all.length) : t('Live.CountOf', shown.length, all.length);
    if (!shown.length) {
      table.replaceChildren(el('p', { class: 'mh-muted', text: t(all.length ? 'Live.NoMatch' : 'Live.Nothing') }));
      return;
    }
    const head = el('tr', null, v.heads.map(([key, cls]) => el('th', { scope: 'col', class: cls || null, text: t(key) })), v.actions ? el('th', { scope: 'col' }, el('span', { class: 'mat-sr-only', text: t('Live.Col.Actions') })) : null);
    const body = el('tbody', null, shown.map(r => el('tr', null, v.cells(r), v.actions ? el('td', { class: 'mat-table__cell-actions' }, el('div', { class: 'mat-table__actions' }, v.actions(r))) : null)));
    table.replaceChildren(el('div', { class: 'mat-table-wrap' }, el('table', { class: 'mat-table' }, el('caption', { class: 'mat-sr-only', text: t('Live.View.' + view) }), el('thead', null, head), body)));
  }

  async function load() {
    const asked = view;
    const mine = ++round;
    fail('');
    info.textContent = '';
    table.setAttribute('aria-busy', 'true');
    if (!rows[asked]) table.replaceChildren(el('p', { class: 'mh-loading' }, el('span', { class: 'mat-spinner', 'aria-hidden': 'true' }), el('span', { text: t('Live.Loading') })));
    const answer = await ask(asked);
    if (mine !== round) return;
    table.removeAttribute('aria-busy');
    if (!answer.ok) {
      table.replaceChildren();
      fail(answer.error || t('Live.Refused'));
      return;
    }
    try { rows[asked] = JSON.parse(answer.data || '[]'); } catch { rows[asked] = []; }
    draw();
  }

  async function change(kind, argument, question, done) {
    if (question && !await confirm(question, { danger: kind !== 'service-restart' })) return;
    fail('');
    const answer = await ask(kind, argument);
    if (!answer.ok) { fail(answer.error || t('Live.Refused')); return; }
    toast(done, 'success');
    load();
  }

  function show(name) {
    view = name;
    root.querySelectorAll('[data-live-view]').forEach(b => b.setAttribute('aria-pressed', String(b.dataset.liveView === name)));
    const list = Boolean(views[name]);
    table.hidden = !list;
    root.querySelector('[data-live-filter-box]').hidden = !list;
    root.querySelector('[data-live-reload]').hidden = !list;
    forms.console.hidden = name !== 'console';
    forms.message.hidden = name !== 'message';
    fail('');
    info.textContent = '';
    if (list) { if (rows[name]) draw(); load(); } else { round++; forms[name].querySelector('input, textarea').focus(); }
  }

  root.querySelectorAll('[data-live-view]').forEach(b => b.addEventListener('click', () => show(b.dataset.liveView)));
  root.querySelector('[data-live-reload]').addEventListener('click', load);
  filter.addEventListener('input', draw);

  forms.console.addEventListener('submit', async e => {
    e.preventDefault();
    const input = forms.console.elements.argument;
    const command = input.value.trim();
    const run = forms.console.querySelector('button[type="submit"]');
    if (!command || run.disabled) return;
    if (history[history.length - 1] !== command) history.push(command);
    place = history.length;
    input.value = '';
    run.disabled = true;
    output.append(el('span', { class: 'mh-console__command', text: 'PS> ' + command + '\n' }));
    const answer = await ask('console', command);
    run.disabled = false;
    output.append(el('span', { class: answer.ok ? null : 'mh-danger', text: (answer.data || answer.error || t('Live.NoOutput')) + '\n\n' }));
    output.scrollTop = output.scrollHeight;
    input.focus();
  });
  forms.console.elements.argument.addEventListener('keydown', e => {
    if (e.key !== 'ArrowUp' && e.key !== 'ArrowDown') return;
    const next = place + (e.key === 'ArrowUp' ? -1 : 1);
    if (next < 0 || next > history.length) return;
    e.preventDefault();
    place = next;
    e.target.value = history[place] || '';
  });
  forms.message.addEventListener('submit', async e => {
    e.preventDefault();
    const input = forms.message.elements.argument;
    if (!input.value.trim()) return;
    const send = forms.message.querySelector('button[type="submit"]');
    send.disabled = true;
    fail('');
    const answer = await ask('message', input.value.trim());
    send.disabled = false;
    if (answer.ok) { input.value = ''; toast(t('Live.Sent'), 'success'); } else fail(answer.error || t('Live.Refused'));
  });

  show(root.querySelector(`[data-live-view="${root.dataset.liveStart}"]`) ? root.dataset.liveStart : 'processes');
}
