// The agent on a Windows 11 that really restarts: the job "windows-vm" of build.yml (gh workflow run build.yml --ref <branch> -f vm=true). A virtual machine with the evaluation
// version of Microsoft, a normal user signed in, the missing updates of the month: a job that restarts, a sequence across a restart, a ring with a big update, a power cut.
//   node restart.mjs <windows.iso> <folder with space>      (MATHUB_URL, PG* come from the workflow)
import { chromium } from 'playwright-core';
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { administrator, agentConsoles, agentTrays, agentWindows, check, must, pressButton, report, say, sleep, until } from './common.mjs';
import { Machine } from './machine.mjs';

const [iso, folder] = process.argv.slice(2);
const base = process.env.MATHUB_URL ?? 'http://localhost:4917';
const inside = 'http://10.0.2.2:4917'; // the same MatHub, seen from the virtual machine
const out = path.resolve(process.env.MATHUB_OUT ?? 'windows-out');
fs.mkdirSync(out, { recursive: true });

const sql = text => execFileSync('psql', ['-d', 'mathub', '-At', '-F', '\t', '-c', text], { encoding: 'utf8' }).trim();
const rows = text => sql(text).split('\n').filter(Boolean).map(l => l.split('\t'));
const vm = new Machine(folder, out);
const system = (script, options) => vm.run('system', script, options);
const person = (script, options) => vm.run('person', script, options);

const minutes = since => `${((Date.now() - since) / 60000).toFixed(1)} min`;
const kinds = { restart: 6, sequence: 7, patchInstall: 8, patchRestart: 9 }; // JobKind
const lastRun = kind => rows(`select r."Id", r."Status", coalesce(r."ExitCode"::text,''), replace(coalesce(r."Output",''), E'\\n', ' | ') from "JobRun" r join "Job" j on j."Id"=r."JobId" where j."Kind"=${kind} order by r."Id" desc limit 1`)[0];
const over = run => run && !['1', '2'].includes(run[1]); // neither queued nor running
const client = column => sql(`select coalesce(${column}::text,'') from "Client" where "Id"=${id}`);
const windowsBuild = () => system(`$v=Get-ItemProperty 'HKLM:\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion'; "$($v.CurrentBuild).$($v.UBR)"`);

let id;

const browser = await chromium.launch({ headless: true });
const context = await browser.newContext({ locale: 'en-US', viewport: { width: 1360, height: 900 } });
context.setDefaultTimeout(20000);
const page = await context.newPage();
const admin = administrator(page, base);
const shot = name => page.screenshot({ path: path.join(out, `page-${name}.png`) }).catch(() => {});

const save = 'main button[type=submit].mat-btn--primary';
async function script(name, code) {
  await page.goto(`${base}/scripts/edit`);
  await page.fill('[name=Name]', name);
  await page.evaluate(() => { document.querySelector('input[name=Editor][value=Code]').click(); document.querySelector('input[name=Language][value=PowerShell]')?.click(); });
  await admin.submit(save);
  await page.fill('[name=Code]', code);
  await admin.submit('[data-script-form] button[type=submit].mat-btn--primary');
}

// ---- what the test needs in MatHub: before Windows, a mistake shows at once ------------------------------------------------------------------------------

const pages = await check('First account, three scripts and a sequence with a restart', async () => {
  await admin.firstAccount();
  for (const name of ['Before', 'After']) await script(name, `"${name}: started " + (Get-CimInstance Win32_OperatingSystem).LastBootUpTime.ToUniversalTime().ToString('o')`);
  await script('Long', 'Start-Sleep 600');
  await page.goto(`${base}/sequences/edit`);
  await page.fill('[name=Name]', 'Across a restart');
  // a new one begins with a script, a restart and an inventory: the last one makes room for the second script
  await page.locator('[data-step][data-kind=Inventory] [data-step-remove]').click();
  await page.locator('[data-step-add=Script]').click();
  const choices = page.locator('[data-step] select[data-part=ScriptId]');
  await choices.nth(0).selectOption({ label: 'Before' });
  await choices.nth(1).selectOption({ label: 'After' });
  await shot('sequence');
  await admin.submit(save);
  const [scripts, steps] = [rows('select "Name", length("Content") from "Script" order by "Id"'), sql('select "Steps" from "Sequence"')];
  must(scripts.length === 3 && scripts.every(r => Number(r[1]) > 10) && (steps.match(/kind/gi) ?? []).length === 3, `${JSON.stringify(scripts)} ${steps}`);
});

// ---- Windows itself -----------------------------------------------------------------------------------------------------------------------------------

const ready = pages && await check('Windows 11 installs itself, a normal user is signed in', async () => {
  const start = Date.now();
  await vm.start({ iso });
  let pictures = 0;
  let again = 0; // Windows restarts after about five minutes; a virtual computer that has not after fifteen is frozen: once more from the beginning (this is not what is tested)
  await until('Windows', 55 * 60, async () => {
    if (!vm.restarts && !again && Date.now() - start > 15 * 60_000) {
      await vm.screen('frozen');
      await vm.giveUp();
      say('  the setup of Windows froze: once more');
      again = Date.now();
      await vm.start({ iso });
    }
    if (vm.gone) throw new Error(vm.gone);
    if (Date.now() - start > pictures * 180_000) await vm.screen(`setup-${String(++pictures).padStart(2, '0')}`);
    return vm.here('system') && vm.here('person');
  }, 5000).catch(async e => {
    await vm.explain('why');
    throw new Error(`${e.message} (SYSTEM ${vm.here('system') ? 'answers' : 'is silent'}, the person ${vm.here('person') ? 'answers' : 'is silent'})`);
  });
  await vm.dropIso();
  const os = await system(`$o=Get-CimInstance Win32_OperatingSystem; "$($o.Caption) $($o.BuildNumber)"`);
  const who = await person(`$p=New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent()); "$($p.Identity.Name), administrator: $($p.IsInRole('Administrators'))"`);
  must(/administrator: False/.test(who), who);
  await sleep(20000);
  await vm.screen('desktop');
  return `${minutes(again || start)}${again ? ' (second try, the first one froze)' : ''}: ${os} (${await windowsBuild()}), ${who}`;
});

// ---- what the checks have in common ---------------------------------------------------------------------------------------------------------------------

// everything of the agent is there: the service, one tray of the person without a black window, and a message arrives
async function complete(name) {
  must(await system(`(Get-Service 'MatHub Agent').Status`) === 'Running', 'the service does not run');
  const tray = await until('the tray', 120, () => system(agentTrays));
  must(tray.split('\n').length === 1 && / person session /.test(tray), tray);
  const sent = await until('the message', 90, async () => { const a = await admin.live(id, 'message', 'The printers are back.\nPlease try again.'); return a.ok && a; }, 5000);
  must(sent.ok, JSON.stringify(sent));
  await until('the window', 30, () => person(agentWindows), 1000);
  await vm.screen(name);
  await person(pressButton('OK'));
  await sleep(1500);
  must(!await person(agentWindows), 'the window is still there');
  const black = await person(agentConsoles);
  must(!black, `a console window: ${black}`);
  return tray.replace(/\s+/g, ' ');
}

// the computer goes and comes back: QEMU counts it, the agent reports again, Windows says when it started
async function comesBack(before, boot, seconds = 900) {
  const start = Date.now();
  await until('the restart', seconds, () => vm.restarts > before, 1000);
  const gone = Date.now();
  await until('the agent after the restart', 45 * 60, () => { const now = client('"BootDate"'); return now && Date.parse(now) > Date.parse(boot) + 20_000; });
  const back = minutes(gone);
  await until('Windows after the restart', 600, () => vm.here('system') && vm.here('person'));
  return `restarted after ${minutes(start)}, the agent was back ${back} later (${vm.restarts - before} start(s))`;
}

const start = what => page.goto(`${base}/jobs/new?client=${id}&${what}`);

if (ready) {
  const installed = await check('Install the agent with the line of the page', async () => {
    const key = await admin.enrollmentKey();
    const said = await system(`powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "& ([scriptblock]::Create((irm '${inside}/agent/install.ps1'))) -Key '${key}'"`, { seconds: 300 });
    must(/installed and running/.test(said), said);
    id = await until('the client', 180, () => sql('select "Id" from "Client" where "LastInventoryDate" is not null limit 1'));
    return `client ${id}: ${client('"OperatingSystem"')}`;
  });
  if (installed) await tests();
}

async function tests() {
  await check('The symbol and a message, for a user without administrator rights', () => complete('message-after-install'));

  await check('A job restarts the computer: the agent, the symbol and the message are back', async () => {
    const [before, boot] = [vm.restarts, client('"BootDate"')];
    await start('kind=Restart');
    await admin.submit(save);
    const run = await until('the run', 180, () => { const r = lastRun(kinds.restart); return over(r) && r; });
    must(run[1] === '3', run.join(' ; '));
    await vm.screen('restart-notice');
    const said = await comesBack(before, boot);
    return `${said}; ${await complete('message-after-restart')}`;
  });

  await check('A sequence goes on after a restart', async () => {
    const [before, boot] = [vm.restarts, client('"BootDate"')];
    await start(`sequence=${sql('select "Id" from "Sequence"')}`);
    await admin.submit(save);
    const said = await comesBack(before, boot);
    const run = await until('the run', 300, () => { const r = lastRun(kinds.sequence); return over(r) && r; });
    const [one, two] = ['Before', 'After'].map(n => Date.parse(new RegExp(`${n}: started (\\S+)`).exec(run[3])?.[1]));
    must(run[1] === '3' && two > one, run.join(' ; '));
    return `${said}; ${run[3]}`;
  });

  await updates();

  await check('The power goes in the middle of a job: the agent is back', async () => {
    await start(`script=${sql(`select "Id" from "Script" where "Name"='Long'`)}`);
    await admin.submit(save);
    await until('the script', 120, () => lastRun(1)?.[1] === '2');
    await sleep(5000);
    const [before, boot] = [vm.restarts, client('"BootDate"')];
    await vm.cut();
    const said = await comesBack(before, boot);
    await complete('message-after-power-cut');
    return `${said}; the run says: ${lastRun(1).slice(1).join(' ; ')}`;
  });

  await check('What the agent wrote down', async () => {
    const log = await system(`Get-WinEvent -FilterHashtable @{LogName='Application';ProviderName='MatHub Agent'} -ErrorAction SilentlyContinue | sort TimeCreated | % { $_.TimeCreated.ToString('MM-dd HH:mm:ss') + ' ' + $_.LevelDisplayName + ' ' + ($_.Message -replace '\\s+',' ') }; Get-Content 'C:\\ProgramData\\MatHub Agent\\*.log' -ErrorAction SilentlyContinue; Get-Content C:\\vm\\setup.log`);
    fs.writeFileSync(path.join(out, 'agent.log'), log);
    return `${log.split('\n').length} lines`;
  }, { soft: true });
}

// ---- a ring installs what the month brought, the person is asked, Windows restarts -----------------------------------------------------------------------

async function updates() {
  const patches = () => rows(`select p."Id", p."Class", p."SizeBytes", x."State", p."Title" from "ClientPatch" x join "Patch" p on p."Id"=x."PatchId" where x."ClientId"=${id} order by p."SizeBytes" desc`);
  const missing = () => patches().filter(r => r[3] !== '2' && !['driver', 'feature'].includes(r[1])); // PatchState.Installed
  const show = () => { for (const r of patches()) say(`  ${r.join(' ; ')}`); };
  let first;

  const found = await check('The missing updates of a Windows that is months old', async () => {
    first = await windowsBuild();
    await page.goto(`${base}/clients/${id}/patches`);
    const button = page.locator('form[action*="Scan"] button:not([disabled])');
    if (await button.count()) await admin.submit('form[action*="Scan"] button');
    await until('the scan', 1500, () => sql(`select 1 from "Client" where "Id"=${id} and "LastPatchScanDate" is not null and not "PatchScanRequested"`), 5000);
    show();
    await page.goto(`${base}/clients/${id}/patches`);
    await shot('missing');
    must(missing().length > 0, `nothing is missing (${client('"PatchScanError"')})`);
    return `Windows ${first}: ${missing().length} updates`;
  });
  if (!found) return;

  for (let round = 1; round <= 3 && (round === 1 || missing().length > 0); round++) {
    const done = await check(`Round ${round}: the ring installs, the person says Yes, Windows restarts and is up to date`, async () => {
      const begin = Date.now();
      const open = missing().map(r => r[0]);
      const still = () => missing().filter(r => open.includes(r[0])).map(r => r[4]).join(' | '); // what Windows offers next does not count
      const last = Number(lastRun(kinds.patchInstall)?.[0] ?? 0);
      if (round === 1) await admin.ring('Ask');
      // the pauses between two rounds are over
      sql(`update "JobRun" set "FinishedDate"="FinishedDate" - interval '7 hours'`);
      let told = Date.now();
      const install = await until('the installation', 200 * 60, () => {
        if (Date.now() - told > 600_000) { told = Date.now(); say(`  still installing (${minutes(begin)}), run: ${lastRun(kinds.patchInstall)?.[1]}`); vm.screen('installing'); }
        const r = lastRun(kinds.patchInstall);
        return Number(r?.[0]) > last && over(r) && r;
      }, 5000);
      say(`  run (${minutes(begin)}): ${install.join(' ; ')}`);
      show();
      must(install[1] === '3', install.join(' ; '));
      const took = minutes(begin);

      if (!client('"RebootPendingSince"')) {
        must(!still(), `still missing: ${still()}`);
        return `${took}, no restart needed: ${install[3].slice(-200)}`;
      }

      const asked = await until('the question', 600, () => person(agentWindows), 3000);
      await vm.screen(`question-${round}`);
      const [before, boot] = [vm.restarts, client('"BootDate"')];
      await person(pressButton('Yes'));
      const said = await comesBack(before, boot);
      await until('the scan after the restart', 1800, () => !client('"RebootPendingSince"') && client('"PatchScanRequested"') === 'false', 5000);
      show();
      const now = await windowsBuild();
      await page.goto(`${base}/clients/${id}/patches`);
      await shot(`round-${round}`);
      must(!still(), `still missing: ${still()}`);
      return `installed in ${took}; "${asked}" → Yes; ${said}; Windows ${first} → ${now}, still missing: ${missing().length}; ${await complete(`message-after-round-${round}`)}`;
    });
    if (!done) { await vm.screen(`round-${round}-failed`); break; }
  }

  await check('Windows is newer than before, nothing is missing', async () => {
    const now = await windowsBuild();
    must(now !== first && missing().length === 0, `${first} → ${now}; missing: ${missing().map(r => r[4]).join(' | ')}`);
    return `${first} → ${now}`;
  });
  sql(`update "PatchRing" set "IsActive"=false`);
}

// ---- the result -----------------------------------------------------------------------------------------------------------------------------------------

await vm.screen('end').catch(() => {});
await browser.close();
const failed = report('Agent on a Windows 11 that restarts', path.join(out, 'summary.md'));
vm.stop();
process.exit(failed || !ready ? 1 : 0);
