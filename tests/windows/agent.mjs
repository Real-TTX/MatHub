// The agent on a real Windows that is thrown away afterwards: the job "windows-agent" of build.yml (gh workflow run build.yml --ref <branch> -f windows=true).
// It ends processes, changes services, installs updates and restarts: NEVER run it on a computer somebody uses. It refuses to start outside of GitHub Actions.
//   node agent.mjs live|updates|ring      (MATHUB_URL, PG* and the folders come from the workflow)
import { chromium } from 'playwright-core';
import { execFileSync, spawn, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';

if (process.env.GITHUB_ACTIONS !== 'true' || process.env.RUNNER_ENVIRONMENT !== 'github-hosted') {
  console.error('This test changes the computer it runs on. It only runs on a throwaway machine of GitHub Actions.');
  process.exit(64);
}

const part = process.argv[2] ?? 'live';
const base = process.env.MATHUB_URL ?? 'http://localhost:4917';
const out = path.resolve(process.env.MATHUB_OUT ?? 'windows-out');
fs.mkdirSync(out, { recursive: true });

const results = [];
const sleep = ms => new Promise(r => setTimeout(r, ms));
const say = text => console.log(`${new Date().toISOString().slice(11, 19)} ${text}`);

async function check(name, run, { soft = false } = {}) {
  const start = Date.now();
  try {
    const note = await run();
    results.push([soft ? 'info' : 'ok', name, note ?? '', Date.now() - start]);
    say(`OK    ${name}${note ? ` – ${note}` : ''}`);
    return true;
  } catch (e) {
    results.push([soft ? 'info' : 'FAIL', name, String(e.message ?? e).slice(0, 600), Date.now() - start]);
    say(`${soft ? 'INFO ' : 'FAIL '} ${name} – ${String(e.message ?? e).slice(0, 1200)}`);
    return false;
  }
}

function must(condition, message) {
  if (!condition) throw new Error(message);
}

async function until(what, seconds, probe, every = 2000) {
  const end = Date.now() + seconds * 1000;
  let last;
  for (;;) {
    last = await probe();
    if (last) return last;
    if (Date.now() > end) throw new Error(`${what}: not within ${seconds} s`);
    await sleep(every);
  }
}

// PowerShell 5.1, the one every Windows has
function ps(script, { ok = true, env = { ...process.env, PSModulePath: undefined } } = {}) {
  const r = spawnSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-EncodedCommand',
    Buffer.from(`$ProgressPreference='SilentlyContinue'; [Console]::OutputEncoding=[Text.Encoding]::UTF8; ${script}`, 'utf16le').toString('base64')], { encoding: 'utf8', maxBuffer: 1 << 26, env });
  if (ok && r.status !== 0) throw new Error(`PowerShell ${r.status}: ${(r.stderr || r.stdout).replace(/<[^>]+>|_x000[DA]_|#< CLIXML/g, ' ').replace(/\s+/g, ' ').slice(0, 800)}`);
  return r.stdout.trim();
}

const sql = text => execFileSync(path.join(process.env.PGBIN, 'psql.exe'), ['-U', 'postgres', '-h', 'localhost', '-d', 'mathub', '-At', '-F', '\t', '-c', text], { encoding: 'utf8', env: { ...process.env, PGPASSWORD: process.env.PGPASSWORD ?? 'root' } }).trim();
const rows = text => sql(text).split('\n').filter(Boolean).map(l => l.trim().split('\t'));

const installed = 'C:\\Program Files\\MatHub Agent\\mathub-agent.exe';
const browser = await chromium.launch({ headless: true });
const context = await browser.newContext({ locale: 'en-US', viewport: { width: 1360, height: 900 } });
context.setDefaultTimeout(20000);
const page = await context.newPage();
const shot = name => page.screenshot({ path: path.join(out, `${part}-${name}.png`) }).catch(() => {});

async function submit(selector) {
  await Promise.all([page.waitForNavigation(), page.locator(selector).first().click()]);
}

// a button that asks first (data-confirm): the dialog of MatUi
async function submitConfirmed(selector) {
  await page.locator(selector).first().click();
  const yes = page.locator('dialog[open] button[value=ok]').last();
  await yes.waitFor({ state: 'visible' });
  await Promise.all([page.waitForNavigation(), yes.click()]);
}

async function live(id, kind, argument) {
  if (!page.url().includes(`/clients/${id}/live`)) await page.goto(`${base}/clients/${id}/live`);
  return page.evaluate(async ([id, kind, argument]) => {
    const body = new FormData();
    if (argument !== undefined) body.append('argument', argument);
    const token = document.querySelector('input[name=__RequestVerificationToken], meta[name=csrf-token]');
    const r = await fetch(`/live/clients/${id}/${kind}`, { method: 'POST', body, headers: { RequestVerificationToken: token?.value ?? token?.content ?? '' } });
    return r.ok ? r.json() : { ok: false, error: `HTTP ${r.status}` };
  }, [id, kind, argument]);
}

const screen = name => ps(`Add-Type -AssemblyName System.Windows.Forms, System.Drawing; $b=[Windows.Forms.Screen]::PrimaryScreen.Bounds; $i=New-Object Drawing.Bitmap $b.Width,$b.Height
  $g=[Drawing.Graphics]::FromImage($i); $g.CopyFromScreen($b.Location,[Drawing.Point]::Empty,$b.Size); $i.Save('${path.join(out, `${part}-${name}.png`)}')`, { ok: false });

// the windows of the agent on the desktop, and a click on one of their buttons, the way a person sees them (UI Automation)
const windows = () => ps(`Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes; $ids=@(Get-Process mathub-agent -ErrorAction SilentlyContinue | % Id)
  [Windows.Automation.AutomationElement]::RootElement.FindAll('Children',[Windows.Automation.Condition]::TrueCondition) | ? { $ids -contains $_.Current.ProcessId } | % { $_.Current.Name }`, { ok: false });
const press = button => ps(`Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms; $ids=@(Get-Process mathub-agent | % Id)
  $w=[Windows.Automation.AutomationElement]::RootElement.FindAll('Children',[Windows.Automation.Condition]::TrueCondition) | ? { $ids -contains $_.Current.ProcessId } | select -First 1
  if (-not $w) { throw 'no window' }
  $names=@($w.FindAll('Descendants',[Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name })
  $b=$w.FindFirst('Descendants',(New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty,'${button}')))
  if (-not $b) { throw ('no button ${button} in: ' + ($names -join ' | ')) }
  $p=$null; if ($b.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern,[ref]$p)) { $p.Invoke(); 'invoked' } else {
    Add-Type -Namespace N -Name U -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y); [DllImport("user32.dll")] public static extern void mouse_event(uint f,uint x,uint y,uint d,int e);'
    $r=$b.Current.BoundingRectangle; [void][N.U]::SetCursorPos([int]($r.X+$r.Width/2),[int]($r.Y+$r.Height/2)); [N.U]::mouse_event(2,0,0,0,0); [N.U]::mouse_event(4,0,0,0,0); 'clicked' }`);

const startTray = () => spawn(installed, ['tray'], { detached: true, stdio: 'ignore' }).unref();
const lastRun = kind => rows(`select r."Id", r."Status", coalesce(r."ExitCode"::text,''), replace(coalesce(r."Output",''), E'\\n', ' | ') from "JobRun" r join "Job" j on j."Id"=r."JobId" where j."Kind"=${kind} order by r."Id" desc limit 1`)[0];
const kinds = { patchInstall: 8, patchRestart: 9, ask: 2, force: 3 }; // JobKind, RebootBehaviour

// ---- the way of an administrator: account, key, the line for the PowerShell ---------------------------------------------------------------------------

let id;
await check('First account', async () => {
  await page.goto(`${base}/Account/Register`);
  await page.fill('[name=DisplayName]', 'Alex Admin');
  await page.fill('[name=Email]', 'admin@example.com');
  for (const f of await page.$$('input[type=password]')) await f.fill('Start12345');
  await submit('main form button[type=submit], form button[type=submit]');
  must(!page.url().includes('/Account/'), `still on ${page.url()}`);
});

const ready = await check('Install the agent with the line of the page', async () => {
  await page.goto(`${base}/enrollment/edit`);
  await page.fill('[name=Name]', 'Test');
  await page.evaluate(() => { const a = document.querySelector('input[type=checkbox][name=AutoApprove]'); if (a && !a.checked) a.click(); });
  await submit('main button[type=submit].mat-btn--primary');
  const text = await page.evaluate(() => document.body.innerText + ' ' + [...document.querySelectorAll('input')].map(i => i.value).join(' '));
  const key = /-Key\s+["']?(mhk_[A-Za-z0-9_-]+)/.exec(text)?.[1];
  must(key, 'no key on the page');
  const said = ps(`& ([scriptblock]::Create((irm '${base}/agent/install.ps1'))) -Key '${key}' *>&1 | Out-String`, { env: process.env }); // as it is: started from PowerShell 7
  must(/installed and running/.test(said), said);
  id = await until('the client', 90, () => sql('select "Id" from "Client" where "LastInventoryDate" is not null limit 1'));
  return `client ${id} with its inventory`;
});

if (ready) {
  await check('Service, account, entry in Installed apps', () => {
    const s = JSON.parse(ps(`$s=Get-CimInstance Win32_Service -Filter "Name='MatHub Agent'"; $u=Get-ChildItem HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall | % { Get-ItemProperty $_.PSPath } | ? DisplayName -eq 'MatHub Agent' | select -First 1
      [pscustomobject]@{ state=$s.State; start=$s.StartMode; account=$s.StartName; version=$u.DisplayVersion; tray=(Get-ItemProperty HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run).'MatHub Agent Tray' } | ConvertTo-Json`));
    must(s.state === 'Running' && s.start === 'Auto' && s.account === 'LocalSystem' && s.version && s.tray, JSON.stringify(s));
    return JSON.stringify(s);
  });
  await check('This Windows', () => ps(`$o=Get-CimInstance Win32_OperatingSystem; "$($o.Caption) $($o.BuildNumber); session $((Get-Process -Id $PID).SessionId); explorer in: $((Get-Process explorer -ErrorAction SilentlyContinue | % SessionId) -join ','); wuauserv $((Get-Service wuauserv).Status)/$((Get-Service wuauserv).StartType)"`), { soft: true });
  await (part === 'live' ? liveActions() : updates());
}

// ---- live ---------------------------------------------------------------------------------------------------------------------------------------------

// the tray of the person: which file it runs from, and whose it is
function trays() {
  return ps(`Get-CimInstance Win32_Process -Filter "Name like 'mathub-agent%'" | ? CommandLine -match ' tray' | % { $o=Invoke-CimMethod $_ -MethodName GetOwner; "$($_.ProcessId) $($o.User) session $($_.SessionId) $($_.ExecutablePath)" }`, { ok: false });
}

// a black window of the agent: its title is the path of the program
function consoles() {
  return ps(`Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes; [Windows.Automation.AutomationElement]::RootElement.FindAll('Children',[Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name } | ? { $_ -match 'mathub-agent|MatHub Agent\\\\' }`, { ok: false });
}

async function message(name) {
  const a = await live(id, 'message', 'The printers are back.\nPlease try again.');
  must(a.ok, JSON.stringify(a));
  const seen = await until('the window', 20, () => windows(), 1000);
  screen(name);
  press('OK');
  await sleep(1500);
  must(!windows(), `the window is still there: ${windows()}`);
  return `window "${seen}"`;
}

async function liveActions() {
  await check('The symbol beside the clock is there without a new sign-in', async () => {
    const t = await until('the tray', 30, () => trays());
    must(!/SYSTEM/i.test(t) && t.split('\n').length === 1, t);
    must(!consoles(), `a console window: ${consoles()}`);
    await sleep(3000);
    await message('message-after-install');
    return t;
  });
  await check('The sign-in and the start menu open no console window', async () => {
    ps(`Get-CimInstance Win32_Process -Filter "Name='mathub-agent.exe'" | ? CommandLine -match ' tray' | % { Stop-Process -Id $_.ProcessId -Force }`);
    // as Windows does it: through the shell, from the desktop
    ps(`$shell=New-Object -ComObject Shell.Application; $shell.ShellExecute('${installed}','tray'); Start-Sleep 5; $shell.ShellExecute("$env:ProgramData\\Microsoft\\Windows\\Start Menu\\Programs\\MatHub Kiosk.lnk")`);
    await sleep(6000);
    screen('kiosk');
    must(trays(), 'no tray');
    const open = windows();
    must(/MatHub/.test(open), `no kiosk: ${open}`);
    must(!consoles(), `a console window: ${consoles()}`);
    ps(`Get-CimInstance Win32_Process -Filter "Name='mathub-agent.exe'" | ? CommandLine -match ' kiosk' | % { Stop-Process -Id $_.ProcessId -Force }`);
    return `window "${open}"`;
  });
  await check('The console runs as SYSTEM', async () => {
    const t = Date.now();
    const a = await live(id, 'console', 'whoami; 2 + 3');
    must(a.ok && /nt authority\\system/i.test(a.data) && /\b5\b/.test(a.data), JSON.stringify(a));
    return `${Date.now() - t} ms`;
  });
  await check('Processes: list, end one, it is gone', async () => {
    const child = spawn('ping.exe', ['-n', '600', '127.0.0.1'], { stdio: 'ignore' });
    await sleep(1500);
    const list = JSON.parse((await live(id, 'processes')).data);
    must(list.some(p => p.id === child.pid), 'the process is not in the list');
    const a = await live(id, 'process-kill', String(child.pid));
    must(a.ok, JSON.stringify(a));
    await sleep(500);
    must(child.exitCode !== null || child.signalCode !== null, 'it still runs');
    return `${list.length} processes`;
  });
  await check('Processes: one that is already gone, and a protected one', async () => {
    const gone = await live(id, 'process-kill', '999999');
    const system = await live(id, 'process-kill', '4');
    must(!gone.ok && gone.error && !system.ok && system.error, JSON.stringify([gone, system]));
    return `"${gone.error}" / "${system.error}"`;
  });
  await check('Services: stop, start, restart', async () => {
    const state = () => ps('(Get-Service Spooler).Status');
    ps('Set-Service Spooler -StartupType Manual; Start-Service Spooler');
    const list = JSON.parse((await live(id, 'services')).data);
    must(list.find(s => s.name === 'Spooler')?.running, 'the list does not say that it runs');
    const stop = await live(id, 'service-stop', 'Spooler');
    must(stop.ok && state() === 'Stopped', `stop: ${JSON.stringify(stop)} ${state()}`);
    const start = await live(id, 'service-start', 'Spooler');
    must(start.ok && state() === 'Running', `start: ${JSON.stringify(start)} ${state()}`);
    const before = ps(`(Get-CimInstance Win32_Service -Filter "Name='Spooler'").ProcessId`);
    const again = await live(id, 'service-restart', 'Spooler');
    const after = ps(`(Get-CimInstance Win32_Service -Filter "Name='Spooler'").ProcessId`);
    must(again.ok && state() === 'Running' && before !== after, `restart: ${JSON.stringify(again)} ${before} ${after}`);
    return `${list.length} services`;
  });
  await check('Services: one others depend on', async () => {
    // LanmanWorkstation and others need it: Windows has to stop them first
    const deps = ps(`(Get-Service LanmanWorkstation).DependentServices | ? Status -eq Running | % Name`);
    const a = await live(id, 'service-restart', 'LanmanWorkstation');
    const state = ps('(Get-Service LanmanWorkstation).Status');
    must(a.ok && state === 'Running', `${JSON.stringify(a)} ${state} (depending: ${deps})`);
    const missing = deps.split(/\s+/).filter(Boolean).filter(n => ps(`(Get-Service '${n}').Status`) !== 'Running');
    must(missing.length === 0, `no longer running: ${missing.join(', ')}`);
    return `depending: ${deps || 'none'}`;
  });
  await check('Services: a disabled one, an unknown one, the agent itself', async () => {
    ps('Stop-Service Spooler; Set-Service Spooler -StartupType Disabled');
    const answers = [await live(id, 'service-start', 'Spooler'), await live(id, 'service-start', 'NoSuchService'), await live(id, 'service-stop', 'MatHub Agent')];
    must(answers.every(a => !a.ok && a.error), JSON.stringify(answers));
    must(ps(`(Get-Service 'MatHub Agent').Status`) === 'Running', 'the agent stopped itself');
    return answers.map(a => `"${a.error}"`).join(' / ');
  });
  await check('Events', async () => {
    const a = await live(id, 'events');
    must(a.ok, JSON.stringify(a).slice(0, 300));
    return `${JSON.parse(a.data).length} events`;
  });
  await check('A message when nobody is there', async () => {
    ps(`Get-CimInstance Win32_Process -Filter "Name='mathub-agent.exe'" | ? CommandLine -match ' tray' | % { Stop-Process -Id $_.ProcessId -Force }`);
    await sleep(65000);
    const a = await live(id, 'message', 'Hello?');
    must(!a.ok && a.error, JSON.stringify(a));
    return a.error;
  });
  await check('A message to the person at the computer', async () => {
    startTray();
    await sleep(8000);
    return message('message');
  });
  await check('The page: ending a process with the button', async () => {
    const child = spawn('ping.exe', ['-n', '600', '127.0.0.1'], { stdio: 'ignore' });
    await sleep(1000);
    await page.goto(`${base}/clients/${id}/live`);
    const row = page.locator('tr', { has: page.locator(`td:text-is("${child.pid}")`) });
    await row.waitFor();
    await row.locator('button').last().click();
    await page.locator('dialog[open] button[value=ok]').last().click();
    await until('the end', 15, () => child.exitCode !== null || child.signalCode !== null, 300);
    await sleep(800);
    await shot('processes');
  });
  await check('The activity log names every change', () => {
    const found = rows(`select "Action", count(*) from "Activity" where "Action" like 'live-%' group by 1 order by 1`).map(r => r.join(' × '));
    must(found.length >= 6, found.join(', '));
    return found.join(', ');
  });
  await check('The agent comes back after a crash', async () => {
    const pid = ps(`(Get-CimInstance Win32_Service -Filter "Name='MatHub Agent'").ProcessId`);
    ps(`Stop-Process -Id ${pid} -Force`);
    await until('the service', 90, () => { const p = ps(`(Get-CimInstance Win32_Service -Filter "Name='MatHub Agent'").ProcessId`); return p !== '0' && p !== pid; });
    await until('the line', 60, async () => (await live(id, 'console', '1')).ok);
  });
  await check('The agent updates itself', async () => {
    const next = process.env.MATHUB_NEXT_AGENT;
    must(next && fs.existsSync(path.join(next, 'agent.version')), 'no second version');
    const version = fs.readFileSync(path.join(next, 'agent.version'), 'utf8').trim();
    fs.copyFileSync(path.join(next, 'mathub-agent.exe'), path.join(process.env.MATHUB_AGENT_DIR, 'mathub-agent.exe'));
    fs.copyFileSync(path.join(next, 'agent.version'), path.join(process.env.MATHUB_AGENT_DIR, 'agent.version'));
    await until(`version ${version}`, 180, () => sql(`select 1 from "Client" where "Id"=${id} and "AgentVersion"='${version}'`), 3000);
    must(ps(`(Get-Service 'MatHub Agent').Status`) === 'Running', 'the service does not run');
    const entry = ps(`(Get-ChildItem HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall | % { Get-ItemProperty $_.PSPath } | ? DisplayName -eq 'MatHub Agent').DisplayVersion`);
    must(version.includes(entry) || entry.includes(version.replace(/^.*?-/, '')) || entry === version, `Installed apps says ${entry}`);
    const t = await until('the new tray', 60, () => { const now = trays(); return now && !/\.old-/.test(now) && now; });
    must(t.split('\n').length === 1, t);
    await sleep(3000);
    await message('message-after-update');
    must(!consoles(), `a console window: ${consoles()}`);
    return `${version}, Installed apps ${entry}, tray ${t}`;
  });
  await check('Uninstall leaves nothing', async () => {
    const said = ps(`& '${installed}' uninstall --quiet --delete-data; "exit $LASTEXITCODE"`);
    must(/exit 0/.test(said), said);
    await sleep(8000);
    const left = JSON.parse(ps(`[pscustomobject]@{ service=[bool](Get-Service 'MatHub Agent' -ErrorAction SilentlyContinue); program=(Test-Path 'C:\\Program Files\\MatHub Agent'); data=(Test-Path 'C:\\ProgramData\\MatHub Agent')
      run=[bool](Get-ItemProperty HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run).'MatHub Agent Tray'; process=@(Get-Process mathub-agent -ErrorAction SilentlyContinue).Count
      entry=@(Get-ChildItem HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall | % { Get-ItemProperty $_.PSPath } | ? DisplayName -eq 'MatHub Agent').Count } | ConvertTo-Json`));
    must(!left.service && !left.program && !left.data && !left.run && !left.process && !left.entry, JSON.stringify(left));
  });
}

// ---- updates and the restart ------------------------------------------------------------------------------------------------------------------------------

async function updates() {
  const policy = 'HKLM:\\SOFTWARE\\Policies\\Microsoft\\Windows\\WindowsUpdate\\AU';
  const noAuto = () => ps(`(Get-ItemProperty '${policy}' -ErrorAction SilentlyContinue).NoAutoUpdate`);
  const state = () => rows(`select p."Id", p."Class", p."SizeBytes", x."State", p."Title" from "ClientPatch" x join "Patch" p on p."Id"=x."PatchId" where x."ClientId"=${id} order by p."SizeBytes"`);
  const missing = () => state().filter(r => r[3] !== installedState);
  const installedState = '2'; // PatchState

  await check('Prepare Windows Update of the runner', () => {
    ps(`Set-Service wuauserv -StartupType Manual; Set-Service UsoSvc -StartupType Manual -ErrorAction SilentlyContinue; Start-Service wuauserv; Remove-ItemProperty '${policy}' -Name NoAutoUpdate -ErrorAction SilentlyContinue`);
  });
  const scanned = await check('The agent reports what is missing', async () => {
    await page.goto(`${base}/clients/${id}/patches`);
    const scan = page.locator('form[action*="Scan"] button:not([disabled])');
    if (await scan.count()) await submit('form[action*="Scan"] button');
    await until('the scan', 420, () => sql(`select 1 from "Client" where "Id"=${id} and "LastPatchScanDate" is not null and not "PatchScanRequested"`), 4000);
    await page.goto(`${base}/clients/${id}/patches`);
    await shot('missing');
    say(`error: ${sql(`select coalesce("PatchScanError",'none') from "Client" where "Id"=${id}`)}`);
    for (const r of state()) say(`  ${r.join(' ; ')}`);
    must(state().length > 0, 'no update is missing on this machine');
    return `${state().length} updates`;
  });

  if (scanned) {
    if (part === 'updates') await check('Install one update with the button of its page', async () => {
      const one = missing()[0];
      await page.goto(`${base}/patches/${one[0]}`);
      await submitConfirmed('form[action*="Install"] button');
      const job = await until('the run', 1500, () => { const r = lastRun(kinds.patchInstall); return r && !['1', '2'].includes(r[1]) && r; }, 5000);
      say(`  run: ${job.join(' ; ')}`);
      must(job[1] === '3', job.join(' ; '));
      const now = state().find(r => r[0] === one[0]);
      await page.goto(`${base}/clients/${id}/patches`);
      await shot('one-installed');
      must(!now || now[3] === installedState, `still missing: ${now?.join(' ; ')}`);
      return `${one[4]} → ${job[3].slice(0, 200)}`;
    });

    await check('A ring installs the rest by itself and takes Windows Update over', async () => {
      const left = missing();
      await page.goto(`${base}/patches/rings/edit`);
      await page.fill('[name=Name]', 'Everything');
      await page.evaluate(() => {
        for (const c of document.querySelectorAll('input[name=AutoClasses]')) c.checked = !['driver', 'feature'].includes(c.value);
        document.querySelector('[name=DelayDays]').value = '0';
        document.querySelector('input[name=Reboot][value=Never]').click();
      });
      const before = Number(lastRun(kinds.patchInstall)?.[0] ?? 0);
      // the hour after an installation is over
      sql(`update "JobRun" set "FinishedDate"="FinishedDate" - interval '7 hours'`);
      await submit('main button[type=submit].mat-btn--primary');
      await until('the policy', 120, () => noAuto() === '1', 5000);
      if (left.length === 0) { must(part !== 'ring', 'nothing was left to install'); return 'policy set; nothing was left to install'; }
      const job = await until('the run', 3000, () => { const r = lastRun(kinds.patchInstall); return r && Number(r[0]) > before && !['1', '2'].includes(r[1]) && r; }, 10000);
      say(`  run: ${job.join(' ; ')}`);
      for (const r of state()) say(`  ${r.join(' ; ')}`);
      await page.goto(`${base}/clients/${id}/patches`);
      await shot('ring');
      must(job[1] === '3', job.join(' ; '));
      must(missing().filter(r => !['driver', 'feature'].includes(r[1])).length < left.length, 'as many are missing as before');
      return job[3].slice(-300);
    });
  }

  if (part === 'ring') return;

  // nothing really restarts this machine: the guard takes every restart back and writes down that there was one
  const log = path.join(out, 'restarts.txt');
  const guard = spawn('powershell.exe', ['-NoProfile', '-Command', `while ($true) { shutdown.exe /a 2>$null; if ($LASTEXITCODE -eq 0) { Add-Content '${log}' (Get-Date -Format o) }; Start-Sleep 3 }`], { stdio: 'ignore' });
  const planned = () => (fs.existsSync(log) ? fs.readFileSync(log, 'utf8').trim().split('\n').length : 0);
  const event = () => ps(`Get-WinEvent -FilterHashtable @{LogName='System';Id=1074;StartTime=(Get-Date).AddMinutes(-20)} -ErrorAction SilentlyContinue | select -First 1 | % { $_.Message -replace '\\s+',' ' }`, { ok: false });
  const pending = 'HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\WindowsUpdate\\Auto Update\\RebootRequired';

  const reboot = async (kind, { answer, tray }) => {
    ps(`if (-not (Test-Path '${pending}')) { New-Item '${pending}' -Force | Out-Null }`);
    ps(`Get-CimInstance Win32_Process -Filter "Name='mathub-agent.exe'" | ? CommandLine -match ' tray' | % { Stop-Process -Id $_.ProcessId -Force }`);
    if (tray) { startTray(); await sleep(6000); } else { await sleep(65000); }
    sql(`update "JobRun" set "FinishedDate"="FinishedDate" - interval '7 hours'; update "Client" set "PatchScanRequested"=true, "RebootPendingSince"=coalesce("RebootPendingSince", now()) where "Id"=${id}; update "PatchRing" set "Reboot"='${kind}', "RebootDeadlineHours"=48`);
    const [before, had] = [Number(lastRun(kinds.patchRestart)?.[0] ?? 0), planned()];
    if (answer) {
      const seen = await until('the question', 240, () => windows(), 2000);
      say(`  question: ${seen}`);
      screen(`question-${answer}`);
      press(answer);
    }
    const job = await until('the run', 300, () => { const r = lastRun(kinds.patchRestart); return r && Number(r[0]) > before && !['1', '2'].includes(r[1]) && r; }, 2000);
    await sleep(5000);
    return { job, restarted: planned() > had };
  };

  await check('Restart: the person says No, it is put off', async () => {
    const r = await reboot(kinds.ask, { answer: 'No', tray: true });
    must(!r.restarted && /put off/.test(r.job[3]), JSON.stringify(r));
    return r.job[3];
  });
  await check('Restart: the person says Yes, Windows plans it', async () => {
    const r = await reboot(kinds.ask, { answer: 'Yes', tray: true });
    must(r.restarted && r.job[1] === '3', `${JSON.stringify(r)} ${event()}`);
    return event();
  });
  await check('Restart: somebody is signed in but cannot be asked', async () => {
    const r = await reboot(kinds.ask, { tray: false });
    must(r.job[1] === '3', JSON.stringify(r));
    return `${r.restarted ? 'planned' : 'put off'}: ${r.job[3]}`;
  });
  await check('Restart: a ring that forces it', async () => {
    const r = await reboot(kinds.force, { tray: true });
    must(r.restarted && r.job[1] === '3', `${JSON.stringify(r)} ${event()}`);
    return event();
  });
  guard.kill();

  await check('Without the ring Windows installs by itself again', async () => {
    sql(`update "PatchRing" set "IsActive"=false`);
    await until('the policy', 120, () => noAuto() === '', 5000);
  });
}

// ---- the result ---------------------------------------------------------------------------------------------------------------------------------------------

await browser.close();
ps(`Get-WinEvent -FilterHashtable @{LogName='Application';ProviderName='MatHub Agent'} -ErrorAction SilentlyContinue | sort TimeCreated | % { $_.TimeCreated.ToString('HH:mm:ss') + ' ' + $_.LevelDisplayName + ' ' + $_.Message } | Set-Content -Encoding utf8 '${path.join(out, `${part}-agent.log`)}'
  Copy-Item 'C:\\ProgramData\\MatHub Agent\\*.log' '${out}' -ErrorAction SilentlyContinue`, { ok: false });
const table = ['| | Check | Result | s |', '|---|---|---|---|', ...results.map(([s, n, t, ms]) => `| ${s} | ${n} | ${t.replace(/[|\r\n]+/g, ' ').slice(0, 300)} | ${(ms / 1000).toFixed(1)} |`)].join('\n');
fs.appendFileSync(process.env.GITHUB_STEP_SUMMARY ?? path.join(out, 'summary.md'), `### Agent on Windows: ${part}\n\n${table}\n`);
console.log(table);
const failed = results.filter(r => r[0] === 'FAIL').length;
console.log(`${results.length} checks, ${failed} failed`);
process.exit(failed || !ready ? 1 : 0);
