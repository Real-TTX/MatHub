// What the tests of the agent on Windows share: the checks and their result, the way of an administrator through the pages, and the windows of the agent as a person sees them.
import fs from 'node:fs';

export const results = [];
export const sleep = ms => new Promise(r => setTimeout(r, ms));
export const say = text => console.log(`${new Date().toISOString().slice(11, 19)} ${text}`);

export async function check(name, run, { soft = false } = {}) {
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

export function must(condition, message) {
  if (!condition) throw new Error(message);
}

export async function until(what, seconds, probe, every = 2000) {
  const end = Date.now() + seconds * 1000;
  for (;;) {
    const last = await probe();
    if (last) return last;
    if (Date.now() > end) throw new Error(`${what}: not within ${seconds} s`);
    await sleep(every);
  }
}

/** Writes the table of the checks; the number of the failed ones. */
export function report(title, file) {
  const table = ['| | Check | Result | s |', '|---|---|---|---|', ...results.map(([s, n, t, ms]) => `| ${s} | ${n} | ${t.replace(/[|\r\n]+/g, ' ').slice(0, 300)} | ${(ms / 1000).toFixed(1)} |`)].join('\n');
  fs.appendFileSync(process.env.GITHUB_STEP_SUMMARY ?? file, `### ${title}\n\n${table}\n`);
  console.log(table);
  const failed = results.filter(r => r[0] === 'FAIL').length;
  console.log(`${results.length} checks, ${failed} failed`);
  return failed;
}

/** The pages of MatHub as the administrator uses them. */
export function administrator(page, base) {
  const submit = selector => Promise.all([page.waitForNavigation(), page.locator(selector).first().click()]);
  return {
    submit,

    // the choice from a list, as a person makes it: open it, click the row (MatUi's picker; its input is hidden)
    async choose(field, label) {
      await page.locator(`.mat-picker:has([name="${field}"]) .mat-picker__trigger`).click();
      await page.locator('[role=option]:visible, .mat-picker__option:visible', { hasText: label }).first().click();
      must(await page.locator(`[name="${field}"]`).first().inputValue(), `${field}: "${label}" was not taken`);
    },

    // a button that asks first (data-confirm): the dialog of MatUi
    async submitConfirmed(selector) {
      await page.locator(selector).first().click();
      const yes = page.locator('dialog[open] button[value=ok]').last();
      await yes.waitFor({ state: 'visible' });
      await Promise.all([page.waitForNavigation(), yes.click()]);
    },

    async live(id, kind, argument) {
      if (!page.url().includes(`/clients/${id}/live`)) await page.goto(`${base}/clients/${id}/live`);
      return page.evaluate(async ([id, kind, argument]) => {
        const body = new FormData();
        if (argument !== undefined) body.append('argument', argument);
        const token = document.querySelector('input[name=__RequestVerificationToken], meta[name=csrf-token]');
        const r = await fetch(`/live/clients/${id}/${kind}`, { method: 'POST', body, headers: { RequestVerificationToken: token?.value ?? token?.content ?? '' } });
        return r.ok ? r.json() : { ok: false, error: `HTTP ${r.status}` };
      }, [id, kind, argument]);
    },

    async firstAccount() {
      await page.goto(`${base}/Account/Register`);
      await page.fill('[name=DisplayName]', 'Alex Admin');
      await page.fill('[name=Email]', 'admin@example.com');
      for (const f of await page.$$('input[type=password]')) await f.fill('Start12345');
      await submit('main form button[type=submit], form button[type=submit]');
      must(!page.url().includes('/Account/'), `still on ${page.url()}`);
    },

    async enrollmentKey() {
      await page.goto(`${base}/enrollment/edit`);
      await page.fill('[name=Name]', 'Test');
      await page.evaluate(() => { const a = document.querySelector('input[type=checkbox][name=AutoApprove]'); if (a && !a.checked) a.click(); });
      await submit('main button[type=submit].mat-btn--primary');
      const text = await page.evaluate(() => document.body.innerText + ' ' + [...document.querySelectorAll('input')].map(i => i.value).join(' '));
      const key = /-Key\s+["']?(mhk_[A-Za-z0-9_-]+)/.exec(text)?.[1];
      must(key, 'no key on the page');
      return key;
    },

    /** A ring for everybody: every class but drivers and feature updates, without a delay. */
    async ring(reboot) {
      await page.goto(`${base}/patches/rings/edit`);
      await page.fill('[name=Name]', 'Everything');
      await page.evaluate(reboot => {
        for (const c of document.querySelectorAll('input[name=AutoClasses]')) c.checked = !['driver', 'feature'].includes(c.value);
        document.querySelector('[name=DelayDays]').value = '0';
        document.querySelector(`input[name=Reboot][value=${reboot}]`).click();
      }, reboot);
      await submit('main button[type=submit].mat-btn--primary');
    },
  };
}

const uia = 'Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes;';
const top = "[Windows.Automation.AutomationElement]::RootElement.FindAll('Children',[Windows.Automation.Condition]::TrueCondition)";

/** PowerShell for the session of the person: the names of the agent's windows. */
export const agentWindows = `${uia} $ids=@(Get-Process mathub-agent -ErrorAction SilentlyContinue | % Id); ${top} | ? { $ids -contains $_.Current.ProcessId } | % { $_.Current.Name }`;

/** … a black window of the agent: its title is the path of the program. */
export const agentConsoles = `${uia} ${top} | % { $_.Current.Name } | ? { $_ -match 'mathub-agent|MatHub Agent\\\\' }`;

/** … a click on a button of the agent's window. */
export const pressButton = button => `${uia} Add-Type -AssemblyName System.Windows.Forms; $ids=@(Get-Process mathub-agent | % Id)
  $w=${top} | ? { $ids -contains $_.Current.ProcessId } | select -First 1
  if (-not $w) { throw 'no window' }
  $names=@($w.FindAll('Descendants',[Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name })
  $b=$w.FindFirst('Descendants',(New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty,'${button}')))
  if (-not $b) { throw ('no button ${button} in: ' + ($names -join ' | ')) }
  $p=$null; if ($b.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern,[ref]$p)) { $p.Invoke(); 'invoked' } else {
    Add-Type -Namespace N -Name U -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y); [DllImport("user32.dll")] public static extern void mouse_event(uint f,uint x,uint y,uint d,int e);'
    $r=$b.Current.BoundingRectangle; [void][N.U]::SetCursorPos([int]($r.X+$r.Width/2),[int]($r.Y+$r.Height/2)); [N.U]::mouse_event(2,0,0,0,0); [N.U]::mouse_event(4,0,0,0,0); 'clicked' }`;

/** PowerShell of an administrator: the trays, whose they are and which file they run from. */
export const agentTrays = `Get-CimInstance Win32_Process -Filter "Name like 'mathub-agent%'" | ? CommandLine -match ' tray' | % { $o=Invoke-CimMethod $_ -MethodName GetOwner; "$($_.ProcessId) $($o.User) session $($_.SessionId) $($_.ExecutablePath)" }`;
