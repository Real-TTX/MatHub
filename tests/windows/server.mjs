// A second device: a Windows Server 2025 (evaluation version of Microsoft, loaded per run, never kept) as a virtual machine in the Hyper-V of the runner, with an agent of its own (part "server" of agent.mjs).
// It can do what the runner cannot: restart, become a terminal server and a domain controller, be shut down and started again – all of it through the pages of MatHub.
import fs from 'node:fs';
import path from 'node:path';
import { check, must, say, sleep, until } from './common.mjs';

const ISO = 'https://go.microsoft.com/fwlink/?linkid=2293312&clcid=0x409&culture=en-us&country=us';
const PASSWORD = 'Hub-Test-2026!'; // of this throwaway machine only
const FOLDER = 'C:\\hub-vm';

const answer = `<?xml version="1.0" encoding="utf-8"?>
<unattend xmlns="urn:schemas-microsoft-com:unattend" xmlns:wcm="http://schemas.microsoft.com/WMIConfig/2002/State">
  <settings pass="specialize"><component name="Microsoft-Windows-Shell-Setup" processorArchitecture="amd64" publicKeyToken="31bf3856ad364e35" language="neutral" versionScope="nonSxS">
    <ComputerName>SRV-TEST</ComputerName></component></settings>
  <settings pass="oobeSystem">
    <component name="Microsoft-Windows-International-Core" processorArchitecture="amd64" publicKeyToken="31bf3856ad364e35" language="neutral" versionScope="nonSxS">
      <InputLocale>en-US</InputLocale><SystemLocale>en-US</SystemLocale><UILanguage>en-US</UILanguage><UserLocale>en-US</UserLocale></component>
    <component name="Microsoft-Windows-Shell-Setup" processorArchitecture="amd64" publicKeyToken="31bf3856ad364e35" language="neutral" versionScope="nonSxS">
      <OOBE><HideEULAPage>true</HideEULAPage><ProtectYourPC>3</ProtectYourPC></OOBE>
      <UserAccounts><AdministratorPassword><Value>${PASSWORD}</Value><PlainText>true</PlainText></AdministratorPassword></UserAccounts></component></settings>
</unattend>`;

export async function server({ id, page, base, ps, sql, admin, act, refused, area, has, words, shot, get, post, job, inventory }) {
  let account = 'Administrator';
  /** PowerShell inside the machine, as its administrator (PowerShell Direct: needs no network). */
  const inside = (script, options) => ps(`$ErrorActionPreference='Stop'
    $c=New-Object pscredential '${account}',(ConvertTo-SecureString '${PASSWORD}' -AsPlainText -Force)
    Invoke-Command -VMName SRV-TEST -Credential $c -ScriptBlock { $ProgressPreference='SilentlyContinue'; ${script} } | Out-String -Width 400`, options).trim();
  const up = (what, seconds, script = '"yes"') => until(what, seconds, () => inside(script, { ok: false }), 5000);
  const hostTool = async (what, values, seconds) => act(what, values, seconds);
  const machine = name => ps(`(Get-VM -Name '${name}').Id.Guid`);
  const state = name => ps(`[string](Get-VM -Name '${name}').State`);

  await inventory('"HasHyperV"');
  await check('Hyper-V: a new machine, its screen and keys', async () => {
    await hostTool('hyperv/create', { name: 'Probe & Co', processors: '1', memory: '1', disk: '5' }, 600);
    const vm = machine('Probe & Co');
    const v = { name: 'Probe & Co', id: vm };
    must(state('Probe & Co') === 'Running', state('Probe & Co'));
    has(await area('hyperv'), 'Probe & Co');
    const picture = await until('a picture', 60, async () => { const r = JSON.parse((await get(`/live/devices/${id}/hyperv/${vm}/screen`)).text); return r.ok && r.data.image?.length > 500 && r.data; }, 3000);
    fs.writeFileSync(path.join(process.env.MATHUB_OUT, 'server-probe.png'), Buffer.from(picture.image, 'base64'));
    await act('hyperv/key', { ...v, code: '13' });
    await act('hyperv/secure', v);
    await refused('hyperv/remove', v);
    await act('hyperv/checkpoint', { ...v, label: 'before' });
    const point = ps(`(Get-VMSnapshot -VMName 'Probe & Co').Id.Guid`);
    has(await area('hyperv'), 'before');
    await act('hyperv/revert', { name: 'before', id: point });
    await act('hyperv/checkpoint-remove', { name: 'before', id: point });
    if (state('Probe & Co') !== 'Running') await act('hyperv/start', v);
    await act('hyperv/save', v);
    must(state('Probe & Co') === 'Saved', state('Probe & Co'));
    await act('hyperv/start', v);
    await act('hyperv/off', v);
    await act('hyperv/remove', v);
    must(ps(`@(Get-VM -Name 'Probe*').Count; @(Get-ChildItem (Get-VMHost).VirtualHardDiskPath -Filter 'Probe*').Count`).replace(/\s+/g, ' ') === '0 1', 'the machine is still there, or its disk is gone');
    return `${picture.width} x ${picture.height}`;
  });

  const ready = await check('A Windows Server as a machine', async () => {
    fs.mkdirSync(FOLDER, { recursive: true });
    fs.writeFileSync(`${FOLDER}\\unattend.xml`, answer);
    say(`  ${ps(`(Get-PSDrive C).Free / 1GB`)} GB free`);
    ps(`curl.exe -fsSL --retry 5 -o ${FOLDER}\\server.iso '${ISO}'; if ($LASTEXITCODE) { throw 'the ISO did not load' }`);
    say('  the ISO is here');
    say(`  ${ps(`$ErrorActionPreference='Stop'
      $iso=(Mount-DiskImage ${FOLDER}\\server.iso -PassThru | Get-Volume).DriveLetter
      $image=Get-WindowsImage -ImagePath "$($iso):\\sources\\install.wim" | ? ImageName -like '*Standard*Desktop*' | select -First 1
      $disk=New-VHD ${FOLDER}\\srv.vhdx -Dynamic -SizeBytes 50GB | Mount-VHD -Passthru | Get-Disk
      # a machine that starts the old way: bcdboot of the runner wants files for UEFI that the ISO does not have
      Initialize-Disk $disk.Number -PartitionStyle MBR
      $win=New-Partition -DiskNumber $disk.Number -UseMaximumSize -IsActive -DriveLetter W; $null=Format-Volume -Partition $win -FileSystem NTFS -Confirm:$false
      $null=Expand-WindowsImage -ImagePath "$($iso):\\sources\\install.wim" -Index $image.ImageIndex -ApplyPath "W:\\"
      $null=New-Item -ItemType Directory -Force "W:\\Windows\\Panther"; Copy-Item ${FOLDER}\\unattend.xml "W:\\Windows\\Panther\\unattend.xml"
      $ErrorActionPreference='Continue'; $said=& bcdboot.exe W:\\Windows /s W: /f BIOS /v 2>&1 | Out-String; $code=$LASTEXITCODE; $ErrorActionPreference='Stop'
      if ($code) { throw "bcdboot $code $($said.Substring([Math]::Max(0,$said.Length-600)))" }
      Dismount-VHD ${FOLDER}\\srv.vhdx; $null=Dismount-DiskImage ${FOLDER}\\server.iso; Remove-Item ${FOLDER}\\server.iso
      $null=New-VMSwitch -Name hub -SwitchType Internal; Start-Sleep 3; $null=New-NetIPAddress -InterfaceAlias 'vEthernet (hub)' -IPAddress 10.66.0.1 -PrefixLength 24
      $null=New-NetFirewallRule -DisplayName hub -Direction Inbound -LocalPort 4918 -Protocol TCP -Action Allow
      $null=netsh interface portproxy add v4tov4 listenaddress=0.0.0.0 listenport=4918 connectaddress=127.0.0.1 connectport=4917; Restart-Service iphlpsvc -Force -ErrorAction SilentlyContinue
      $null=New-VM -Name SRV-TEST -Generation 1 -MemoryStartupBytes 5GB -VHDPath ${FOLDER}\\srv.vhdx -SwitchName hub
      Set-VM -Name SRV-TEST -ProcessorCount 4 -StaticMemory -AutomaticCheckpointsEnabled $false
      $image.ImageName`)}`);
    const v = { name: 'SRV-TEST', id: machine('SRV-TEST') };
    await act('hyperv/start', v);
    await up('Windows in the machine', 1200);
    // the address of MatHub is the one of the runner there too
    const said = inside(`$null=New-NetIPAddress -InterfaceAlias (Get-NetAdapter | select -First 1).Name -IPAddress 10.66.0.2 -PrefixLength 24
      $null=netsh interface portproxy add v4tov4 listenaddress=127.0.0.1 listenport=4917 connectaddress=10.66.0.1 connectport=4918; Set-Service iphlpsvc -StartupType Automatic; Restart-Service iphlpsvc -Force -ErrorAction SilentlyContinue
      "$((Get-CimInstance Win32_OperatingSystem).Caption) on $env:COMPUTERNAME"`);
    try {
      await up('MatHub, seen from the machine', 120, `(Invoke-WebRequest 'http://localhost:4917/agent/install.ps1' -UseBasicParsing -TimeoutSec 10).StatusCode`);
    } catch (e) {
      // a run takes a quarter of an hour: say at once which piece of the way is missing
      const quiet = { ok: false };
      say(`  host: ${ps(`netsh interface portproxy show all; Get-NetTCPConnection -State Listen -LocalPort 4917,4918 | ft LocalAddress,LocalPort,OwningProcess; Get-NetIPAddress -AddressFamily IPv4 | ft InterfaceAlias,IPAddress,AddressState; Get-NetFirewallProfile | ft Name,Enabled,DefaultInboundAction,AllowInboundRules; try { (Invoke-WebRequest 'http://10.66.0.1:4918/agent/install.ps1' -UseBasicParsing -TimeoutSec 10).StatusCode } catch { "$_" }`, quiet)}`);
      say(`  machine: ${inside(`netsh interface portproxy show all; Get-NetAdapter | ft Name,Status; Get-NetIPAddress -AddressFamily IPv4 | ft InterfaceAlias,IPAddress,AddressState; Get-Service iphlpsvc | ft Name,Status; ping -n 2 10.66.0.1; (Test-NetConnection 10.66.0.1 -Port 4918).TcpTestSucceeded`, quiet)}`);
      throw e;
    }
    return said;
  });
  if (!ready) return;

  let vm = 0;
  const other = await check('Its agent', async () => {
    const key = await admin.enrollmentKey();
    const said = inside(`& ([scriptblock]::Create((irm 'http://localhost:4917/agent/install.ps1'))) -Key '${key}' *>&1 | Out-String`);
    must(/installed and running/.test(said), said);
    vm = +await until('the inventory', 300, () => sql(`select "Id" from "Client" where "Name"='SRV-TEST' and "Capabilities" is not null`), 3000);
    await page.goto(`${base}/clients/${vm}`);
    return sql(`select "Kind", "Capabilities" from "Client" where "Id"=${vm}`);
  });
  if (!other) return;

  const there = { client: vm };
  const online = seconds => until('the agent', seconds, () => sql(`select 1 from "Client" where "Id"=${vm} and "LastSeenDate" > (now() at time zone 'utc') - interval '20 seconds'`), 3000);

  await check('A role with a checkpoint of the host first and a restart: terminal server', async () => {
    await inventory(`"Capabilities"->>'virtualHost' is not null`, vm);
    const boot = inside(`(Get-CimInstance Win32_OperatingSystem).LastBootUpTime.Ticks`);
    const said = await job(await post(`/live/devices/${vm}/features/apply`, { add: ['RDS-RD-Server', 'AD-Domain-Services'], remove: [], when: 'now', point: true, restart: true, others: [] }, true), 1800);
    const points = ps(`(Get-VMSnapshot -VMName SRV-TEST).Name -join ','`);
    must(points, 'no checkpoint on the host');
    ps('Get-VMSnapshot -VMName SRV-TEST | Remove-VMSnapshot');
    await up('the restart', 1200, `if ((Get-CimInstance Win32_OperatingSystem).LastBootUpTime.Ticks -gt ${+boot + 60e7}) { (Get-WindowsFeature RDS-RD-Server).InstallState }`);
    must(/Installed/.test(inside(`[string](Get-WindowsFeature RDS-RD-Server).InstallState`)), 'the role is not installed');
    await online(300);
    await inventory('"IsSessionHost"', vm);
    return `checkpoint "${points}"; ${said}`;
  });
  await check('Terminal server: the page, no new sign-ins, and again', async () => {
    const page1 = words(await area('rds', '', there));
    const drain = () => inside(`[string](Get-ItemProperty 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Terminal Server').TSServerDrainMode`);
    await act('rds/drain', {}, 120, there);
    const off = drain();
    must(+off > 0, `drain mode ${off}`);
    await act('rds/allow', {}, 120, there);
    must(+drain() === 0, drain());
    return page1.slice(0, 250);
  });

  const domain = await check('The machine becomes a domain controller', async () => {
    // the account of an image needs no password by its flags: such a one may not become the administrator of a domain
    const made = inside(`$null=net.exe user Administrator /passwordreq:yes; try { Install-ADDSForest -DomainName hub.test -DomainNetbiosName HUB -InstallDns -Force -SafeModeAdministratorPassword (ConvertTo-SecureString '${PASSWORD}' -AsPlainText -Force) -WarningAction SilentlyContinue *>&1 | Out-String } catch { "$_" }`, { ok: false });
    say(`  ${String(made).replace(/\s+/g, ' ').slice(0, 900)}`);
    account = 'HUB\\Administrator';
    await sleep(20000);
    const name = await up('the domain', 1500, `(Get-ADDomain).DNSRoot`);
    inside(`Set-ADDefaultDomainPasswordPolicy hub.test -LockoutThreshold 3 -LockoutDuration 00:30:00 -LockoutObservationWindow 00:30:00
      $p=ConvertTo-SecureString 'Old-Pass-2026!' -AsPlainText -Force
      New-ADUser anna -DisplayName 'Anna Müller' -AccountPassword $p -Enabled $true; New-ADUser 'b.odd' -DisplayName 'Odd (x) *name' -AccountPassword $p -Enabled $true; New-ADGroup Sales -GroupScope Global`);
    await online(300);
    // nobody asked for it: after a restart a server tells by itself what it is now
    await until('the domain controller', 420, () => sql(`select 1 from "Client" where "Id"=${vm} and "Kind"=3`), 3000);
    must(sql(`select "HoldsProtected" from "Client" where "Id"=${id}`) === 't', 'the host of a domain controller is not protected');
    return `${name}, kind ${sql(`select "Kind" from "Client" where "Id"=${vm}`)}`;
  });
  if (domain) {
    await check('Active Directory: search, on and off, groups', async () => {
      has(await area('directory', '', there), 'hub.test');
      const html = await area('directory', '&search=ller', there);
      has(html, 'Anna');
      must(!html.includes('Odd ('), 'the search finds everybody');
      has(await area('directory', `&search=${encodeURIComponent('(x) *')}`, there), 'Odd (');
      const who = property => inside(`[string](Get-ADUser anna -Properties ${property}).${property}`);
      await act('directory/disable', { name: 'anna' }, 60, there);
      must(who('Enabled') === 'False', 'still on');
      await act('directory/enable', { name: 'anna' }, 60, there);
      must(who('Enabled') === 'True', 'still off');
      await act('directory/group-add', { name: 'anna', group: 'Sales' }, 60, there);
      must(/CN=Sales/.test(who('MemberOf')), who('MemberOf'));
      await act('directory/group-remove', { name: 'anna', group: 'Sales' }, 60, there);
      must(!/CN=Sales/.test(who('MemberOf')), who('MemberOf'));
      await shot(`/clients/${vm}/directory`, 'directory');
    });
    await check('Active Directory: a locked account, a new password', async () => {
      const signIn = password => inside(`Add-Type -AssemblyName System.DirectoryServices.AccountManagement; [string](New-Object DirectoryServices.AccountManagement.PrincipalContext 'Domain').ValidateCredentials('anna','${password}')`);
      for (let i = 0; i < 4; i++) signIn('wrong');
      must(inside('[string](Get-ADUser anna -Properties LockedOut).LockedOut') === 'True', 'not locked');
      has(await area('directory', '&view=locked', there), 'Anna');
      await act('directory/unlock', { name: 'anna' }, 60, there);
      must(inside('[string](Get-ADUser anna -Properties LockedOut).LockedOut') === 'False', 'still locked');
      const weak = await refused('directory/password', { name: 'anna', password: 'x' }, there);
      must(/did not take this password/.test(weak), weak);
      await act('directory/password', { name: 'anna', password: 'New-Pass-2026!' }, 60, there);
      must(inside('[string](Get-ADUser anna -Properties pwdLastSet).pwdLastSet') === '0', 'the person need not change it');
      inside('Set-ADUser anna -ChangePasswordAtLogon $false');
      must(signIn('New-Pass-2026!') === 'True', 'the new password does not work');
      must(sql(`select count(*) from "Activity" a where a::text like '%New-Pass-2026%'`) === '0', 'the password is in the log');
      return `too weak: "${weak}"`;
    });
    await check('The DNS of the domain', async () => {
      has(await area('dns', '&zone=hub.test', there), 'srv-test');
      await act('dns/add', { zone: 'hub.test', name: 'intranet', type: 'A', value: '10.66.0.9' }, 60, there);
      must(inside('(Resolve-DnsName intranet.hub.test -Type A).IPAddress') === '10.66.0.9', 'it is not answered');
    });
  }

  await check('Sign in through the screen, a session, sign out', async () => {
    const v = { name: 'SRV-TEST', id: machine('SRV-TEST') };
    const picture = async name => {
      const r = JSON.parse((await get(`/live/devices/${id}/hyperv/${v.id}/screen`)).text);
      if (r.ok) fs.writeFileSync(path.join(process.env.MATHUB_OUT, `server-${name}.png`), Buffer.from(r.data.image, 'base64'));
    };
    await act('hyperv/secure', v);
    await sleep(6000);
    await picture('sign-in-1');
    if (account !== 'Administrator') {
      await act('hyperv/type', { ...v, text: 'Administrator' });
      await act('hyperv/key', { ...v, code: '9' });
    }
    await act('hyperv/type', { ...v, text: PASSWORD });
    await picture('sign-in-2');
    await act('hyperv/key', { ...v, code: '13' });
    await sleep(8000);
    await picture('sign-in-3');
    const seen = await until('the session', 240, () => { const s = JSON.parse(sql(`select coalesce("Sessions"::text,'[]') from "Client" where "Id"=${vm}`)); return s.length && s; }, 4000).catch(async e => {
      const r = JSON.parse((await get(`/live/devices/${id}/hyperv/${v.id}/screen`)).text);
      if (r.ok) fs.writeFileSync(path.join(process.env.MATHUB_OUT, 'server-sign-in.png'), Buffer.from(r.data.image, 'base64'));
      throw e;
    });
    await sleep(15000);
    await shot(`/clients/${id}/hyperv/${v.id}/screen`, 'screen');
    const r = JSON.parse((await get(`/live/devices/${id}/hyperv/${v.id}/screen`)).text);
    if (r.ok) fs.writeFileSync(path.join(process.env.MATHUB_OUT, 'server-screen.png'), Buffer.from(r.data.image, 'base64'));
    const m = await post(`/live/devices/${vm}/session/${seen[0].id}/message`, { text: 'Hello' });
    must(m.ok, JSON.stringify(m));
    const off = await post(`/live/devices/${vm}/session/${seen[0].id}/signout`, {});
    must(off.ok, JSON.stringify(off));
    await until('nobody', 120, () => !/Administrator/i.test(inside('query user 2>&1 | Out-String', { ok: false })), 3000);
    return JSON.stringify(seen);
  });

  await check('Shut down from MatHub, start again on its host', async () => {
    await page.goto(`${base}/devices/power?action=shutdown&client=${vm}`);
    // somebody was signed in a moment ago: MatHub proposes a quarter of an hour of notice
    await page.locator('input[name=When][value=now]').check({ force: true });
    await admin.submit('main form button[type=submit]');
    await until('off', 420, () => state('SRV-TEST') === 'Off', 3000);
    await page.goto(`${base}/clients/${id}`);
    await act('hyperv/start', { name: 'SRV-TEST', id: machine('SRV-TEST') });
    const start = Date.now();
    await sleep(25000);
    await online(600);
    await shot('/hyperv', 'machines');
    await shot(`/clients/${vm}`, 'controller');
    return `back after ${Math.round((Date.now() - start) / 1000)} s`;
  });
}
