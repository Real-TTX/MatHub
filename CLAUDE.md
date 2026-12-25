# CLAUDE.md

Guidance for working in this repository. Keep it in sync with the code: update it whenever architecture, interfaces or conventions change.

## What MatHub is

Client management (an alternative to ACMP, without copying its concept): a **Windows agent** on every computer reports inventory and software and runs jobs;
MatHub installs, updates and removes **software** (winget, MSI, EXE, scripts; **assignments** to groups are kept true by a planner; **updates** with one click),
runs **scripts** (code editor, **block editor**, **flow editor**: the visual ones share one catalog of actions and compile to PowerShell on the server; dialogs
and wizards for the person at the computer, **secrets** for passwords), chains them in **sequences** (one job, step by step, across restarts), offers them in the
**kiosk** of the agent (people start them themselves), installs computers over the
**network** (TFTP + iPXE built in, Windows PE through wimboot with an answer file MatHub writes, Linux, own iPXE scripts), keeps **Windows updates** (rings, approvals,
maintenance windows) and **compliance** (rules, findings, repair, alerts), counts **licences**, writes **reports**, looks at a computer **live** and has **roles** with permissions for
all clients or for groups. A client is a **device with abilities** – PC, server or domain controller, the same pages for all: shut down and wake, remote desktop and help
(shown by **MatGate**), who is signed in, roles and features, Docker, Hyper-V, terminal servers, IIS, shares, Active Directory, DNS, DHCP, certificates. What the agent reports
decides which tabs and buttons are there; never a "server area". Part of the Mat family on **MatPlatform 2.6** (MatDesign `docs/PLATFORM.md`): consumes `identity.oidc` (MatIdentity) and `mail.smtp`
(MatSMTP), both optional; contributes the launcher MatHub and two admin widgets; declares the roles `admin`, `technician`, `operator`, `viewer` and its
permissions, so MatIdentity can give them.

Stack: ASP.NET Core on **.NET 10**, C#, **Razor Pages**, EF Core + **PostgreSQL**, the **MatUi** toolkit of MatDesign (`wwwroot/matui`, release 0.20, copied:
never edit by hand), plain JavaScript without a build step. The agent: .NET 10 Worker Service for Windows, one self-contained file. Docker-first. Web port
**4910** (pgAdmin 4911, local Postgres 4912), TFTP 4969/udp in the container (69 outside). UI languages: English and German (`Resources/Texts/*.json`).
Accent: amber `#b45309` (white text 5.0:1) – not yet in MatDesign's registry (`AppRegistry.cs`, `matui.apps.css`): add it there.
The look is `airy` (`data-look` on `<html>` in every layout, MatDesign rule COLOR-12), the density `compact` (`data-density` in `_Layout`); the menu folds to icons.

## Build / run / test

- **Build:** `dotnet build MatHub.slnx` (SDK 10, `global.json`). Expected: 0 warnings, 0 errors. The agent (`net10.0-windows`) builds on Linux too (`EnableWindowsTargeting`).
- **Tests:** `dotnet test`. Database tests run when `MATHUB_TEST_DB` is set (an administrator connection string, e.g.
  `Host=localhost;Port=4912;Username=mathub;Password=mathub;Database=postgres` while the local stack runs); each test makes and drops a database of its own
  (made one at a time, two test classes in parallel, long timeouts: a PostgreSQL in Docker under load times out otherwise).
  `TextCatalogTests` checks every key of the code and the scripts in both languages; `ScriptTests` the compiler; `BootTests` the answer file and the iPXE scripts;
  `AgentTests` the winget tables (the agent's `Winget.cs` and `ProcessRunner.cs` are compiled into the tests); `HubTests` enrollment, jobs, roles, the planner;
  `EnterpriseTests` compliance, windows, rings, the second factor (RFC 6238), reports, licences, and that each is closed without its permission.
- **The agent on a real Windows** (`tests/windows/agent.mjs`, job `windows-agent` of build.yml, by hand: `gh workflow run build.yml --ref <branch> -f windows=true`): server and agent on
  throwaway machines of GitHub – `live` (processes, services, messages, crash, self-update, uninstall), `updates` (one update, the question before a restart) and `ring` (a ring installs by itself).
  `devices` (tests/windows/devices.mjs: second factor, roles, IIS, DNS, DHCP, shares, certificates, sessions, the tunnel of a remote desktop, help), `server` (tests/windows/server.mjs: a Windows Server in the Hyper-V
  of the runner with an agent of its own: Hyper-V and its screen, a role with a checkpoint and a restart, terminal server, domain controller, Active Directory, shut down and start) and `docker` (images, stacks, containers, installing the
  engine) do the same for everything of `Services/Devices` on a Windows Server 2025; one part alone: `-f part=devices`. Run them after every change to `Services/Devices/Scripts`.
  Run it after every change to `src/MatHub.Agent`. A restart is taken back there (`shutdown /a`). The script refuses to run anywhere else.
- **Real restarts** (`tests/windows/restart.mjs`, job `windows-vm`, `-f vm=true`, up to three hours): a Windows 11 (evaluation version of Microsoft, loaded per run, never kept) in QEMU on a runner
  of GitHub, a normal user signed in: a job that restarts, a sequence across a restart, a ring with the big update of the month and its question, a power cut. `vm/cd` is the CD with the answers;
  `vm/cd/root/vm/channel.ps1` runs what the test asks for, as SYSTEM and as the person; when it stays silent, `why.ps1` puts the reason on a picture (`why.png`).
- **Network boot** (`tests/windows/pxe.mjs`, job `pxe`, `-f pxe=both`, or one half: `windows`, `linux`): `pxe.sh` builds a network of its own (dnsmasq as the page "Setting up" says, a share with the files of Windows, MatHub's
  container), empty computers in QEMU boot from it: `windows` (UEFI, Windows PE, the setup from the share, the agent enrolls) and `linux` (BIOS, Debian with a preseed; a computer without a task goes to
  its disk). Run it after every change to `Services/Rollout`, `netboot/` or the loaders in the Dockerfile. `common.mjs` = the checks and what a person does in MatHub, `machine.mjs` = a computer in QEMU.
  Both need the disk and the memory of a runner: never on the developer's computer or a server of ours.
- **Devices without devices**: `node tests/ui/fleet.mjs <address> <enrollment key>` enrolls nine invented devices (PCs, servers, a domain controller) that answer like real agents, for looking at every page
  of `Pages/Devices` and the tabs; `FLEET_RDP=host:port` lets their remote desktop end there (the tunnel with a real MatGate).
- **Run / test the app: always rebuild the container** (`./scripts/redeploy.ps1`, `-Clean` for empty volumes). CSS, JS and cshtml are baked into the image.
- **Test account (always):** `admin@example.com` / `Start12345` – the first account of a fresh stack (it becomes the administrator).
- **The agent's windows** can be tested as a normal user too: `mathub-agent run` and `mathub-agent tray --auto --snapshot <folder>` with the same
  `MATHUB_AGENT_DATA` (it names the pipe), `kiosk --snapshot file.png`; `MATHUB_AGENT_LANGUAGE=de|en`, `MATHUB_AGENT_COMPUTER` (the name in the pictures).
  Never run a script with a restart, a rename or a domain join on the developer's computer, and **switch every ring off before a real agent enrolls there**
  (a ring installs updates and restarts).
- **Real tests are end to end** in a browser (Playwright's own headless shell via `__launchTarget()`) – and with the real agent: `MATHUB_AGENT_DATA=<folder>`
  lets a normal user run `mathub-agent enroll --server http://localhost:4910 --key …` and `mathub-agent run` without installing the service. Never put the
  inventory of a real computer into the docs: the screenshots use generic clients sent through the agent API.
- **Migrations:** `dotnet ef migrations add <Name> -p src/MatHub -o Data/Migrations` (local tool in `dotnet-tools.json`). Applied at start-up.
- **MatPlatform:** `node ../MatDesign/tools/matplatform-copy.js src/MatHub` (never edit `MatPlatform/` here).
- **Logo:** `node tools/logo.js` writes every SVG level (mark, word marks, favicon, maskable, mono, the sprite glyph); `tools/logo-png.js` renders the PNGs (Edge).
- Write files with the editor tools, not with shell heredocs (apostrophes and backslashes get mangled). A node script that patches a file: `s.replace(a, () => b)`
  – with a string as the replacement, `$$`, `$'` and `$&` in C#/PowerShell text are read as patterns (it once doubled half of ScriptSteps.cs).

## Map

```
src/MatHub.Shared/AgentProtocol.cs   THE protocol of server and agent (DTOs, job kinds, headers), compiled into both projects
src/MatHub
  Program.cs                 composition root: services, cookie auth (+ MatIdentity), rate limits (signin 10/min, enroll 60/min), static files, endpoints
  Infrastructure.cs          HealthCheck (--healthcheck), Database (migrate with retry, seed the built-in roles), SecurityHeaders (CSP), MaintenanceService (hourly), EmptyStringBinderProvider
  Data/                      Entities.cs (User, UserSession, AccessRole(+Group), Client, ClientSoftware, ClientGroup(+Member), EnrollmentKey, Script, Package, PackageVersion, PackageInstaller, PackageAssignment, ClientPackage, CatalogPackage,
                             Job, JobRun, Patch, ClientPatch, PatchRing, MaintenanceWindow, ComplianceRule, Finding, License, Report, SavedView, DailyFigure, Secret, Sequence, KioskItem, BootImage, RolloutProfile, BootDevice, RolloutTask, Activity, SystemSetting), AppDbContext.cs, Migrations/
  Services/Access/           Permission (the keys: clients-view …), Actor (who acts: permissions + reach), AccessRules (Clients/Groups the actor reaches), RoleService (+ seed)
  Services/Clients/          ClientService, GroupService (rules: one or more conditions, all or any; members of dynamic groups are computed into ClientGroupMember), EnrollmentService (keys, enroll, hashes)
  Services/Clients/          also ClientColumns (the columns of the list), ClientPreview (the pane beside it, the address of the remote access), SavedViews
  Services/Devices/          DeviceService (THE way to a device: OpenAsync = permission, reach, protection, second factor; ReadAsync = a question, DoAsync = a change), DeviceAreas (what each tab asks), DeviceActions (the list
                             of every change: its script, fields, permission, live or job), DeviceForms (the forms of those changes), DeviceModels (the answers), DeviceScripts + Scripts/*.ps1 (built into
                             the server: a new question needs no new agent), DeviceState (capabilities, sessions, load: what the agents say), DeviceSessions, DeviceHints, PowerService (shut down, restart,
                             sleep, wake through a neighbour), FeatureService (roles: preview, then a job), ConnectService (hands over to MatGate), TunnelRelay (/api/tunnel ↔ /api/agent/v1/tunnel), DeviceEndpoints (/live/devices/*)
  Services/Security/         PatchService (what agents report → Patch/ClientPatch, decisions, rings: the first that matches; PlanAsync makes the jobs), MaintenanceWindows (hold back the origins planner,
                             patch and compliance only; never the work of a person, never a computer enrolled today), ComplianceService (Check = one rule against ComplianceFacts: true, false, null =
                             unknown and never a finding; EvaluateAsync, RepairAsync: at most once a day), ManagementService (the round of the planner over all of it, alerts, DailyFigure)
  Services/Licenses/         LicenseService (counts computers, not programs; the key with DataProtection, a look at it is logged)
  Services/Reports/          ReportService (columns per kind, conditions, schedules at 06:00), TableFile (XLSX and CSV by hand; a cell never becomes a formula)
  Services/Auth/             TwoFactorService (TOTP, recovery codes as hashes, a code is good once), TwoFactorGate (the installation asks everybody for it)
  Services/Agent/            LiveService (POST /live/clients/{id}/{kind}, permission clients-remote) over AgentLine (the open /wait of an agent, in memory: one instance of MatHub); AgentEndpoints (/api/agent/v1/*, /agent/mathub-agent.exe, /agent/install.ps1), AgentFiles (the agent of the image, its SHA, the install script), InventoryService
  Services/Jobs/             JobService (jobs: a copy of what runs in Payload, of a sequence in Steps; runs, what the agent takes – with the secrets its script names –
                             and reports, lost runs, the state for the kiosk), SequenceService (sequences: steps, the copy a job gets)
  Services/Kiosk/            KioskService (offers for all clients or groups; the live offer for an agent; a start = a job for that client, origin "kiosk")
  Services/Packages/         PackageService (what a package is, assignments, detection), PackageVersions (versions New/Testing/Approved/Retired, installers per platform,
                             the AgentJob of a version with its Alternatives per platform), PackageFiles (/data/packages/{package}/{installer}/, staging of the assistant),
                             InstallerAnalysis (MSI: Property table via OpenMcdf; EXE: setup marks, PE machine), WingetCatalog (the store: index of winget → CatalogPackage,
                             manifests, icons, add, prepare new versions), UpdateService (what waits, what is newer, who is behind; unmanaged updates only shown)
  Services/Deployments/      Planner (+ PlannerService, every minute, one round at a time): makes the assignments true per package and client (a removal wins over
                             an install), waits for the next inventory, never tries the same version again when a run worked but the detection does not find it
                             (ClientPackage: what MatHub did last per client and package; also the "installed" of packages without detection)
  Services/Scripts/          ScriptBlocks (THE catalog of actions + the compilers of blocks and flows, the prelude: $MatHubVars, Invoke-MatHubDialog, Get-MatHubSecret;
                             BlocksToFlow), ScriptSteps (the PowerShell of each action and check; dialogs as UiDialog JSON), ScriptTemplates, ScriptService,
                             ScriptFiles (ScriptFileStore /data/scripts/{id}/, ScriptFileService: uploads, the files of a job, AllowedAsync), SecretService (DataProtection; ResolveAsync for a run), ScriptTester (a test from the editor on the person's computer, User.TestClientId;
                             trial runs: CompileBlocks/CompileFlow(dryRun) say what an action would do – DryRunSafe runs as it is – code is only parsed),
                             ScriptEndpoints (/live/scripts/compile, /live/scripts/{id}/test, /live/runs/{id})
  Services/Rollout/          RolloutService (images, profiles, tasks, devices), BootService (iPXE scripts, winpeshl.ini, mathub-setup.cmd, autounattend.xml; for wimboot a file's name stands behind its address, for a Linux initrd before it: `--name`; every way to the disk ends with `exit 1`, else a UEFI firmware shows its menu; the answer file switches the built-in administrator on and skips the OOBE, else Windows 11 asks for a name), BootEndpoints (/boot/*;
                             `/boot/task/{token}/done` = `{done}` in an answer file: a computer without an agent says that it is ready, CompleteAsync),
                             TftpServer (+ TftpServerInfo), NetbootFiles (bundled loaders in /app/netboot, own ones and images in /data/netboot)
  Services/                  ActivityLog, SearchService (/live/search), InstanceService (numbers, settings, housekeeping), MenuService, JobUi, Ui, ListModels, Dates …
  MatPlatform/               copy of the shared package (MatDesign, 2.6). Never edit here.
  Platform/                  MatHubPlatform (definition, state, settings, actions, health), MatHubIdentityUsers
  Controls/                  ONE code base per control: <mh-field>, <mh-buttons>, <mh-table>, <mh-tabs>/<mh-tab>, <mh-stats>/<mh-stat> (a row of numbers)
  Pages/                     Index (landing; _Dashboard = the overview), Clients/ (list with preview, views and columns; tabs General, Security, Patches, Inventory, Software, Jobs, Live, Activity; Area = the tab of an ability, its piece comes with ?handler=Part from Areas/_*.cshtml; Act = the form of a change;
                             Connect, Help, Screen, Sessions), Devices/ (Sessions, Docker and Hyper-V over all devices, Power, Message), Groups/, Enrollment/, Packages/ (Index, New = the assistant, Edit = General, Versions, Assignments), Store/ (Index, Item),
                             Updates/, Patches/ (updates, rings, windows), Compliance/, Licenses/, Reports/ (Index, View, Edit), Account/TwoFactor, Scripts/ (Edit = General + templates, Code = the editor of its kind, Files), Secrets/, Sequences/ (+ _Step), Kiosk/, Jobs/ (Index, New = now or later, Detail, Run), Groups/_Condition (a row of a rule), Rollout/ (Index = tasks, TaskEdit, Devices,
                             Profiles/ProfileEdit, Images/ImageEdit, Setup), Admin/ (Users, Roles, Connections, Activity, System), Account/, Search, About
  wwwroot/js/                editors.js (code editor with toolbar/search/snippets, block editor, flow editor with zoom; the searchable palette, the field editor of dialogs),
                             scripttest.js (the test card of the editor), sequence.js (the steps of a sequence), kiosk.js (the preview of an offer), conditions.js (the rows of a group rule and of a report), client-live.js (the live tab), device.js (tabs of a device, actions, load, features, screen of a VM), live.js (refreshes running jobs), util.js, offline.js, pwa.js, zone.js, autosubmit.js
  wwwroot/css/               app.css (accent, shell), hub.css (the views of MatHub, prefix mh-)
src/MatHub.Agent             Program (commands), Setup (install/enroll/uninstall, sc.exe, the entry in Installed apps, setup.log; Refresh at each start of the service), AgentWorker (the loop),
                             AgentClient (HTTP), JobRunner (scripts, winget, MSI, EXE), Inventory (CIM through Windows PowerShell + registry + winget), Protection (antivirus, firewall, BitLocker, TPM, administrators), WindowsUpdate (scan, install, the policy, the
                             restart that asks), Capabilities (what the device can do), LoadMeter, Desktops (sessions: list, sign out, message, start a program in one), Power, Remote (its side of the tunnel, QuickDesk), LiveWorker (the open /wait: processes, services, events, console, message; beside the jobs), Winget (locate as SYSTEM, read its tables),
                             Updater (self-update, apply-update), AgentConfig (DPAPI, ACL), AgentInfo (names of AGENT-01, version and channel, folders, pipe names),
                             AgentStatus (conditions, the four tray states, the snapshot, AgentStatusBoard), StatusPipe (the status channel `mathub-agent-status`), InstalledApp (the values of the entry),
                             UiBroker (the named pipe of the service: kiosk, dialogs; AgentSignal wakes the loop; UiPipe = the client, `ask`; PipeTrust: the pipe must belong to SYSTEM or the administrators)
                             a console program with windows: tray, kiosk and the uninstall window leave a console of their own (UiApp.LeaveOwnConsole, consoleAllocationPolicy in app.manifest),
                             Sessions (the service starts the tray in the session of everybody who is signed in: after an installation and after an update)
  src/MatHub.Agent/MatDesktop  a COPY of MatDesktop's tokens (MatTokens.g.cs, MatColor.cs, MatPalette.cs + matdesktop.version): never edit, copy again
  src/MatHub.Agent/Ui        WinForms in the session of the person: TrayApp (`tray`: the dot of the state, the menu of TrayMenuModel, Info, the service, Quit, the dialog loop), TrayIcons,
                             AgentWindows (AgentWindow = the chrome of AGENT-05, InfoWindow, UninstallWindow), KioskWindow (`kiosk`), DialogWindow (message, question, form/wizard),
                             ProgressWindow, Theme (colours from MatPalette, Segoe UI Variable / Fluent Icons), UiText (de/en). `--snapshot <png|folder>` + `--auto` draw them without
                             showing (tests, docs): `tray` writes info.png, menu.png and tray-<state>.png too, `uninstall --snapshot file.png` the uninstall window
netboot/mathub-embed.ipxe    the script built into MatHub's iPXE (Dockerfile stage netboot)
tests/MatHub.Tests           unit + database tests
tools/                       logo.js, logo-png.js
```

## Conventions

**Database (PostgreSQL)**: tables PascalCase and singular, key always `Id` BIGINT, every record has `CreateDate/CreateUserId/UpdateDate/UpdateUserId` (filled by
`AppDbContext.SaveChanges`), `UpdateState` (0 deleted, 1 created, 2 updated) for soft delete. A `Token` (uuid) where a key is a secret or an address
(`UserSession.Token`, `Client.Token`, `RolloutTask.Token`); secrets only as hashes (`Client.SecretHash`, `EnrollmentKey.KeyHash`) or encrypted with DataProtection
(the passwords of rollout profiles).

**Security / permissions**: the business layer is static classes that take an `Actor` and check it in every function (permission + reach); a page only hides
what the actor may not do. Something an actor does not reach answers 404 (`Outcome.Denied`). Administrators may do everything; users have one `AccessRole`
(permissions, all clients or groups) plus what MatIdentity adds (`User.IdentityPermissions`). The agent API has no cookie: `X-MatHub-Client` + `X-MatHub-Key`,
compared in constant time; a removed client gets 401, a switched-off one 403. Script values of the visual editors become single-quoted PowerShell strings
(`ScriptBlocks.Quote`, also the typographic quotes); `{{name}}` in a value becomes `[string]$MatHubVars['name']` (names are letters, digits, _), `./name` a file of the script (`Join-Path $MatHubFiles`, the folder the agent runs the script in: `MATHUB_FILES`), `%VAR%` is expanded on the computer – every expression is in parentheses (an argument of a command); only the
block "PowerShell" and the check "PowerShell is true" are code by intent. A new action: an entry in `ScriptBlocks.Types`, its PowerShell in `ScriptSteps`, its
texts (`Blocks.Type/Hint/Field/Option.*`); `ScriptTests` compiles every action. Secrets reach only the run whose script names them (`SecretsIn`), as
environment variables; the agent masks their values; a trial run (origin "trial") gets none. The kiosk pipe: local users only (NETWORK denied); the kiosk
ops for every signed-in user (it offers what the kiosk shows anyway, the name logged is the caller's), `ask` (a dialog) only from SYSTEM or an administrator,
a dialog is answered only by the user it was shown to (clients connect with Identification); the service creates it first, clients check who
owns the pipe (never by opening the process of the service: a normal user may not, and would see no message and no kiosk). A role limited to groups cannot widen its reach: no changes to the kind or rules of a group, to keys of other groups, to scripts/sequences the
kiosk offers beyond its reach (`KioskService.OfferedBeyondAsync`), no rollout of a MAC it does not reach. Re-enrollment by machine id while the agent still
calls makes the client wait for an approval; a rollout takes over the client of its MAC. Forwarded headers only from `MAT_TRUSTED_PROXIES` (default: loopback
and private networks). A culture set inside an async method is gone when it returns: return it and set it in the caller. The files of a rollout task are served only while it runs,
behind its random token; its share password is in `mathub-setup.cmd` (say so: a read-only account).

**Devices**: nothing a person typed becomes code: the values travel as base64 of JSON and are `$p` in the script (never put them into the text of a script; a text for a `-Filter` or a native
program is checked first, `common.ps1`). An error for the person is `throw 'mathub:<key>'`, translated by the server (`Device.Reason.<key>`; a job brings the words along). A new change = an entry in `DeviceActions`, its case in
`<area>.do.ps1`, its form in `DeviceForms`, the texts, a check in `devices.mjs`. What takes long or restarts is a job, the rest runs live and is in the activity log. Roles, remote desktop, the directory and everything on a
**protected** device need the **second factor** of the person. What is protected says one rule, `AccessRules.Open`/`Guarded` (set apart by a person, a domain controller, the Hyper-V host a protected machine
runs on: `DeviceState.MarkHostsAsync`, a server whose agent has not said yet what it is); whatever makes something happen on a device – a job, a test of a script, a rollout, a change of its groups – goes through `AccessRules.Workable` and
`NeedsFactorAsync` (or `DeviceService.OpenAsync`), never through `AccessRules.Clients` alone (that is for looking). What was arranged earlier (assignments, repairs, the kiosk) runs as `Actor.Arranged` and leaves protected devices alone: whoever changes the
script or the package later need not be allowed there; only the rings of Windows updates reach them. SYSTEM starts programs only from the places of their installers and compose only with a file MatHub keeps (a label of a container is no source). Passwords (reset, PFX) go live only, never into a job or the log. The route value is called `section`: `area` belongs to Razor
Pages. MatGate gets a ticket without a password (`POST /api/handoff`, key `mgh_…` in the settings, encrypted); its relay address is good for one device and a working day, and only while the person may still connect; QuickDesk is only taken from the address of
MatGate in the settings.

**Software**: a package is the software, its versions carry installers per platform; only an approved version is distributed (a version in test to the
pilot group of the package, and by a job of a person to the computers they choose: Jobs/New offers it as `package@version`, `JobVersionChoice`); new versions
of the catalog are prepared, never approved by MatHub itself (the user's decision); no path may install a New or Retired version (`JobService.VersionForAsync`;
an uninstall may take a Retired one) (no winget upgrade as a job or a step any more – the enum stays for old jobs). Versions are compared like winget (`WingetCatalog.CompareVersions`);
"latest" (packages from before the versions) is no version: installed is enough (`PackageVersions.Comparable`).

**Agent**: polling plus one request held open (no open port on the client); jobs one after the other; scripts as files in the agent's own folder (deleted after the run); winget as
SYSTEM from the folder of the App Installer, its tables read by header positions (any language); the version is the server's build (`agent.version` next to
the exe in the image), the agent follows it up or down.

**Agent and the desktop rules of MatDesign** (`docs/DESKTOP.md` there; DESK, TRAY, SETUP, AGENT): the tray and its windows stay WinForms (AGENT-05) and take their
colours from the tokens: `src/MatHub.Agent/MatDesktop` is a copy (`node ../MatDesign/tools/matdesktop-copy.js src/MatHub.Agent --tokens-only`; a test fails when a
file of it was edited), `Theme` reads `MatPalette.For("#b45309", dark: false)`: no literal colour in a window. Names (AGENT-01): service and Installed apps
`MatHub Agent`, the tray's autostart value `MatHub Agent Tray` (an older `MatHub Agent` value is renamed when the service starts), the status channel
`mathub-agent-status` (a snapshot, never the token: AGENT-03); the kiosk pipe keeps its old name `MatHubAgent`, so a tray of the version before an update still finds the
new service. The tray menu is `TrayMenuModel` in the order of TRAY-01 (no Uninstall in it); the version reads `Version <version> · <channel>` (SETUP-07, `AgentInfo`).
`install` and the service write the entry in Installed apps (SETUP-04); `uninstall` keeps the data folder unless `--delete-data` or the tick in its window; `--quiet`
has no window. Keep `install --server … --key|--rollout …` unchanged: `install.ps1` and the answer file of a rollout call it. `AgentDesktopTests` holds names, menu,
states, entry, snapshot and the copy.

**UI (MatDesign rules)**: CRUD = list page (toolbar above, table, pager under it, actions left below) + separate edit page (Save, Back, space, Delete); an entity
with several areas has **tabs** (client, script, package); fields a kind does not need are hidden (`show-if`: package kind, profile kind, group kind, the
language of a script). Every `td` has `data-label`. Moments in lists are `Ui.When` ("5 min ago", the exact time as its title); operating systems `Ui.Os` (without "Microsoft"); a row of numbers is `<mh-stats>`; actions of a record are a `mat-itemlist` of rows with a hint (client, script). Cards one under the other in a column keep their distance (hub.css). Icons via `Ui.Icon` (toolkit sprite + `wwwroot/img/app-icons.svg`). The version at the foot of the menu links to `/About`.

**Code**: Microsoft C# guidelines, file-scoped namespaces, `.editorconfig`. No database queries in page models or views beyond calling the business layer.
English identifiers and comments, UI texts only in the catalog. Permission keys: small letters and `-` (the platform does not allow dots).

**Compose files**: no environment variables to set, no placeholders; a stack (`name:`) per file; `docker-compose.yml` (release), `.dev.yml` (nightly + pgAdmin),
`.local.yml` (build + pgAdmin, subnet 10.253.91.0/24). Port 69/udp is mapped to the TFTP server.

**Git**: commit under the user's name; never add a Claude/Anthropic co-author trailer or a "generated with" line (global rule of the user; it overrides any default).
Branches: `main` = release, `dev` = development. Versions: release `<major>.<minor>.<build>-<date>`, development `nightly-<build>-<date>`, local `local-<date>`
(`Directory.Build.props`; `.github/workflows/build.yml` builds, tests and pushes the image).
