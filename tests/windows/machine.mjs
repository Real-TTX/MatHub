// A computer of its own in QEMU, set up from an ISO or over the network: it survives its restarts, unlike the runners of GitHub. The screen, the keys and the count of the restarts come from QEMU (QMP), scripts
// run through the channel of vm/cd/root/vm/channel.ps1, as SYSTEM or as the person who is signed in.
import { execFileSync, spawn } from 'node:child_process';
import fs from 'node:fs';
import http from 'node:http';
import net from 'node:net';
import path from 'node:path';
import { say, sleep, until } from './common.mjs';

export class Machine {
  restarts = 0; // every reset of the virtual computer, as QEMU counts it
  #waiting = new Map();
  #queues = { system: [], person: [] };
  #seen = {};
  #number = 0;
  #commands = [];

  constructor(folder, out) {
    this.folder = folder;
    this.out = out;
  }

  /** From the setup of Windows (iso), or an empty computer that boots from the network (tap: the device of the host, mac; bios: without UEFI). */
  async start({ iso, tap, mac, bios }) {
    const at = name => path.join(this.folder, name);
    this.iso = iso;
    execFileSync('qemu-img', ['create', '-q', '-f', 'qcow2', at('disk.qcow2'), '80G']);
    if (!bios) fs.copyFileSync('/usr/share/OVMF/OVMF_VARS_4M.fd', at('vars.fd'));
    if (iso) {
      execFileSync('genisoimage', ['-quiet', '-J', '-r', '-V', 'ANSWER', '-o', at('answer.iso'), new URL('vm/cd', import.meta.url).pathname]);
      this.server ??= http.createServer((request, response) => this.#channel(request, response)).listen(4918, '0.0.0.0');
    }

    const log = fs.openSync(path.join(this.out, 'qemu.log'), 'a');
    fs.rmSync(at('qmp'), { force: true });
    const machine = this.process = spawn('qemu-system-x86_64', [
      '-name', 'windows', '-machine', 'q35,accel=kvm,smm=off,hpet=off', '-smp', '4,sockets=1,cores=4', '-m', '8192', '-rtc', 'base=utc,driftfix=slew',
      // no virtualization inside: Windows would protect itself with a third layer and crawl
      '-cpu', 'host,vmx=off,svm=off,hv_relaxed,hv_vapic,hv_spinlocks=0x1fff,hv_time,hv_vpindex,hv_runtime,hv_synic,hv_stimer',
      ...(bios ? [] : ['-drive', 'if=pflash,format=raw,readonly=on,file=/usr/share/OVMF/OVMF_CODE_4M.fd', '-drive', `if=pflash,format=raw,file=${at('vars.fd')}`]),
      '-drive', `file=${at('disk.qcow2')},if=none,id=disk,format=qcow2,cache=unsafe`, '-device', 'ide-hd,drive=disk,serial=mathub,bus=ide.2,bootindex=2', // SATA: with the NVMe disk of QEMU the setup of Windows froze twice, and its BIOS cannot read one
      ...(iso ? [
        '-drive', `file=${iso},if=none,id=setup,media=cdrom,readonly=on`, '-device', 'ide-cd,id=setupcd,drive=setup,bus=ide.0,bootindex=3',
        '-drive', `file=${at('answer.iso')},if=none,id=answer,media=cdrom,readonly=on`, '-device', 'ide-cd,drive=answer,bus=ide.1',
        '-netdev', 'user,id=net', '-device', 'e1000e,netdev=net,romfile=',
        // the network first, as in a company that installs over it
      ] : ['-netdev', `tap,id=net,ifname=${tap},script=no,downscript=no`, '-device', `e1000e,netdev=net,mac=${mac},bootindex=1`]),
      '-device', 'qemu-xhci', '-device', 'usb-tablet', '-vga', 'std', '-display', 'none', '-monitor', 'none',
      '-qmp', `unix:${at('qmp')},server=on,wait=off`,
    ], { stdio: ['ignore', log, log] });
    this.gone = undefined;
    machine.on('exit', code => { if (machine !== this.process) return; this.gone = `QEMU ended (${code}): ${fs.readFileSync(path.join(this.out, 'qemu.log'), 'utf8').slice(-600)}`; say(this.gone); });
    await until('QEMU', 20, () => this.gone || fs.existsSync(at('qmp')), 200);
    if (this.gone) throw new Error(this.gone);
    await this.#connect(at('qmp'));

    if (!iso) return;
    // "Press any key to boot from CD or DVD": only now, afterwards the disk comes first
    for (let i = 0; i < 40; i++) { await this.qmp('send-key', { keys: [{ type: 'qcode', data: 'spc' }] }); await sleep(500); }
  }

  #connect(address) {
    return new Promise((done, failed) => {
      let text = '';
      this.socket = net.connect(address, () => {}).on('error', failed).on('data', data => {
        text += data;
        const lines = text.split('\n');
        text = lines.pop();
        for (const line of lines.filter(l => l.trim())) {
          const m = JSON.parse(line);
          if (m.QMP) this.qmp('qmp_capabilities').then(done, failed);
          else if (m.event === 'RESET') { this.restarts++; this.#seen = {}; say(`  [the computer starts: ${this.restarts}${m.data?.guest ? '' : ', from outside'}]`); }
          else if (['STOP', 'BLOCK_IO_ERROR', 'GUEST_PANICKED', 'WATCHDOG'].includes(m.event)) say(`  [QEMU: ${line.trim()}]`);
          else if (m.event === 'SHUTDOWN' && m.data?.reason !== 'guest-reset') say(`  [QEMU: ${line.trim()}]`);
          else if ('return' in m) this.#commands.shift()?.done(m.return);
          else if (m.error) this.#commands.shift()?.failed(new Error(m.error.desc));
        }
      });
    });
  }

  qmp(command, values) {
    return new Promise((done, failed) => {
      this.#commands.push({ done, failed });
      this.socket.write(JSON.stringify({ execute: command, ...(values && { arguments: values }) }) + '\n');
    });
  }

  screen(name) {
    return this.qmp('screendump', { filename: path.join(this.out, `${name}.png`), format: 'png' }).catch(e => say(`no picture ${name}: ${e.message}`));
  }

  /** Types on the keyboard of the virtual computer (US layout); "\n" is Enter. */
  async type(text) {
    const plain = { ' ': 'spc', '\n': 'ret', '-': 'minus', '=': 'equal', '[': 'bracket_left', ']': 'bracket_right', ';': 'semicolon', "'": 'apostrophe', '\\': 'backslash', ',': 'comma', '.': 'dot', '/': 'slash' };
    const shifted = { ':': 'semicolon', '"': 'apostrophe', '|': 'backslash', '?': 'slash', '*': '8', '(': '9', ')': '0', '$': '4', '_': 'minus', '{': 'bracket_left', '}': 'bracket_right' };
    for (const c of text) {
      const key = plain[c] ?? shifted[c] ?? c.toLowerCase();
      await this.keys(...(shifted[c] || /[A-Z]/.test(c) ? ['shift', key] : [key]));
    }
  }

  async keys(...names) {
    await this.qmp('send-key', { keys: names.map(data => ({ type: 'qcode', data })), 'hold-time': 40 });
    await sleep(70);
  }

  /** The channel does not answer: a PowerShell on the desktop shows why, as a picture. */
  async explain(name) {
    await this.keys('esc');
    await this.keys('meta_l', 'r');
    await sleep(3000);
    await this.type('powershell -noexit -file C:\\vm\\why.ps1\n');
    await sleep(25_000);
    await this.screen(name);
  }

  /** The power goes: no word to Windows. */
  cut() {
    return this.qmp('system_reset');
  }

  /** The setup is over: its image is no longer needed (7 GB). */
  async dropIso() {
    await this.qmp('eject', { id: 'setupcd', force: true });
    fs.rmSync(this.iso);
  }

  #channel(request, response) {
    const url = new URL(request.url, 'http://x');
    const answer = value => { response.setHeader('content-type', 'application/json'); response.end(JSON.stringify(value)); };
    if (url.pathname === '/next') {
      const role = url.searchParams.get('role');
      this.#seen[role] = Date.now();
      return answer(this.#queues[role]?.shift() ?? {});
    }
    let body = '';
    request.setEncoding('utf8').on('data', d => { body += d; }).on('end', () => {
      try { const said = JSON.parse(body); this.#waiting.get(said.id)?.(said); } catch (e) { say(`channel: ${e.message}`); }
      answer({});
    });
  }

  /** Whether SYSTEM or the person asked for work since the last start. */
  here(role) {
    return Date.now() - (this.#seen[role] ?? 0) < 15_000;
  }

  /** Runs PowerShell in Windows and returns what it said. */
  run(role, script, { seconds = 60, ok = true } = {}) {
    const id = ++this.#number;
    const work = { id, script };
    return new Promise((done, failed) => {
      const timer = setTimeout(() => {
        this.#waiting.delete(id);
        this.#queues[role] = this.#queues[role].filter(w => w !== work);
        failed(new Error(`Windows (${role}) did not answer within ${seconds} s: ${script.slice(0, 120)}`));
      }, seconds * 1000);
      this.#waiting.set(id, said => {
        clearTimeout(timer);
        this.#waiting.delete(id);
        if (said.ok || !ok) done(said.said.trim()); else failed(new Error(`PowerShell (${role}): ${said.said.slice(0, 800)}`));
      });
      this.#queues[role].push(work);
    });
  }

  stop() {
    this.process?.kill();
  }

  /** What QEMU says about a computer that no longer moves. */
  async state() {
    const state = await this.qmp('query-status').then(JSON.stringify, e => e.message);
    const registers = await this.qmp('human-monitor-command', { 'command-line': 'info registers -a' }).catch(e => e.message);
    say(`  [QEMU: ${state}; ${(String(registers).match(/RIP=\S+|HLT=\d/g) ?? []).join(' ')}]`);
  }

  /** The computer froze: its state, then its end. The next start() makes a new one. */
  async giveUp() {
    await this.state();
    const old = this.process;
    this.process = undefined;
    this.socket.destroy();
    this.#commands = [];
    this.restarts = 0;
    await new Promise(done => { old.once('exit', done); old.kill('SIGKILL'); });
  }
}
