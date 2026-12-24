// The network boot for real: the job "pxe" of build.yml (gh workflow run build.yml --ref <branch> -f pxe=true), after pxe.sh. Empty virtual computers that only know the network.
//   node pxe.mjs windows|linux <folder>     windows: UEFI, Windows 11 with MatHub's own answer file and the agent; linux: BIOS, Debian with an answer file, and UEFI without a task
import { chromium } from 'playwright-core';
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import net from 'node:net';
import path from 'node:path';
import { administrator, check, must, report, say, sleep, until } from './common.mjs';
import { Machine } from './machine.mjs';

const [part, folder] = process.argv.slice(2);
const base = 'http://localhost:4910';
const out = path.resolve(process.env.MATHUB_OUT ?? 'windows-out');
fs.mkdirSync(out, { recursive: true });

const sql = text => execFileSync('docker', ['compose', 'exec', '-T', 'db', 'psql', '-U', 'mathub', '-d', 'mathub', '-At', '-F', '\t', '-c', text], { encoding: 'utf8' }).trim();
const minutes = since => `${((Date.now() - since) / 60000).toFixed(1)} min`;
const status = mac => sql(`select "Status" from "RolloutTask" where "MacAddress"='${mac}' order by "Id" desc limit 1`); // RolloutStatus
const [waiting, installing, completed] = ['1', '2', '3'];
const device = mac => sql(`select "Platform", "Manufacturer", "Product", "IpAddress", "BootCount" from "BootDevice" where "MacAddress"='${mac}'`).split('\t');

const browser = await chromium.launch({ headless: true });
const context = await browser.newContext({ locale: 'en-US', viewport: { width: 1360, height: 900 } });
context.setDefaultTimeout(20000);
context.setDefaultNavigationTimeout(300000); // boot.wim has half a gigabyte
const page = await context.newPage();
const admin = administrator(page, base);
const save = 'main button[type=submit].mat-btn--primary';
const shot = name => page.screenshot({ path: path.join(out, `page-${name}.png`), fullPage: true }).catch(() => {});
const radio = (name, value) => page.evaluate(([name, value]) => document.querySelector(`input[name="${name}"][value="${value}"]`).click(), [name, value]);
async function image(name, kind, files, kernelArguments) {
  await page.goto(`${base}/rollout/images/edit`);
  await page.fill('[name=Name]', name);
  await radio('Kind', kind);
  if (kernelArguments) await page.fill('[name=KernelArguments]', kernelArguments);
  await admin.submit(save);
  for (const [slot, file] of Object.entries(files)) {
    const form = `form:has(input[name=slot][value="${slot}"])`;
    await page.setInputFiles(`${form} input[type=file]`, file);
    await admin.submit(`${form} button[type=submit]`);
  }
  await shot('image');
}

async function task(mac, host, profile) {
  await page.goto(`${base}/rollout/tasks/edit`);
  await page.fill('[name=Mac]', mac);
  await page.fill('[name=HostName]', host);
  await admin.choose('ProfileId', profile);
  await admin.submit(save);
  must(status(mac) === waiting, `the task is not waiting: ${status(mac)}`);
}

async function boots(vm, mac, platform, seconds = 300) {
  const start = Date.now();
  const pictures = setInterval(() => vm.screen(`${vm.name}-boot-${Math.round((Date.now() - start) / 1000)}`), 15000);
  try {
    await until('the question of the computer at MatHub', seconds, () => vm.gone || device(mac).length > 1, 1000);
  } finally {
    clearInterval(pictures);
  }
  must(!vm.gone, vm.gone);
  const d = device(mac);
  must(d[0] === platform, d.join(' ; '));
  return `after ${Math.round((Date.now() - start) / 1000)} s: ${d.join(' ; ')}`;
}

// waits for the end of an installation, with a picture every 20 seconds at first and every three minutes later
async function installs(vm, mac, seconds) {
  const start = Date.now();
  let pictures = 0;
  await until('the end of the installation', seconds, async () => {
    must(!vm.gone, vm.gone);
    must(vm.restarts || Date.now() - start < 25 * 60_000, 'no restart within 25 minutes: the installation did not begin, see the pictures');
    if (Date.now() - start > (pictures < 12 ? pictures * 20_000 : (pictures - 11) * 180_000 + 60_000)) await vm.screen(`${vm.name}-install-${String(++pictures).padStart(2, '0')}`);
    return status(mac) === completed;
  }, 5000);
  return minutes(start);
}

const machine = name => {
  fs.mkdirSync(path.join(folder, name), { recursive: true });
  const vm = new Machine(path.join(folder, name), out);
  vm.name = name;
  return vm;
};

const machines = [];
const ready = await check('First account; the page "Setting up" says that everything is there', async () => {
  await admin.firstAccount();
  await page.goto(`${base}/rollout/setup`);
  await shot('setup');
  const text = await page.locator('main').innerText();
  must(!/missing/i.test(text) && await page.locator('.mat-pill--error').count() === 0, text.slice(0, 900));
});
if (ready) await (part === 'windows' ? windows() : linux());

// ---- Windows 11 on a computer with UEFI ------------------------------------------------------------------------------------------------------------------

async function windows() {
  const mac = '52:54:00:77:00:01';
  const vm = machine('uefi');
  machines.push(vm);

  const prepared = await check('Boot image (three uploads), profile and task', async () => {
    const at = name => path.join(folder, 'image', name);
    await image('Windows PE', 'WindowsPe', { 'boot.wim': at('boot.wim'), BCD: at('BCD'), 'boot.sdi': at('boot.sdi') });
    await page.goto(`${base}/rollout/profiles/edit`);
    await page.fill('[name=Name]', 'Windows 11');
    await radio('Kind', 'Windows');
    await admin.choose('BootImageId', 'Windows PE');
    await page.fill('[name=SourcePath]', '\\\\10.77.0.1\\win11');
    await page.fill('[name=SourceUser]', 'deploy');
    await page.fill('[name=SourcePassword]', 'Start12345');
    await page.fill('[name=ImageIndex]', '1');
    await page.fill('[name=Locale]', 'en-US');
    await page.fill('[name=AdminPassword]', 'Start12345');
    await shot('profile');
    await admin.submit(save);
    await task(mac, 'PXE-0001', 'Windows 11');
  });
  if (!prepared) return;

  const booted = await check('An empty computer boots from the network and asks MatHub (UEFI)', async () => {
    await vm.start({ tap: 'tap0', mac });
    const said = await boots(vm, mac, 'efi');
    must(status(mac) === installing, `the task: ${status(mac)}`);
    return said;
  });
  if (!booted) return;

  const installed = await check('Windows PE, the setup from the share, the agent enrolls: the task is completed', async () => installs(vm, mac, 60 * 60));
  if (!installed) await vm.state();
  await vm.screen('uefi-after');
  if (!installed) return;

  let id;
  await check('The new Windows is a client, under its name, without a question left', async () => {
    id = sql(`select "ClientId" from "RolloutTask" where "MacAddress"='${mac}'`);
    must(id, 'the task names no client');
    const state = `$s=Get-ItemProperty HKLM:\\SYSTEM\\Setup; $o=Get-CimInstance Win32_OperatingSystem
      [pscustomobject]@{ name=$env:COMPUTERNAME; os="$($o.Caption) $($o.BuildNumber)"; setup=$s.SystemSetupInProgress; oobe=$s.OOBEInProgress; zone=(Get-TimeZone).Id
        users=@(Get-LocalUser | ? Enabled | % Name) -join ','; screens=@(Get-Process LogonUI,explorer,WWAHost,CloudExperienceHostBroker,UserOOBEBroker,WebViewHost,msoobe,oobe* -ErrorAction SilentlyContinue | % ProcessName) -join ',' } | ConvertTo-Json -Compress`;
    let last = '';
    try {
      return await until('the end of the setup', 30 * 60, async () => {
        const a = await admin.live(id, 'console', state).catch(e => ({ error: e.message }));
        last = a.ok ? a.data : JSON.stringify(a);
        const s = a.ok && JSON.parse(a.data);
        return s && s.name === 'PXE-0001' && !s.setup && !s.oobe && s.zone === 'W. Europe Standard Time' && s.users === 'Administrator' && last;
      }, 15000);
    } catch (e) {
      throw new Error(`${e.message}: ${last}`);
    } finally {
      await vm.screen('uefi-ready');
    }
  });

  await check('The administrator signs in with the password of the profile', async () => {
    const a = await admin.live(id, 'console', `Add-Type -AssemblyName System.DirectoryServices.AccountManagement; $c=New-Object DirectoryServices.AccountManagement.PrincipalContext 'Machine'; "signs in: $($c.ValidateCredentials('Administrator','Start12345'))"`);
    must(a.ok && /signs in: True/.test(a.data), JSON.stringify(a));
  });

  await check('The next start goes to the disk, the agent is back', async () => {
    const [before, boot] = [vm.restarts, sql(`select "BootDate" from "Client" where "Id"=${id}`)];
    await page.goto(`${base}/jobs/new?client=${id}&kind=Restart`);
    await admin.submit(save);
    await until('the restart', 300, () => vm.restarts > before, 1000);
    const start = Date.now();
    await until('the agent', 1200, () => { const now = sql(`select "BootDate" from "Client" where "Id"=${id}`); return Date.parse(now) > Date.parse(boot) + 20_000; });
    must(status(mac) === completed, `the task: ${status(mac)}`);
    await page.goto(`${base}/rollout`);
    await shot('tasks');
    return `back after ${minutes(start)}; ${device(mac).join(' ; ')}`;
  });
  await vm.screen('uefi-end');
}

// ---- Linux on a computer with a BIOS, and a computer nobody made a task for -------------------------------------------------------------------------------

async function linux() {
  const [mac, stranger] = ['52:54:00:77:00:02', '52:54:00:77:00:03'];
  const [bios, uefi] = [machine('bios'), machine('stranger')];
  machines.push(bios, uefi);

  const prepared = await check('Boot image (two uploads), profile and task', async () => {
    await image('Debian 13', 'Linux', { kernel: path.join(folder, 'linux'), initrd: path.join(folder, 'initrd.gz') }, 'auto=true priority=critical url={answer} hostname={hostname} domain=lab interface=auto');
    await page.goto(`${base}/rollout/profiles/edit`);
    await page.fill('[name=Name]', 'Debian');
    await radio('Kind', 'Linux');
    await admin.choose('BootImageId', 'Debian 13');
    await page.fill('#AnswerFileLinux', `d-i debian-installer/locale string en_US.UTF-8
d-i keyboard-configuration/xkb-keymap select us
d-i mirror/country string manual
d-i mirror/http/hostname string deb.debian.org
d-i mirror/http/directory string /debian
d-i mirror/http/proxy string
d-i passwd/make-user boolean false
d-i passwd/root-password password Start12345
d-i passwd/root-password-again password Start12345
d-i clock-setup/utc boolean true
d-i time/zone string Europe/Berlin
d-i partman-auto/method string regular
d-i partman-auto/choose_recipe select atomic
d-i partman-partitioning/confirm_write_new_label boolean true
d-i partman/choose_partition select finish
d-i partman/confirm boolean true
d-i partman/confirm_nooverwrite boolean true
d-i base-installer/install-recommends boolean false
tasksel tasksel/first multiselect ssh-server
d-i pkgsel/upgrade select none
popularity-contest popularity-contest/participate boolean false
d-i grub-installer/only_debian boolean true
d-i grub-installer/bootdev string default
d-i finish-install/reboot_in_progress note
d-i preseed/late_command string wget -O /dev/null {done}
`);
    await shot('profile');
    await admin.submit(save);
    await task(mac, 'pxe-linux', 'Debian');
  });
  if (!prepared) return;

  await check('A computer without a task is noticed and goes on to its disk (UEFI)', async () => {
    await uefi.start({ tap: 'tap1', mac: stranger });
    const said = await boots(uefi, stranger, 'efi');
    await sleep(2000);
    await uefi.screen('stranger');
    await sleep(15000);
    await uefi.screen('stranger-later');
    must(status(stranger) === '', 'it has a task');
    uefi.stop();
    return said;
  });

  const booted = await check('An empty computer boots from the network and asks MatHub (BIOS)', async () => {
    await bios.start({ tap: 'tap0', mac, bios: true });
    const said = await boots(bios, mac, 'pcbios');
    must(status(mac) === installing, `the task: ${status(mac)}`);
    return said;
  });
  if (!booted) return;
  const installed = await check('Debian installs itself and says that it is done: the task is completed', async () => installs(bios, mac, 60 * 60));
  await bios.screen('bios-after');
  if (!installed) return;
  await check('The next start goes to the disk', async () => {
    const count = Number(device(mac)[4]);
    await until('the next question at MatHub', 300, () => Number(device(mac)[4]) > count);
    const start = Date.now();
    let pictures = 0;
    const lease = await until('Debian on the network', 300, async () => {
      if (Date.now() - start > pictures * 20_000 && pictures < 9) await bios.screen(`bios-disk-${++pictures}`);
      const line = fs.readFileSync('/tmp/dnsmasq.leases', 'utf8').split('\n').find(l => l.includes(mac));
      const address = line?.split(' ')[2];
      return address && await new Promise(done => net.connect({ host: address, port: 22, timeout: 3000 }).once('data', d => done(`${line} ${d.toString().trim()}`)).once('error', () => done('')).once('timeout', () => done('')));
    });
    await bios.screen('bios-end');
    must(status(mac) === completed, `the task: ${status(mac)}`);
    return lease;
  });
}

// ---- the result -----------------------------------------------------------------------------------------------------------------------------------------

await browser.close();
const failed = report(`Network boot: ${part}`, path.join(out, 'summary.md'));
for (const vm of machines) vm.stop();
process.exit(failed || !ready ? 1 : 0);
