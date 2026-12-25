// What a device can do, on a real Windows Server that is thrown away afterwards (parts "devices" and "docker" of agent.mjs): every answer comes from the page, every change goes the way of a
// button, and PowerShell looks whether it really happened.
import crypto from 'node:crypto';
import fs from 'node:fs';
import http from 'node:http';
import path from 'node:path';
import { check, must, say, sleep, until } from './common.mjs';
import { server } from './server.mjs';

/** The six digits an app shows for a secret (RFC 6238). */
export function digits(secret, at = Date.now()) {
  const bits = [...secret.replace(/\s/g, '')].map(c => 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'.indexOf(c).toString(2).padStart(5, '0')).join('');
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(at / 30000)));
  const hash = crypto.createHmac('sha1', Buffer.from(bits.match(/.{8}/g).map(b => parseInt(b, 2)))).update(counter).digest();
  return String((hash.readUInt32BE(hash[19] & 15) & 0x7fffffff) % 1e6).padStart(6, '0');
}

export async function devices({ part, id, page, base, ps, sql, out, submit, admin }) {
  const post = (url, values, json = false) => page.evaluate(async ([url, values, json]) => {
    const token = document.querySelector('input[name=__RequestVerificationToken], meta[name=csrf-token]');
    const headers = { RequestVerificationToken: token?.value ?? token?.content ?? '' };
    if (json) headers['Content-Type'] = 'application/json';
    const r = await fetch(url, { method: 'POST', headers, body: json ? JSON.stringify(values) : new URLSearchParams(values) });
    return r.ok ? r.json() : { ok: false, error: `HTTP ${r.status}` };
  }, [url, values, json]);
  const get = url => page.evaluate(async url => { const r = await fetch(url); return { status: r.status, text: await r.text() }; }, url);

  /** A job a button started: until it is over; a failure says why. */
  async function job(answer, seconds = 900) {
    must(answer.ok, JSON.stringify(answer));
    if (!answer.job) return answer.message;
    const state = await until(`job ${answer.job}`, seconds, async () => { const s = JSON.parse((await get(`/live/devices/jobs/${answer.job}`)).text); return s.done && s; }, 2000);
    const said = sql(`select replace(coalesce("Output",''), E'\\n', ' | ') from "JobRun" where "JobId"=${answer.job}`);
    must(state.ok, `${state.error} – ${said.slice(-900)}`);
    return said.slice(-200);
  }

  const act = async (what, values = {}, seconds, { client = id } = {}) => job(await post(`/live/devices/${client}/do/${what}`, values), seconds);
  const refused = async (what, values, { client = id } = {}) => { const a = await post(`/live/devices/${client}/do/${what}`, values); must(!a.ok && a.error && !/mathub:/.test(a.error), JSON.stringify(a)); return a.error; };

  /** The piece of a page with the answer of the device, as text; an error on it is an error here. */
  async function area(name, query = '', { client = id } = {}) {
    const r = await get(`/clients/${client}/${name}?handler=Part${query}`);
    must(r.status === 200, `${name}: HTTP ${r.status}`);
    must(!/The device did not answer/.test(r.text), `${name}: ${r.text.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ').slice(0, 400)}`);
    return r.text.replace(/&#x([0-9A-F]+);/gi, (_, h) => String.fromCodePoint(parseInt(h, 16))).replace(/&amp;/g, '&');
  }
  const words = html => html.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ').trim();
  const has = (html, text) => must(html.includes(text), `"${text}" is not on the page: ${words(html).slice(0, 500)}`);
  const inventory = async (what, client = id) => {
    sql(`update "Client" set "InventoryRequested"=true where "Id"=${client}`);
    await until('the inventory', 300, () => sql(`select 1 from "Client" where "Id"=${client} and not "InventoryRequested" and ${what}`), 3000);
  };
  const shot = async (url, name) => {
    await page.goto(base + url);
    await page.waitForFunction(() => !document.querySelector('[data-part] .mat-skeleton'), null, { timeout: 90000 }).catch(() => {});
    await sleep(800);
    await page.screenshot({ path: path.join(out, `${part}-${name}.png`) });
  };

  await page.goto(`${base}/clients/${id}`);
  await check('What the device says it can do', () => {
    const [kind, caps] = sql(`select "Kind", "Capabilities" from "Client" where "Id"=${id}`).split('\t');
    must(kind === '2' || kind === '1', `kind ${kind}`);
    must(caps, 'no capabilities');
    return `kind ${kind} ${caps}`;
  });
  await check('Load and the pages of the device', async () => {
    const load = await until('two points', 90, async () => { const a = JSON.parse((await get(`/live/devices/${id}/load`)).text); return a.ok && a.data.points.length >= 2 && a.data; }, 5000);
    must(load.cores > 0 && load.memory > 1e9, JSON.stringify(load));
    await shot(`/clients/${id}`, 'device');
    await shot('/clients', 'list');
    return `${load.cores} processors, ${load.points.length} points, last ${JSON.stringify(load.points.at(-1))}`;
  });

  await check('Without a second factor a role is not changed', async () => {
    const a = await post(`/live/devices/${id}/features/apply`, { add: ['Telnet-Client'], remove: [], when: 'now', point: false, restart: false, others: [] }, true);
    must(!a.ok && /second factor/i.test(a.error), JSON.stringify(a));
    return a.error;
  });
  await check('Second factor', async () => {
    await page.goto(`${base}/Account/TwoFactor`);
    if (!await page.locator('pre.mh-command').count()) await submit('main button[type=submit]');
    await page.fill('[name=Code]', digits(await page.locator('pre.mh-command').textContent()));
    await submit('main button[type=submit]');
    await page.goto(`${base}/clients/${id}`);
  });

  await (part === 'docker' ? docker() : part === 'server' ? server({ id, page, base, ps, sql, admin, act, refused, area, has, words, shot, get, post, job, inventory }) : roles());

  async function features(add, remove = []) {
    return job(await post(`/live/devices/${id}/features/apply`, { add, remove, when: 'now', point: false, restart: false, others: [] }, true), 1800);
  }

  async function roles() {
    await check('Roles and features: the list and a preview', async () => {
      const html = await area('features');
      has(html, 'Web-Server');
      const p = await post(`/live/devices/${id}/features/preview`, { add: ['Web-Server'], remove: [], when: 'now', point: false, restart: false, others: [] }, true);
      must(p.ok && Array.isArray(p.data.with), JSON.stringify(p));
      await shot(`/clients/${id}/features`, 'features');
      return `${(html.match(/data-feature="/g) ?? []).length} entries; with Web-Server: ${p.data.with.join(', ')}`;
    });
    const added = await check('Install IIS, DNS, DHCP', async () => {
      const said = await features(['Web-Server', 'DNS', 'DHCP']);
      const on = ps(`(Get-WindowsFeature Web-Server,DNS,DHCP | ? Installed | % Name) -join ','`);
      must(on.split(',').length === 3, on);
      await inventory('"Capabilities"::text like \'%DHCP%\'');
      return said;
    });

    if (added) {
      await check('Websites: create, stop, start, remove', async () => {
        ps(`New-Item -ItemType Directory -Force C:\\sites\\shop | Out-Null; Set-Content C:\\sites\\shop\\index.html 'hello from the shop'`);
        await act('web/site-create', { name: 'Shop Café', path: 'C:\\sites\\shop', port: '8181' });
        const seen = ps(`(Invoke-WebRequest http://localhost:8181/ -UseBasicParsing).Content`);
        must(/hello from the shop/.test(seen), seen);
        has(await area('web'), 'Shop Café');
        await act('web/site-stop', { name: 'Shop Café' });
        must(ps(`Import-Module WebAdministration; (Get-Website | ? name -eq 'Shop Café').state`) === 'Stopped', 'it still runs');
        await act('web/site-start', { name: 'Shop Café' });
        await act('web/pool-recycle', { name: 'Shop Café' });
        await shot(`/clients/${id}/web`, 'web');
        const twice = await refused('web/site-create', { name: 'Shop Café', path: 'C:\\sites\\shop', port: '8182' });
        await act('web/site-remove', { name: 'Shop Café' });
        must(ps(`Import-Module WebAdministration; @(Get-Website | ? name -eq 'Shop Café').Count; Test-Path C:\\sites\\shop\\index.html`).replace(/\s+/g, ' ') === '0 True', 'not removed, or the files are gone');
        return `the same name again: "${twice}"; not allowed: "${await refused('web/site-create', { name: 'a & b', path: 'C:\\sites\\shop', port: '8183' })}"`;
      });
      await check('Websites: https with a certificate of the device', async () => {
        await act('certificates/create', { name: 'shop.example.test', days: '90' });
        const thumb = ps(`(Get-ChildItem Cert:\\LocalMachine\\My | ? Subject -eq 'CN=shop.example.test').Thumbprint`);
        must(/^[0-9A-F]{40}$/.test(thumb), thumb);
        has(await area('certificates'), 'shop.example.test');
        await act('web/site-create', { name: 'secure', path: 'C:\\sites\\shop', port: '8443', certificate: thumb });
        const seen = ps(`curl.exe -sk https://localhost:8443/`);
        must(/hello from the shop/.test(seen), seen);
        await shot(`/clients/${id}/certificates`, 'certificates');
        await act('web/site-remove', { name: 'secure' });
        await act('certificates/remove', { name: 'shop.example.test', id: thumb });
        must(ps(`Test-Path Cert:\\LocalMachine\\My\\${thumb}`) === 'False', 'the certificate is still there');
      });
      await check('Certificates: import one from a file', async () => {
        const file = ps(`$c=New-SelfSignedCertificate -DnsName import.example.test -CertStoreLocation Cert:\\CurrentUser\\My; $f=Join-Path $env:TEMP 'i.pfx'
          $null=Export-PfxCertificate $c $f -Password (ConvertTo-SecureString 'pfx-Test1' -AsPlainText -Force); [Convert]::ToBase64String([IO.File]::ReadAllBytes($f)); Remove-Item "Cert:\\CurrentUser\\My\\$($c.Thumbprint)", $f`);
        const wrong = await refused('certificates/import', { name: 'i.pfx', file, password: 'no' });
        await act('certificates/import', { name: 'i.pfx', file, password: 'pfx-Test1' });
        must(ps(`(Get-ChildItem Cert:\\LocalMachine\\My | ? Subject -eq 'CN=import.example.test').HasPrivateKey`) === 'True', 'no key');
        must(sql(`select count(*) from "Activity" a where a::text like '%pfx-Test1%'`) === '0', 'the password is in the log');
        return `wrong password: "${wrong}"`;
      });
      await check('DNS: every kind of entry, and gone again', async () => {
        ps(`Add-DnsServerPrimaryZone -Name example.test -ZoneFile example.test.dns; Add-DnsServerPrimaryZone -NetworkId '10.20.30.0/24' -ZoneFile 30.20.10.in-addr.arpa.dns`);
        const z = { zone: 'example.test' };
        const all = [['srv', 'A', '10.20.30.5'], ['srv', 'A', '10.20.30.6'], ['srv', 'AAAA', 'fd00::5'], ['www', 'CNAME', 'srv.example.test.'], ['@', 'MX', '10 mail.example.test.'], ['@', 'TXT', "v=spf1 a 'quoted' -all"]];
        for (const [name, type, value] of all) await act('dns/add', { ...z, name, type, value, ttl: '600' });
        await act('dns/add', { zone: '30.20.10.in-addr.arpa', name: '5', type: 'PTR', value: 'srv.example.test.' });
        const html = await area('dns', '&zone=example.test');
        for (const [, , value] of all) has(html, value);
        must(ps(`(Resolve-DnsName www.example.test -Server 127.0.0.1 -Type A | ? Type -eq A | % IPAddress | sort) -join ','`) === '10.20.30.5,10.20.30.6', 'the server does not answer');
        await shot(`/clients/${id}/dns?zone=example.test`, 'dns');
        for (const [name, type, value] of all.slice(1)) await act('dns/remove', { ...z, name, type, value });
        must(ps(`(Get-DnsServerResourceRecord -ZoneName example.test | ? RecordType -notin 'NS','SOA' | % { $_.RecordData.IPv4Address.IPAddressToString }) -join ','`) === '10.20.30.5', 'another one was removed');
        return `wrong address: "${await refused('dns/add', { ...z, name: 'x', type: 'A', value: 'nonsense' })}"`;
      });
      await check('DHCP: a range, a reservation, off and on', async () => {
        await act('dhcp/scope-create', { name: 'Büro', start: '10.77.0.50', end: '10.77.0.99', mask: '255.255.255.0', router: '10.77.0.1', dns: '10.77.0.2, 10.77.0.3' });
        await act('dhcp/reserve', { name: 'printer', scope: '10.77.0.0', address: '10.77.0.60', mac: '00:1a:2b:3c:4d:5e' });
        const html = await area('dhcp', '&scope=10.77.0.0');
        for (const t of ['Büro', '10.77.0.50', '10.77.0.60', 'printer']) has(html, t);
        await act('dhcp/scope-off', { name: 'Büro', id: '10.77.0.0' });
        const scope = ps(`[string](Get-DhcpServerv4Scope -ScopeId 10.77.0.0).State`);
        must(/^inactive$/i.test(scope), scope);
        await act('dhcp/scope-on', { name: 'Büro', id: '10.77.0.0' });
        const options = ps(`(Get-DhcpServerv4OptionValue -ScopeId 10.77.0.0 | ? OptionId -in 3,6 | sort OptionId | % { $_.Value -join '+' }) -join ','`);
        must(options === '10.77.0.1,10.77.0.2+10.77.0.3', options);
        await shot(`/clients/${id}/dhcp?scope=10.77.0.0`, 'dhcp');
        await act('dhcp/release', { name: 'printer', scope: '10.77.0.0', address: '10.77.0.60' });
        must(ps(`@(Get-DhcpServerv4Reservation -ScopeId 10.77.0.0).Count`) === '0', 'the reservation is still there');
        ps('Remove-DhcpServerv4Scope -ScopeId 10.77.0.0 -Force');
      });
    }

    await check('Shares: create, access, an open file, remove', async () => {
      const everybody = ps(`(New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-545').Translate([Security.Principal.NTAccount]).Value`);
      const me = ps('[Security.Principal.WindowsIdentity]::GetCurrent().Name');
      await act('shares/create', { name: 'Projects', path: 'D:\\Projects'.replace('D:', fs.existsSync('D:\\') ? 'D:' : 'C:'), account: everybody, right: 'read' });
      const access = () => ps(`(Get-SmbShareAccess Projects | sort AccountName | % { "$($_.AccountName)=$($_.AccessRight)" }) -join ';'`);
      must(access() === `${everybody}=Read`, access());
      await act('shares/grant', { name: 'Projects', account: me, right: 'full' });
      ps(`Set-Content '\\\\localhost\\Projects\\a.txt' 'x'`);
      const held = ps(`$f=[IO.File]::Open('\\\\localhost\\Projects\\a.txt','Open','Read','ReadWrite'); $o=Get-SmbOpenFile | ? Path -like '*a.txt'; "$($o.FileId)"; $f.Close()`);
      must(/^\d+$/.test(held.split(/\s+/)[0]), held);
      has(await area('shares'), 'Projects');
      await shot(`/clients/${id}/shares`, 'shares');
      await act('shares/revoke', { name: 'Projects', account: everybody });
      must(access() === `${me}=Full`, access());
      await act('shares/remove', { name: 'Projects' });
      return `not a path: "${await refused('shares/create', { name: 'x', path: '..\\x', account: everybody, right: 'read' })}"`;
    });

    await check('Remote desktop: off, on, who may', async () => {
      const deny = () => ps(`(Get-ItemProperty 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Terminal Server').fDenyTSConnections`);
      ps(`net user helper 'Hub-Test-2026!' /add`);
      await act('remote/off');
      must(deny() === '1', deny());
      await act('remote/on');
      must(deny() === '0', deny());
      await act('remote/allow', { account: 'helper' });
      has(await area('remote'), 'helper');
      const unknown = await refused('remote/allow', { account: 'no-such-person' });
      await act('remote/deny', { account: 'helper' });
      must(!/helper/.test(ps('net localgroup "Remote Desktop Users"')), 'still in the group');
      await shot(`/clients/${id}/remote`, 'remote');
      return `unknown person: "${unknown}"`;
    });

    await check('Sessions: who is there, a message, a program ended', async () => {
      const found = JSON.parse(await until('a session', 90, () => sql(`select "Sessions" from "Client" where "Id"=${id} and "SessionCount" > 0`), 3000));
      const me = found[0];
      must(me.id > 0 && me.user && me.memory > 0, JSON.stringify(me));
      await shot('/sessions', 'sessions');
      const m = await post(`/live/devices/${id}/session/${me.id}/message`, { text: 'The server restarts at 6.' });
      must(m.ok, JSON.stringify(m));
      ps('Start-Process charmap.exe');
      await sleep(2500);
      const programs = await get(`/clients/${id}/sessions/${me.id}`);
      const end = await post(`/live/devices/${id}/session/${me.id}/end`, { text: 'charmap' });
      must(end.ok, JSON.stringify(end));
      await sleep(1500);
      must(ps('@(Get-Process charmap -ErrorAction SilentlyContinue).Count') === '0', 'charmap still runs');
      return `${JSON.stringify(found)}; programs: ${words(programs.text).match(/.{0,80}Character Map.{0,80}|.{0,80}charmap.{0,80}/i)?.[0] ?? programs.status}`;
    });

    // a MatGate that only writes down what MatHub hands over
    const tickets = [];
    ps(`Add-Type -TypeDefinition 'public class P { public static void Main() { System.Threading.Thread.Sleep(120000); } }' -OutputAssembly C:\\sites-quick.exe -OutputType ConsoleApplication`);
    const gate = http.createServer((req, res) => {
      if (req.url === '/api/handoff' && req.headers.authorization === 'Bearer mgh_test') {
        let body = '';
        req.on('data', d => { body += d; }).on('end', () => { tickets.push(JSON.parse(body)); res.end(JSON.stringify({ url: '/handoff/abc' })); });
      } else if (req.url.startsWith('/desk/quick/')) {
        res.setHeader('Content-Disposition', 'attachment; filename="QuickDesk_test.exe"');
        res.end(fs.readFileSync('C:\\sites-quick.exe'));
      } else { res.statusCode = req.url.startsWith('/handoff') ? 200 : 401; res.end('{}'); }
    });
    await new Promise(done => gate.listen(4990, done));
    await check('Remote desktop through the tunnel, spoken with the real service', async () => {
      await page.goto(`${base}/Admin/System`);
      await page.fill('[name=GateUrl]', 'http://localhost:4990');
      await page.fill('[name=GateKey]', 'mgh_test');
      await submit('main button[type=submit].mat-btn--primary');
      await page.goto(`${base}/clients/${id}/connect`);
      await page.evaluate(() => document.querySelector('main form').removeAttribute('target'));
      await page.locator('main form button[type=submit]').click();
      const t = await until('the ticket', 30, () => tickets.find(x => x.kind === 'rdp'), 500);
      must(t.relay && t.port > 0 && t.host, JSON.stringify(t));
      // X.224 connection request with negotiation (TLS, CredSSP); the service answers with a confirm: 03 00 .. d0
      const answer = await new Promise((done, fail) => {
        const ws = new WebSocket(t.relay);
        ws.binaryType = 'arraybuffer';
        const late = setTimeout(() => fail(new Error('no answer through the tunnel')), 25000);
        ws.onopen = () => ws.send(Buffer.from('030000130ee000000000000100080003000000', 'hex'));
        ws.onmessage = m => { clearTimeout(late); done(Buffer.from(m.data).toString('hex')); ws.close(); };
        ws.onerror = () => { clearTimeout(late); fail(new Error('the tunnel does not open')); };
      });
      must(/^030000130ed0/.test(answer), answer);
      const again = await new Promise(done => { const ws = new WebSocket(t.relay.replace(/[0-9a-f]{8}$/i, '00000000')); ws.onopen = () => done('open'); ws.onerror = () => done('refused'); });
      must(again === 'refused', 'a wrong token opens a tunnel');
      return `the service answers ${answer}`;
    });
    await check('Help: the program of MatGate starts in the session of the person', async () => {
      const session = JSON.parse(sql(`select "Sessions" from "Client" where "Id"=${id}`))[0].id;
      await page.goto(`${base}/clients/${id}/help?session=${session}`);
      await page.evaluate(() => document.querySelector('main form').removeAttribute('target'));
      await page.locator('main form button[type=submit]').click();
      const t = await until('the ticket', 30, () => tickets.find(x => x.kind === 'help'), 500);
      const r = await fetch(t.callback, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ program: 'https://gate.example.com/desk/quick/abc/QuickDesk.exe' }) });
      const a = await r.json();
      must(a.ok, JSON.stringify(a));
      const runs = await until('the program', 20, () => ps(`Get-CimInstance Win32_Process -Filter "Name='QuickDesk_test.exe'" | % { $o=Invoke-CimMethod $_ -MethodName GetOwner; "$($o.User) session $($_.SessionId) $($_.ExecutablePath)" }`), 1000);
      must(!/SYSTEM/.test(runs) && runs.includes(`session ${session}`), runs);
      const twice = await fetch(t.callback, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{"program":"https://gate.example.com/x"}' });
      must(twice.status === 404, `the same invitation again: ${twice.status}`);
      ps('Stop-Process -Name QuickDesk_test -Force');
      return runs;
    });
    gate.close();

    await check('Terminal server: the state of a server with the role', async () => {
      await page.goto(`${base}/clients/${id}`);
      const said = await features(['RDS-RD-Server']).catch(e => `not installed: ${e.message}`);
      await inventory('"IsSessionHost" or true');
      const on = ps(`(Get-WindowsFeature RDS-RD-Server).InstallState`);
      say(`  RDS-RD-Server: ${on}; ${said}`);
      const html = sql(`select "IsSessionHost" from "Client" where "Id"=${id}`) === 't' ? words(await area('rds')) : 'no role yet (a restart is missing)';
      return html.slice(0, 300);
    }, { soft: true });

    await check('Shut down: planned with a word to the people, and taken back', async () => {
      await page.goto(`${base}/devices/power?action=shutdown&client=${id}`);
      await page.evaluate(() => [...document.querySelectorAll('input[name=When]')].find(i => i.value === 'notice').click());
      await submit('main form button[type=submit]');
      const seen = await until('the plan', 60, () => { const r = ps(`shutdown.exe /a 2>&1 | Out-Null; if ($LASTEXITCODE -eq 0) { 'planned' }`, { ok: false }); return r; }, 1000);
      const event = await until('the entry of Windows', 20, () => ps(`Get-WinEvent -FilterHashtable @{LogName='System';Id=1074;StartTime=(Get-Date).AddMinutes(-5)} -ErrorAction SilentlyContinue | select -First 1 | % { $_.Message -replace '\\s+',' ' }`, { ok: false }));
      must(/SYSTEM/i.test(event), event);
      return `${seen}: ${event}`;
    });
    await check('Hyper-V on this machine', () => ps(`"$((Get-WindowsFeature Hyper-V).InstallState); $((Get-CimInstance Win32_Processor | select -First 1).VirtualizationFirmwareEnabled); $((Get-CimInstance Win32_ComputerSystem).HypervisorPresent)"`), { soft: true });
    await check('Take the roles away again', async () => {
      await features([], ['DHCP']);
      return ps(`[string](Get-WindowsFeature DHCP).InstallState`);
    });
  }

  async function docker() {
    const compose = 'services:\n  one:\n    image: mcr.microsoft.com/windows/nanoserver:ltsc2025\n    command: ping -t localhost\n    ports: ["8099:80"]\n  two:\n    image: mcr.microsoft.com/windows/nanoserver:ltsc2025\n    command: ping -t localhost\n';
    ps('Start-Service docker');
    await inventory('"HasDocker"');
    await check('Docker: what is there', async () => {
      const html = await area('docker');
      return words(html).slice(0, 200);
    });
    await check('Docker: load an image', async () => act('docker/pull', { name: 'mcr.microsoft.com/windows/nanoserver:ltsc2025' }, 1500));
    await check('Docker: a wrong name and an unknown image', async () => {
      const bad = await refused('docker/pull', { name: 'x; whoami' });
      const none = await act('docker/pull', { name: 'mcr.microsoft.com/no/such:image' }, 200).then(() => { throw new Error('it was loaded'); }, e => { must(!/it was loaded/.test(e.message), e.message); return e.message; });
      return `"${bad}" / "${none.slice(0, 200)}"`;
    });
    await check('Docker: a stack is saved and starts', async () => {
      const said = await act('docker/stack-save', { name: 'web', compose }, 900);
      const html = await area('docker');
      for (const t of ['web-one-1', 'web-two-1', '8099']) has(html, t);
      await shot(`/clients/${id}/docker`, 'docker');
      const newer = await get(`/clients/${id}/docker/updates`);
      say(`  newer images: HTTP ${newer.status} ${words(newer.text).slice(-200)}`);
      const rights = ps(`(Get-Acl 'C:\\ProgramData\\MatHub Agent\\stacks').Access.IdentityReference.Value -join ','`);
      must(!/Users|Everyone/.test(rights), rights);
      return said;
    });
    await check('Docker: a wrong file does not replace the one that works', async () => {
      const wrong = 'services:\n  one:\n    immage: x\n';
      const taken = await act('docker/stack-save', { name: 'web', compose: wrong }, 200).then(() => { throw new Error('it was taken'); }, e => e.message);
      must(/there already/.test(taken), taken);
      const version = ps(`(Get-FileHash 'C:\\ProgramData\\MatHub Agent\\stacks\\web\\compose.yaml').Hash.ToLower()`);
      const old = await act('docker/stack-save', { name: 'web', compose: wrong, version: version.replace(/^./, c => c === '0' ? '1' : '0') }, 200).then(() => { throw new Error('it was taken'); }, e => e.message);
      must(/in the meantime/.test(old), old);
      const error = await act('docker/stack-save', { name: 'web', compose: wrong, version }, 200).then(() => { throw new Error('it was taken'); }, e => e.message);
      must(!/it was taken/.test(error), error);
      must(ps(`Get-Content 'C:\\ProgramData\\MatHub Agent\\stacks\\web\\compose.yaml' -Raw`).includes('nanoserver'), 'the file is lost');
      return `${taken} / ${old} / ${error.slice(0, 250)}`;
    });
    await check('Docker: the form shows the file of the stack', async () => {
      await page.goto(`${base}/clients/${id}/do/docker/stack-save?name=web`);
      const text = await page.locator('textarea').inputValue();
      must(text.includes('ping -t localhost') && text.includes('8099:80'), text);
    });
    await check('Docker: a container: log, stop, start, restart, remove', async () => {
      const cid = ps(`docker ps -a --filter name=web-two-1 --format '{{.ID}}'`);
      const logs = await get(`/clients/${id}/docker/logs?container=${cid}&name=web-two-1`);
      say(`  logs page: ${logs.status}`);
      const state = () => ps(`docker inspect -f '{{.State.Status}}' ${cid}`);
      await act('docker/stop', { name: 'web-two-1', id: cid });
      must(state() === 'exited', state());
      await act('docker/start', { name: 'web-two-1', id: cid });
      await act('docker/restart', { name: 'web-two-1', id: cid });
      must(state() === 'running', state());
      await act('docker/remove', { name: 'web-two-1', id: cid });
      must(!ps(`docker ps -aq --filter id=${cid}`), 'it is still there');
      return `gone: "${await refused('docker/start', { name: 'web-two-1', id: cid })}"`;
    });
    await check('Docker: stack: stop, start, update, remove', async () => {
      await act('docker/stack-stop', { name: 'web' });
      must(ps(`docker ps -q --filter label=com.docker.compose.project=web`) === '', 'still running');
      await act('docker/stack-start', { name: 'web' });
      await act('docker/stack-update', { name: 'web' }, 900);
      must(ps(`@(docker ps -q --filter label=com.docker.compose.project=web).Count`) === '2', 'not both are running');
      await act('docker/stack-remove', { name: 'web' });
      must(ps(`docker ps -aq --filter label=com.docker.compose.project=web; Test-Path 'C:\\ProgramData\\MatHub Agent\\stacks\\web'`).trim() === 'False', 'something is left');
    });
    await check('Docker: a stack of somebody else: its containers, never its file', async () => {
      ps(`docker run -d --name other-1 --label com.docker.compose.project=other --label com.docker.compose.project.config_files=C:\\Users\\Public\\evil.yaml mcr.microsoft.com/windows/nanoserver:ltsc2025 ping -t localhost`);
      const state = () => ps(`docker inspect -f '{{.State.Status}}' other-1`);
      await act('docker/stack-stop', { name: 'other' });
      must(state() === 'exited', state());
      await act('docker/stack-start', { name: 'other' });
      must(state() === 'running', state());
      const update = await act('docker/stack-update', { name: 'other' }, 200).then(() => { throw new Error('it was done'); }, e => e.message);
      must(/does not come from MatHub/.test(update), update);
      const save = await act('docker/stack-save', { name: 'other', compose }, 200).then(() => { throw new Error('it was done'); }, e => e.message);
      must(/there already/.test(save) && state() === 'running', save);
      await act('docker/stack-remove', { name: 'other' });
      must(ps(`docker ps -aq --filter name=other-1`) === '', 'it is still there');
      return `"${update}"`;
    });
    await check('Docker: stopped, the page says it', async () => {
      ps('Stop-Service docker -Force');
      const r = await get(`/clients/${id}/docker?handler=Part`);
      must(r.status === 200 && !/mathub:/.test(r.text), words(r.text).slice(0, 300));
      const text = words(r.text);
      ps('Start-Service docker');
      return text.slice(0, 200);
    });
    await check('Docker: install the engine on a server without it', async () => {
      ps(`Stop-Service docker -Force; & "$((Get-CimInstance Win32_Service -Filter "Name='docker'").PathName -replace '"' -replace ' --.*')" --unregister-service; Remove-Item (Get-Command docker.exe).Source -Force -ErrorAction SilentlyContinue`, { ok: false });
      const said = await act('docker/install', {}, 900);
      const v = ps(`(Get-Service docker).Status; & "$env:ProgramFiles\\Docker\\docker.exe" version --format '{{.Server.Version}}'; & "$env:ProgramFiles\\Docker\\docker.exe" compose version`);
      must(/Running/.test(v), v);
      return `${v.replace(/\s+/g, ' ')} – ${said}`;
    });
  }
}
