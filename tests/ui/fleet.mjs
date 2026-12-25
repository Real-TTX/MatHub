// A company that does not exist: devices that enroll and answer like real agents (PCs, a domain controller, a session host, a Docker host, a Hyper-V host). For looking at the pages and for
// screenshots; nothing runs on them.   node tests/ui/fleet.mjs http://localhost:4990 mhk_…
import fs from 'node:fs';
import path from 'node:path';
import net from 'node:net';
import { fileURLToPath } from 'node:url';

const [server, key] = process.argv.slice(2);
const scripts = path.join(path.dirname(fileURLToPath(import.meta.url)), '../../src/MatHub/Services/Devices/Scripts');
const names = fs.readdirSync(scripts).filter(f => f !== 'common.ps1').map(f => ({ name: f.slice(0, -4), text: fs.readFileSync(path.join(scripts, f), 'utf8').replace(/\r\n/g, '\n').trim() })).sort((a, b) => b.text.length - a.text.length);
const GB = 1024 ** 3, MB = 1024 ** 2;
const ago = minutes => new Date(Date.now() - minutes * 60000).toISOString();
const ahead = days => new Date(Date.now() + days * 86400000).toISOString();
const id = n => `${String(n).padStart(8, '0')}-1111-4222-8333-444455556666`;

const person = (sid, user, more = {}) => ({ id: sid, user: `FIRMA\\${user}`, state: 'active', since: ago(200 + sid * 7), idle: 0, memory: 900 * MB + sid * 40 * MB, ...more });
const pc = { kind: 'pc', remoteDesktopHost: true, remoteDesktopOn: true, remoteDesktopPort: 3389, networks: ['10.10.8.0/24'], wakeOnLan: true, stoppedServices: [], shares: 0, virtual: false };
const srv = { kind: 'server', remoteDesktopHost: true, remoteDesktopOn: true, remoteDesktopPort: 3389, networks: ['10.10.10.0/24'], wakeOnLan: false, stoppedServices: [], shares: 0, virtual: true, virtualHost: 'SRV-HV01' };
const WIN = 'Microsoft Windows 11 Pro', S25 = 'Microsoft Windows Server 2025 Standard';
export const fleet = [
  { name: 'NB-BERGER', os: WIN, build: '26100', model: 'ThinkPad T14', maker: 'Lenovo', cap: { ...pc, docker: '28.3.2', dockerInstalled: true, dockerPlatform: 'linux', containers: 4 }, sessions: [person(1, 'anna.berger', { console: true })], load: [18, 61, 4e6] },
  { name: 'PC-EMPFANG', os: WIN, build: '26100', model: 'OptiPlex 7010', maker: 'Dell Inc.', cap: { ...pc, remoteDesktopOn: false }, sessions: [person(1, 'ben.kaya', { console: true, idle: 25 })], load: [4, 48, 2e5] },
  { name: 'PC-LAGER', os: WIN, build: '26100', model: 'ProDesk 400', maker: 'HP', cap: { ...pc, stoppedServices: ['Druckwarteschlange'] }, sessions: [], load: [2, 33, 1e5], free: 9 },
  { name: 'PC-WERKSTATT', os: 'Microsoft Windows 11 Home', build: '26100', model: 'Aspire 5', maker: 'Acer', cap: { ...pc, remoteDesktopHost: false, remoteDesktopOn: null }, sessions: [person(1, 'timo.lang', { console: true })], load: [37, 82, 9e6] },
  { name: 'PC-ALT', os: WIN, build: '22631', model: 'EliteDesk 800', maker: 'HP', cap: { ...pc }, sessions: [], load: [0, 0, 0], off: true },
  { name: 'SRV-DC01', os: S25, build: '26100', model: 'Virtual Machine', maker: 'Microsoft Corporation', cap: { ...srv, kind: 'dc', roles: ['AD-Domain-Services', 'DNS', 'DHCP', 'FileAndStorage-Services'], shares: 2 }, sessions: [], load: [6, 44, 6e5] },
  { name: 'SRV-RDS01', os: S25, build: '26100', model: 'Virtual Machine', maker: 'Microsoft Corporation', cap: { ...srv, roles: ['Remote-Desktop-Services', 'RDS-RD-Server', 'RDS-Connection-Broker', 'RDS-Licensing'] },
    sessions: ['clara.vogt', 'david.roth', 'eva.lindner', 'jonas.beck', 'lea.hofmann', 'mara.schulz'].map((u, i) => person(i + 2, u, i === 3 ? { state: 'disconnected', idle: null } : { from: `HOME-${i + 1}`, idle: i === 1 ? 40 : 0 })), load: [54, 71, 2.4e7] },
  { name: 'SRV-WEB01', os: S25, build: '26100', model: 'Virtual Machine', maker: 'Microsoft Corporation', cap: { ...srv, roles: ['Web-Server', 'FileAndStorage-Services'], docker: '28.3.2', dockerInstalled: true, dockerPlatform: 'linux', containers: 7, shares: 3 }, sessions: [], load: [23, 58, 1.1e7] },
  { name: 'SRV-HV01', os: 'Microsoft Windows Server 2025 Datacenter', build: '26100', model: 'ProLiant DL360 Gen11', maker: 'HPE', cap: { ...srv, virtual: false, virtualHost: null, wakeOnLan: true, hyperV: true, virtualMachines: 5, roles: ['Hyper-V', 'FileAndStorage-Services'] }, sessions: [], load: [41, 77, 8e7] },
];

const container = (n, name, image, stack, service, port, more = {}) => ({ id: `c${n}a8f3b2`, name, image, state: 'running', status: 'Up 3 days (healthy)', stack, service, ports: port ? [port] : [], cpu: `${n * 1.3 % 9}`.slice(0, 3) + ' %', memory: `${90 + n * 37} MB`, ...more });
const answers = {
  'docker.read': () => ({ version: '28.3.2', platform: 'linux', system: 'Docker Desktop', volumes: 6, own: ['website', 'monitoring'],
    containers: [container(1, 'website-web-1', 'nginx:1.29-alpine', 'website', 'web', 8080), container(2, 'website-db-1', 'postgres:17', 'website', 'db'), container(3, 'monitoring-grafana-1', 'grafana/grafana:12.1.0', 'monitoring', 'grafana', 3000),
      container(4, 'monitoring-prometheus-1', 'prom/prometheus:v3.5.0', 'monitoring', 'prometheus', 9090, { status: 'Up 2 hours (unhealthy)' }), container(5, 'mailpit', 'axllent/mailpit:latest', null, null, 8025), container(6, 'alt-test', 'alpine:3.22', null, null, null, { state: 'exited', status: 'Exited (0) 6 days ago', cpu: null, memory: null })],
    images: [['nginx:1.29-alpine', '52 MB', true], ['postgres:17', '438 MB', true], ['grafana/grafana:12.1.0', '612 MB', true], ['prom/prometheus:v3.5.0', '314 MB', true], ['node:22', '1.1 GB', false], ['python:3.12', '1 GB', false]].map(([name, size, used], i) => ({ id: `sha256:${i}ab`, name, size, created: '2 weeks ago', used })) }),
  'docker.updates': () => ({ images: ['postgres:17', 'axllent/mailpit:latest'] }),
  'docker.logs': () => ({ text: Array.from({ length: 60 }, (_, i) => `2026-12-24T18:${String(i).padStart(2, '0')}:11Z 10.10.8.${i + 20} - "GET /api/status HTTP/1.1" 200 ${340 + i}`).join('\n') }),
  'docker.before': p => p.version || !['website', 'monitoring'].includes(p.name) ? { ok: true } : { wrong: 'mathub:exists' },
  'docker.stack': p => ({ name: p.name, version: 'a1', compose: 'services:\n  web:\n    image: nginx:1.29-alpine\n    restart: unless-stopped\n    ports:\n      - "8080:80"\n  db:\n    image: postgres:17\n    environment:\n      POSTGRES_DB: website\n    volumes:\n      - data:/var/lib/postgresql/data\nvolumes:\n  data:\n' }),
  'hyperv.read': () => ({ processors: 32, memory: 256 * GB, memoryFree: 118 * GB, drive: 'D:', diskTotal: 3800 * GB, diskFree: 1650 * GB,
    machines: [['SRV-DC01', 'Running', 4, 2, 8, 80, 1], ['SRV-RDS01', 'Running', 38, 8, 64, 240, 2], ['SRV-WEB01', 'Running', 17, 4, 16, 160, 0], ['SRV-FILE01', 'Running', 6, 4, 16, 1200, 0], ['TEST-WIN11', 'Off', 0, 4, 0, 64, 1]].map(([name, state, cpu, processors, memory, disk, checkpoints], i) => ({ id: id(i + 1), name, state, cpu, processors, memory: memory * GB, disk: disk * GB, generation: 2, system: null, checkpoints, uptime: 86400 * (i + 1) })),
    checkpoints: [{ id: id(21), name: 'Vor dem Update', machine: 'SRV-RDS01', machineId: id(2), created: ago(2900) }, { id: id(22), name: 'MatHub 2026-12-20 18:00', machine: 'TEST-WIN11', machineId: id(5), created: ago(7000) }],
    switches: [{ name: 'LAN', type: 'External', machines: 4 }, { name: 'Test', type: 'Private', machines: 1 }] }),
  'hyperv.screen': () => ({ image: PNG, width: 640, height: 360 }),
  'features.read': (p, d) => d.cap.kind === 'pc'
    ? { server: false, restart: false, items: [['Microsoft-Hyper-V-All', 'Hyper-V', false], ['Containers-DisposableClientVM', 'Windows-Sandbox', false], ['Microsoft-Windows-Subsystem-Linux', 'Windows-Subsystem für Linux', true], ['TelnetClient', 'Telnet-Client', false], ['NetFx3', '.NET Framework 3.5', false], ['SMB1Protocol', 'SMB 1.0', false]].map(([name, title, installed]) => ({ name, title, text: null, kind: 'feature', installed, parent: null, parts: 0, on: 0 })) }
    : { server: true, restart: false, items: [['AD-Domain-Services', 'Active Directory-Domänendienste', 'Konten und Anmeldung für das ganze Netz.', 'role', d.cap.roles?.includes('AD-Domain-Services'), 0, 0], ['DHCP', 'DHCP-Server', 'Vergibt Adressen an Computer.', 'role', d.cap.roles?.includes('DHCP'), 0, 0], ['DNS', 'DNS-Server', 'Löst Namen auf.', 'role', d.cap.roles?.includes('DNS'), 0, 0], ['Hyper-V', 'Hyper-V', 'Virtuelle Maschinen auf diesem Server.', 'role', d.cap.roles?.includes('Hyper-V'), 0, 0], ['Print-Services', 'Druck- und Dokumentdienste', 'Drucker zentral verwalten.', 'role', false, 4, 0], ['Remote-Desktop-Services', 'Remotedesktopdienste', 'Sitzungen und Programme für viele Personen.', 'role', d.cap.roles?.includes('Remote-Desktop-Services'), 6, 3], ['Web-Server', 'Webserver (IIS)', 'Websites und Web-Apps.', 'role', d.cap.roles?.includes('Web-Server'), 43, 12], ['Containers', 'Container', 'Container von Windows.', 'feature', false, 0, 0], ['Telnet-Client', 'Telnet-Client', null, 'feature', false, 0, 0], ['Windows-Server-Backup', 'Windows Server-Sicherung', null, 'feature', false, 0, 0]].map(([name, title, text, kind, installed, parts, on]) => ({ name, title, text, kind, installed: !!installed, parent: null, parts, on })) },
  'features.preview': p => ({ with: p.add?.length ? ['Verwaltungstools', 'IIS-Verwaltungskonsole'] : [], without: [], restart: (p.add || []).includes('Hyper-V') }),
  'remote.read': (p, d) => ({ on: d.cap.remoteDesktopOn !== false, people: ['FIRMA\\Technik', 'FIRMA\\anna.berger'] }),
  'rds.read': () => ({ host: true, broker: true, licensing: true, allowed: true, collections: [{ name: 'Büro', text: null, hosts: ['srv-rds01.firma.local'], apps: ['Word', 'Excel', 'Warenwirtschaft'] }], licences: [{ name: 'Windows Server 2025', perUser: true, total: 25, used: 17 }], mode: 4, daysLeft: null }),
  'directory.read': p => { const g = ['Technik', 'Buchhaltung', 'Vertrieb', 'Remotedesktopbenutzer']; const all = [['anna.berger', 'Anna Berger', true, false, false, 12, ['Technik']], ['ben.kaya', 'Ben Kaya', true, false, false, 30, ['Vertrieb']], ['clara.vogt', 'Clara Vogt', true, true, false, 700, ['Buchhaltung', 'Remotedesktopbenutzer']], ['david.roth', 'David Roth', true, false, true, 3000, ['Vertrieb', 'Remotedesktopbenutzer']], ['praktikum', 'Praktikum', false, false, false, 90000, []]].map(([name, title, on, locked, expired, last, groups]) => ({ name, title, mail: `${name}@firma.de`, on, locked, expired, last: ago(last), groups }));
    return { domain: 'firma.local', computers: 42, locked: 1, groups: g, users: all.filter(u => (!p.search || u.title.toLowerCase().includes(p.search.toLowerCase()) || u.name === p.search) && (p.view !== 'locked' || u.locked) && (p.view !== 'disabled' || !u.on)) }; },
  'dns.read': p => ({ zones: [{ name: 'firma.local', type: 'Primary', reverse: false, domain: true }, { name: '10.10.10.in-addr.arpa', type: 'Primary', reverse: true, domain: true }], zone: p.zone || 'firma.local', more: false, records: [['@', 'NS', 'srv-dc01.firma.local', 3600, true], ['srv-dc01', 'A', '10.10.10.10', 3600, false], ['srv-web01', 'A', '10.10.10.21', 3600, false], ['intranet', 'CNAME', 'srv-web01.firma.local', 3600, false], ['@', 'MX', '10 mail.firma.de', 3600, false], ['@', 'TXT', 'v=spf1 include:_spf.firma.de -all', 3600, false]].map(([name, type, value, ttl, fixed]) => ({ name, type, value, ttl, fixed })) }),
  'dhcp.read': p => ({ scopes: [{ id: '10.10.8.0', name: 'Büro', start: '10.10.8.50', end: '10.10.8.200', mask: '255.255.255.0', on: true, used: 63, free: 88 }, { id: '10.10.20.0', name: 'Gäste', start: '10.10.20.20', end: '10.10.20.220', mask: '255.255.255.0', on: false, used: 0, free: 201 }], scope: p.scope || '10.10.8.0', leases: [['10.10.8.51', 'NB-BERGER', '00-1a-2b-3c-4d-01', false, true], ['10.10.8.52', 'PC-EMPFANG', '00-1a-2b-3c-4d-02', false, true], ['10.10.8.60', 'drucker-eg', '00-1a-2b-3c-4d-60', true, true]].map(([address, name, mac, reserved, active]) => ({ address, name, mac, reserved, active, until: reserved ? null : ahead(5) })) }),
  'web.read': () => ({ sites: [{ name: 'Intranet', state: 'Started', path: 'C:\\inetpub\\intranet', pool: 'Intranet', bindings: [{ protocol: 'https', port: '443', host: 'intranet.firma.de' }, { protocol: 'http', port: '80', host: 'intranet.firma.de' }] }, { name: 'Alt', state: 'Stopped', path: 'C:\\inetpub\\alt', pool: 'DefaultAppPool', bindings: [{ protocol: 'http', port: '8081', host: '' }] }], pools: [{ name: 'Intranet', state: 'Started', runtime: 'v4.0' }, { name: 'DefaultAppPool', state: 'Stopped', runtime: 'v4.0' }] }),
  'shares.read': () => ({ shares: [{ name: 'Projekte', path: 'D:\\Projekte', text: null, access: [{ account: 'FIRMA\\Technik', right: 'full', denied: false }, { account: 'FIRMA\\Vertrieb', right: 'read', denied: false }] }, { name: 'Scans', path: 'D:\\Scans', text: 'Vom Drucker', access: [{ account: 'Jeder', right: 'change', denied: false }] }], files: [{ id: '4711', path: 'D:\\Projekte\\Angebot 2027.xlsx', user: 'FIRMA\\ben.kaya', computer: '10.10.8.52' }] }),
  'certificates.read': () => ({ items: [{ id: 'A1B2C3D4E5F60718293A4B5C6D7E8F9012345678', name: 'intranet.firma.de', subject: 'CN=intranet.firma.de', issuer: 'Firma Root CA', until: ahead(18), names: ['intranet.firma.de'], key: true, own: false }, { id: 'B1B2C3D4E5F60718293A4B5C6D7E8F9012345678', name: 'SRV-WEB01', subject: 'CN=SRV-WEB01', issuer: 'CN=SRV-WEB01', until: ahead(290), names: [], key: true, own: true }] }),
};
const PNG = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPj/HwADBwIAMCbHYQAAAABJRU5ErkJggg==';

async function run(d, index) {
  let headers = { 'Content-Type': 'application/json' };
  const call = (method, url, body) => fetch(server + url, { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
  const enrolled = await (await call('POST', '/api/agent/v1/enroll', { key, hostName: d.name, machineId: 'fleet-' + d.name, operatingSystem: d.os, agentVersion: 'local-fleet' })).json();
  if (!enrolled.clientToken) throw new Error(`${d.name}: ${JSON.stringify(enrolled)}`);
  headers = { ...headers, 'X-MatHub-Client': enrolled.clientToken, 'X-MatHub-Key': enrolled.secret };
  const free = d.free ?? 48;
  await call('POST', '/api/agent/v1/inventory', { hostName: d.name, domain: d.cap.kind === 'pc' && d.os.includes('Home') ? null : 'firma.local', operatingSystem: d.os, osVersion: '24H2', osBuild: d.build, architecture: '64-bit', platform: 'x64', manufacturer: d.maker, model: d.model, serialNumber: `SN-${1000 + index}`, processor: 'Intel Core i5', memoryBytes: (d.cap.kind === 'pc' ? 16 : 64) * GB, processorCores: 8, processorThreads: 16, lastUser: d.sessions[0]?.user, bootTime: ago(4000 + index * 900), secureBoot: true, disks: [{ name: 'C:', fileSystem: 'NTFS', totalBytes: 500 * GB, freeBytes: free * 5 * GB }], network: [{ name: 'Ethernet', macAddress: `00:1A:2B:3C:4D:0${index}`, addresses: [`10.10.${d.cap.kind === 'pc' ? 8 : 10}.${20 + index}`] }], software: [{ name: '7-Zip', version: '26.01', publisher: 'Igor Pavlov' }], capabilities: d.cap });
  const poll = async () => {
    const state = await (await call('POST', '/api/agent/v1/poll', { agentVersion: 'local-fleet', hostName: d.name, bootTime: ago(4000 + index * 900), load: { cpu: d.load[0], memory: d.load[1], network: d.load[2] }, sessions: d.sessions })).json();
    for (const job of state.jobs || []) {
      await new Promise(r => setTimeout(r, 3000));
      await call('POST', `/api/agent/v1/runs/${job.runId}/result`, { succeeded: true, exitCode: 0, output: 'Fertig.' });
    }
  };
  await poll();
  if (d.off) return;
  setInterval(() => poll().catch(() => {}), 20000);
  for (;;) {
    const wait = await call('GET', '/api/agent/v1/wait?seconds=25').then(r => r.json()).catch(() => null);
    if (!wait) { await new Promise(r => setTimeout(r, 1000)); continue; }
    if (wait.poll) poll().catch(() => {});
    for (const request of wait.live || []) {
      Promise.resolve().then(() => live(d, request, headers)).then(a => a && call('POST', `/api/agent/v1/live/${request.id}`, a)).catch(e => console.error(d.name, request.kind, e.message));
    }
  }
}

async function live(d, { kind, argument }, headers) {
  const ok = data => ({ ok: true, data: data === undefined ? null : JSON.stringify(data) });
  if (kind === 'query') {
    const { script } = JSON.parse(argument);
    const found = names.find(n => script.includes(n.text));
    const p = JSON.parse(Buffer.from(script.match(/FromBase64String\('([^']+)'\)/)[1], 'base64').toString());
    await new Promise(r => setTimeout(r, 250));
    const data = found && answers[found.name] ? answers[found.name](p, d) : null;
    return ok(data?.wrong ? { error: data.wrong } : { data });
  }
  if (kind === 'sessions') return ok(d.sessions);
  if (kind === 'session-programs') return ok([{ name: 'Microsoft Excel', process: 'EXCEL', memory: 420 * MB, count: 1 }, { name: 'Microsoft Edge', process: 'msedge', memory: 1300 * MB, count: 14 }]);
  if (kind === 'load') return ok({ cores: 8, memory: 64 * GB, speed: 1e9, seconds: 30, points: Array.from({ length: 120 }, (_, i) => ({ cpu: Math.round(d.load[0] + 12 * Math.sin(i / 7) + (i * 37 % 9)), memory: Math.round(d.load[1] + 3 * Math.sin(i / 20)), network: Math.max(0, Math.round(d.load[2] * (1 + Math.sin(i / 5)))) })).map(x => ({ ...x, cpu: Math.min(100, Math.max(0, x.cpu)) })) });
  if (kind === 'tunnel') return tunnel(headers, JSON.parse(argument));
  return ok();
}

/** The remote desktop of these devices is whatever listens on FLEET_RDP (host:port). */
function tunnel(headers, { id }) {
  const [host, port] = (process.env.FLEET_RDP ?? '').split(':');
  if (!port) return { ok: false, error: 'no remote desktop here' };
  return new Promise(done => {
    const tcp = net.connect(+port, host);
    tcp.on('error', e => done({ ok: false, error: e.message }));
    tcp.on('connect', () => {
      const ws = new WebSocket(`${server.replace(/^http/, 'ws')}/api/agent/v1/tunnel/${id}`, { headers: { 'X-MatHub-Client': headers['X-MatHub-Client'], 'X-MatHub-Key': headers['X-MatHub-Key'] } });
      ws.binaryType = 'arraybuffer';
      const early = [];
      tcp.on('data', b => (ws.readyState === 1 ? ws.send(b) : early.push(b)));
      ws.onopen = () => early.forEach(b => ws.send(b));
      ws.onmessage = m => tcp.write(Buffer.from(m.data));
      ws.onclose = () => { tcp.end(); done({ ok: true, data: null }); };
      tcp.on('close', () => ws.close());
    });
  });
}

if (server) await Promise.all(fleet.map((d, i) => run(d, i)));
