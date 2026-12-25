<div align="center">

<img src="docs/logo/mathub-mark-512.png" width="96" alt="MatHub" />

# MatHub

**Client management – inventory, software, Windows updates, compliance, scripts, rollout over the network.**

Know every Windows computer, keep its software where it belongs and up to date, run scripts written as code, put together from blocks or drawn as a flow,
and install new computers over the network. A small agent on every computer, one container plus PostgreSQL.

</div>

![The overview: clients, updates, computers that wait for an approval, the latest jobs](docs/images/dashboard.png)

---

## What it does

| Area | What you get |
|---|---|
| **Overview** | The numbers that matter, each a link to its list; the state of all clients and its last 30 days; clients waiting for an approval (approved right there), the latest jobs, online and offline, the operating systems, the updates on the most clients |
| **Clients** | Every computer with its agent: online or not, operating system, hardware (BIOS, processor cores, graphics, Secure Boot), disks, network, uptime, the last user, the installed programs and the updates winget offers; tags, a description, run something on several at once. The list has a preview beside it, its own columns, saved views and an export to Excel; a client also carries its asset data (inventory number, person, location, cost centre, purchase, warranty) |
| **Devices** | PC, server or domain controller: one list, one page. What the agent finds decides what is there: **shut down, restart, sleep, wake** (now, with a notice, in the maintenance window or when nobody works), who is signed in (message, sign out, end a program), load of the last minutes, **remote desktop** and **help for the person** in the browser through [MatGate](https://github.com/Real-TTX/Matgate) – also to computers MatGate does not reach: then the connection runs over the line of the agent |
| **Servers** | On devices that have it: **roles and features** (what comes along is shown first), **Docker** (containers, stacks, images, logs; installs the engine), **Hyper-V** (machines, checkpoints, screen), **terminal servers**, **IIS**, **shares**, **Active Directory** (people, groups, computers), **DNS**, **DHCP**, **certificates**. Changing roles, the directory or a domain controller asks for a second factor |
| **Live** | What runs on a computer right now: processes, services, the events of a week, a PowerShell console, a message to the person – answered within a second over a line the agent holds open; every change and every command is in the activity log. A button for the remote access you use (its address is a setting) |
| **Groups** | By hand, or by rules over the inventory (name, operating system, domain, manufacturer, model, address, tag, location, cost centre, installed program; all of them or one of them must match) that MatHub keeps up to date; groups are the targets of jobs and assignments and the reach of roles |
| **Enrollment** | Keys for the agent (valid until, how often, the group of the new clients, approval) and one line for an elevated PowerShell that downloads, checks and installs the agent as a Windows service |
| **Packages** | A package is the software, it has **versions**, and each version has **installers per platform** (x64, x86, ARM64 or one for all): MSI and EXE kept in MatHub, scripts, or winget with a pinned version. The agent takes the installer of its platform. MatHub sees by the inventory whether – and in which version – a client has it |
| **Approval** | A version is New, in Test (the **pilot group** of the package gets it by itself, and a job tries it on the computers you choose), Approved (every assignment gets it; the one before is retired) or Retired. Nothing that was not approved is distributed |
| **Own packages** | An assistant: upload an MSI or EXE and MatHub reads it – product, version, publisher, product code, platform, the setup it was made with (Inno, NSIS, WiX Burn, InstallShield …) and its silent switches. A new version is uploaded the same way |
| **Store** | The catalog of winget (about 16,000 programs) in MatHub, loaded every day: search, details, icon; "add" makes a package with an installer for every platform, downloaded and checked by its SHA-256 – so the clients install exactly this version from MatHub, also offline |
| **Assignments** | "The laptops have Firefox": every minute MatHub brings the approved version (the pilot group the one in test) where the package is missing or older, and removes it where an assignment says so |
| **Updates** | What waits for a test or an approval, which newer versions the catalog has (MatHub prepares them by itself – never approves them), which clients still have an older version; what winget would update beyond the packages is only shown |
| **Scripts** | PowerShell, cmd or bash in a code editor (highlighting, snippets, search, comment and duplicate lines, pairs that close themselves, full screen); steps one after the other in the block editor (each with an "only if" and "go on after an error"); a flow with branches on a canvas that zooms. Both visual editors share **one catalog of about 60 actions** and one compiler to PowerShell: programs (winget, MSI, uninstall by name), files (copy, unzip, shortcuts, rights), system (registry, services, scheduled tasks, time zone, rename), network and domain (**domain join and leave**, DNS, Wi-Fi, firewall, printers), users (local accounts and groups), Windows (updates, features, Store apps, BitLocker, Defender) and **dialogs**; values take variables (`{{serial}}`, the answers of a dialog) and those of Windows (`%ProgramData%`), and **files of the script** (`./settings.xml`: uploaded to MatHub, downloaded with every run, chosen with a button beside the field); templates to begin with; blocks become a flow with one click. **Test from the editor**: what is in it (saved or not) runs on your computer (MatHub remembers it) – as a **trial run** that changes nothing and only says what each action would do, or for real – with its output live under the editor |
| **Dialogs and wizards** | A script asks the person at the computer: a message, yes or no, a form with fields (text, password, choice, check, number) on one or more pages – a wizard with Back and Next – a notice, "please wait". The answers fill variables, an "If" branches on them; the agent shows the dialogs in the session of the person and answers "nobody" when nobody is signed in |
| **Windows updates** | What Windows Update finds on every client, in one list: approve, decline, install now. **Rings** install by themselves: which classes without an approval, after how many days, for which groups, and how the restart happens (never, ask with a deadline, at once). **Maintenance windows** hold back everything MatHub does by itself |
| **Compliance** | Rules every client has to fulfil (antivirus and its signatures, firewall, BitLocker, Secure Boot, TPM, free space, missing security updates, Windows build, healthy disks, local administrators, SMB 1, forbidden and required programs …), with a severity, a script that repairs, and a message by mail or webhook. What an agent does not report is unknown, never a violation |
| **Licences** | What was bought against what the inventory finds: used and free seats, expiry, cost, contract, the key encrypted and shown only to those who manage it |
| **Reports** | Columns and conditions over clients, software, updates, violations and jobs: on the page, as Excel or CSV, by mail every day, week or month – everybody sees only the clients of their role |
| **Secrets** | Passwords the scripts need (the account of a domain join, a Wi-Fi key): encrypted, never shown again, handed only to the agent of a run whose script names them, and hidden in its output |
| **Sequences** | Scripts, packages, restarts, waits, updates and an inventory one after the other, as one job: MatHub hands the agent one step at a time, waits after a restart until the computer is back, and stops at an error unless a step may fail |
| **Kiosk** | Offers the people at the computers start themselves (a script, a program, a sequence; for all clients or some groups, with a question before it starts): the window of the agent asks MatHub for them when it opens, so the list is always the current one, and shows each run until it is done |
| **Jobs** | Now or at a time to come; every run on every client with its state, its exit code and everything it wrote; cancel what has not started, run the failed ones again |
| **Rollout** | PXE with iPXE and a TFTP server built in: a task names a MAC address, a computer name and a profile, and at its next network boot the computer installs Windows unattended (Windows PE through wimboot, an answer file MatHub writes), enrolls its agent and joins its group; Linux and iPXE scripts of your own too |
| **Permissions** | Roles with permissions per area, for all clients or only the members of some groups – checked in the business layer, not only on the page; MatIdentity can give roles and permissions |
| **Sign-in** | E-mail and password with a lockout, **two-factor sign-in** with an authenticator app and recovery codes (an administrator can ask it of everybody), or MatIdentity |
| **Administration** | People, roles, connections (MatIdentity, MatSMTP, MatGate), activity, system settings |

English and German, light and dark, a phone layout, and an installable app (PWA); without a network the pages you opened can still be read.

| | |
|---|---|
| ![A server: load, who is signed in, what is on it, remote desktop and power](docs/images/device.png) | ![Docker on a server: stacks, containers, images](docs/images/device-docker.png) |
| ![Hyper-V over all hosts: machines, checkpoints, networks](docs/images/device-hyperv.png) | ![Roles and features of a server](docs/images/device-roles.png) |
| ![Compliance: the rules and how many clients break them](docs/images/compliance.png) | ![Windows updates: what is missing where, with the decision](docs/images/patches.png) |
| ![The devices, PCs and servers in one list, with a preview, views and columns](docs/images/clients.png) | ![The live tab: the processes of a client](docs/images/live.png) |
| ![A report over all clients](docs/images/report.png) | ![Licences: bought against used](docs/images/licenses.png) |
| ![The block editor with its live PowerShell](docs/images/script-blocks.png) | ![The flow editor: a branch, an error path, two ends](docs/images/script-flow.png) |
| ![The versions of a package: one in test for the pilot group, one approved, installers for x64 and ARM64](docs/images/versions.png) | ![Updates: what waits for an approval, what is newer in the catalog, who is behind](docs/images/updates.png) |
| ![The store: the catalog of winget in MatHub](docs/images/store.png) | ![A program of the store with its installers per platform](docs/images/store-item.png) |
| ![A new package: from the store, an own MSI or EXE that MatHub reads, a script, winget with a fixed version](docs/images/package-new.png) | ![A client: its programs, a link to its package, what winget would update](docs/images/software.png) |
| ![A job and its runs, one failed](docs/images/job.png) | ![Rollout: computers that are installed at their next network boot](docs/images/rollout.png) |
| ![The inventory of a client: hardware, system, disks, network](docs/images/inventory.png) | ![A group by rules: a tag or a notebook name](docs/images/group.png) |
| ![The kiosk on a computer: offers by category, the state of the last run](docs/images/agent-kiosk.png) | ![A wizard of a script, shown by the agent to the person at the computer](docs/images/agent-wizard.png) |
| ![A flow with a wizard, a domain join and a restart (template)](docs/images/flow-wizard.png) | ![A sequence: domain, restart, programs, printers, updates](docs/images/sequence.png) |
| ![The offers of the kiosk in MatHub](docs/images/kiosk.png) | ![An offer of the kiosk with its preview](docs/images/kiosk-offer.png) |

<p align="center"><img src="docs/images/phone-device.png" width="300" alt="A server on a phone" /> <img src="docs/images/phone-client.png" width="300" alt="The software of a client on a phone in dark mode" /></p>

## Start

```bash
docker compose up -d          # http://localhost:4910
```

The first account that registers is the administrator. No variable is needed.

| File | Image | For |
|---|---|---|
| `docker-compose.yml` | `ghcr.io/real-ttx/mathub:latest` | Release (branch `main`) |
| `docker-compose.dev.yml` | `ghcr.io/real-ttx/mathub:nightly` | Development (branch `dev`), with pgAdmin on 4911 |
| `docker-compose.local.yml` | built from this folder | Local tests (`./scripts/redeploy.ps1`), pgAdmin 4911, PostgreSQL 4912 |

**Ports:** `4910` the pages, the API, the agents and the HTTP part of the network boot · `69/udp` the TFTP server of the network boot (in the container 4969).

**Internet:** the store loads the index of winget from `cdn.winget.microsoft.com` once a day, and the installers of a program from the addresses its
publisher names in the catalog – MatHub does, and its clients take them from MatHub (only an installer of the kind winget is downloaded by the client
itself). Nothing about your clients is sent. Without the internet the store is
empty; own packages, scripts and everything else work.

## The agent

1. **Enrollment → New key** (it is shown once).
2. On the computer, in a PowerShell **as administrator**:

   ```powershell
   & ([scriptblock]::Create((irm 'https://hub.example.com/agent/install.ps1'))) -Key 'mhk_...'
   ```

The script downloads `mathub-agent.exe` (one file, .NET inside), checks its SHA-256 and runs `mathub-agent install`: the computer is enrolled, the agent is copied
to `%ProgramFiles%\MatHub Agent` and runs as the service **MatHub Agent** (LocalSystem, restarted after a crash). Its identity lies in
`%ProgramData%\MatHub Agent` (the secret encrypted with DPAPI, the folder only for SYSTEM and the administrators).

- It calls the server every 30 seconds (`/api/agent/v1/poll`), sends its inventory every 6 hours and after every change, runs its jobs one after the other and
  reports each one. There is no open port on the client. Beside it the agent holds a request open (`/wait`), so a job starts at once and the live tab gets its answer.
- It looks for Windows updates every 12 hours (Windows Update Agent), installs what a ring or a person lets through, and asks for the restart in its tray. Where a ring
  says so it sets the policy that keeps Windows from installing by itself, and takes it back when the ring ends.
- It updates itself to the version its server offers (the image builds both), checks the download and puts the old one back when the new one does not start.
- It is listed in **Installed apps** as **MatHub Agent** (publisher, version, icon); removing it there opens its uninstall window (it asks for administrator
  rights): what goes, **Also delete my data** (off: the settings in `%ProgramData%\MatHub Agent` stay) and **Uninstall**. Without a window:
  `mathub-agent uninstall --quiet [--delete-data]`. `mathub-agent install --quiet --url <server> --code <key>` is the same as `--server` / `--key`; exit code 0 when
  it worked, else the message on the error output and in `setup.log` of the data folder. `mathub-agent inventory` shows what it would send.
- **The tray and the kiosk**: the install puts **MatHub Kiosk** into the start menu and starts `mathub-agent tray` for everybody who is signed in and at every
  sign-in (the autostart value **MatHub Agent Tray**, a symbol beside the clock). Its dot and its tooltip say the state (green running, amber waiting for an approval or for the server, red
  stopped, grey not set up), which it reads from the status channel `mathub-agent-status` of the service (never a secret); a left click opens the kiosk, the menu
  has the version, the state, **Open MatHub Kiosk**, **Info …**, the service (start, stop, restart, with administrator rights) and **Quit** (it ends the tray,
  not the service). The tray shows the dialogs of scripts; the tray and the kiosk talk to the service through a local named pipe, so the person's process never sees the secret of
  the agent, and the service asks the server. A script shows a dialog with `mathub-agent ask` (the visual editors write that for you).
- The secrets a script names reach it as environment variables of its own process (`MATHUB_SECRET_NAME`, in PowerShell `Get-MatHubSecret 'NAME'`), and
  every place of their values in the output becomes `***`.

The protocol is one source file for both sides: [`src/MatHub.Shared/AgentProtocol.cs`](src/MatHub.Shared/AgentProtocol.cs).

## The network boot

1. **DHCP**: option 66 (next-server) = the address of MatHub, option 67 = `ipxe.efi` (UEFI) or `undionly.kpxe` (BIOS). MatHub's boot loaders are iPXE with
   MatHub's script built in; they load `mathub.ipxe` over TFTP and ask MatHub over HTTP what to boot.
2. **Boot image**: Windows PE from the Windows ISO (`sources\boot.wim`, `boot\bcd` as `BCD`, `boot\boot.sdi`).
3. **Profile**: the share with the contents of the ISO (`setup.exe`), the edition, language, time zone, the administrator's password, the group of the new client.
4. **Task**: MAC address + computer name + profile. At the next network boot the computer installs itself; the next boots go to its disk, and the task is
   done when the agent of the new installation enrolls – or when the installer opens `{done}` (Linux: `wget -O- {done}` at the end of the answer file).

**Rollout → Setting up** shows what the network needs and whether the TFTP server listens. Use an account for the share that may read and run its files, but not change them (on Samba or a NAS: `acl allow execute always = yes`, else `setup.exe` ends with "Access is denied").

- **Secure Boot**: MatHub's iPXE and wimboot are built from source (pinned releases) and not signed by Microsoft. Switch Secure Boot off for the installation,
  or chain a signed iPXE shim that loads `autoexec.ipxe` from MatHub.
- A task that booted and never finished stops serving its files (the passwords) after 12 hours.
- **Back up `/data` with the database**: `/data/keys` decrypts the passwords of the profiles and the secrets. Without it MatHub refuses to install a computer
  (no empty administrator password) – set the passwords again.

## Mattiverse

MatHub speaks the platform contract of the Mat family (MatDesign `docs/PLATFORM.md`, contract 2, MatPlatform 2.6): `/api`, `/api/health`, `/api/state`,
`/api/configure`, `/api/actions`, a launcher and two widgets for a shell. Everything is optional:

| Variable | What it does |
|---|---|
| `MAT_PUBLIC_URL` | The public address (the agents and mails use it); fixed on Administration → System while set |
| `MATIDENTITY_*` | Sign-in through **MatIdentity**; the claim `role` names a role (`admin`, `technician`, `operator`, `viewer`), `entitlements` add permissions |
| `MATSMTP_*` | Mail through **MatSMTP** |
| `MAT_API_KEY`, `MAT_FRAME_ANCESTORS` | The key of the platform API, the origins that may show MatHub in a frame |
| `MAT_TRUSTED_PROXIES` | The networks of the reverse proxies whose `X-Forwarded-*` headers count (comma separated); without it: the machine itself and the private networks |

## Development

```bash
dotnet build MatHub.slnx                      # 0 warnings, 0 errors
dotnet test                                   # MATHUB_TEST_DB=Host=localhost;Port=4912;Username=mathub;Password=mathub;Database=postgres for the database tests
./scripts/redeploy.ps1                        # rebuild the container and start the local stack (-Clean: empty data)
```

Versions: `<major>.<minor>.<build>-<date>` on `main`, `nightly-<build>-<date>` on `dev`, `local-<date>` everywhere else (`Directory.Build.props`;
`.github/workflows/build.yml` builds, tests and pushes the image). More in [CLAUDE.md](CLAUDE.md).

---

<sub>MatHub · part of the Mat family · made by Matthias Schmoldt</sub>
