// The protocol between the MatHub server and its agent (version 1). One source file, compiled into both projects (MatHub and MatHub.Agent), so the two
// never disagree. New fields are always optional: an older agent and a newer server (and the other way round) keep working.
//
//   POST /api/agent/v1/enroll                 EnrollRequest      -> EnrollResponse        (anonymous: the enrollment key or the token of a rollout)
//   POST /api/agent/v1/poll                   PollRequest        -> PollResponse          (headers X-MatHub-Client + X-MatHub-Key)
//   POST /api/agent/v1/runs/{runId}/result    RunResult          -> 204
//   POST /api/agent/v1/inventory              InventoryReport    -> 204
//   GET  /api/agent/v1/packages/{id}/file     the installer of a package
//   GET  /api/agent/v1/kiosk                  -> KioskOffer            (the offers of the kiosk, asked live when it opens)
//   POST /api/agent/v1/kiosk/{id}/start       KioskStart         -> KioskStarted
//   GET  /api/agent/v1/runs/{runId}           -> RunState              (a run the kiosk started)
//   GET  /api/agent/v1/files/{id}             a file of a script that runs
//   POST /api/agent/v1/patches                PatchReport        -> 204                   (what Windows Update offers and what was installed)
//   GET  /api/agent/v1/wait?seconds=25        -> WaitResponse          (held open until there is work: jobs start at once, live requests are answered)
//   POST /api/agent/v1/live/{id}              LiveAnswer         -> 204
//   GET  /api/agent/v1/tunnel/{id}            WebSocket                               (a connection of a remote desktop: the bytes between the server and a port of this computer)
//   GET  /api/agent/v1/help/{id}/file         the program that shows the screen of a person who asked for help
//   GET  /agent/mathub-agent.exe              the agent itself (anonymous); /agent/install.ps1 installs it
namespace MatHub.Protocol;

public static class AgentHeaders
{
    public const string Client = "X-MatHub-Client";
    public const string Key = "X-MatHub-Key";
}

public sealed record EnrollRequest
{
    /// <summary>An enrollment key (<c>mhk_…</c>).</summary>
    public string? Key { get; init; }

    /// <summary>The token of a rollout task: the installation of a computer enrolls itself with it.</summary>
    public string? RolloutToken { get; init; }

    public string HostName { get; init; } = string.Empty;

    /// <summary>A hash of the MachineGuid: a reinstall of the agent finds its client again.</summary>
    public string? MachineId { get; init; }

    public string? OperatingSystem { get; init; }

    public string? AgentVersion { get; init; }
}

public sealed record EnrollResponse
{
    public string ClientToken { get; init; } = string.Empty;

    /// <summary>The secret of the agent: shown once, the server keeps only its hash.</summary>
    public string Secret { get; init; } = string.Empty;

    public string ClientName { get; init; } = string.Empty;

    /// <summary>The client waits for an approval in MatHub.</summary>
    public bool Pending { get; init; }
}

public sealed record PollRequest
{
    public string? AgentVersion { get; init; }

    public string? HostName { get; init; }

    public string? LastUser { get; init; }

    public DateTime? BootTime { get; init; }

    /// <summary>What the last self-update did (shown on the page of the client).</summary>
    public string? UpdateStatus { get; init; }

    /// <summary>How busy the computer is (the average since the last call); null: an older agent.</summary>
    public LoadInfo? Load { get; init; }

    /// <summary>Who is signed in, also disconnected; null: an older agent or it could not be read.</summary>
    public IReadOnlyList<SessionInfo>? Sessions { get; init; }
}

public sealed record PollResponse
{
    /// <summary>active, pending.</summary>
    public string Status { get; init; } = "active";

    public int PollSeconds { get; init; } = 30;

    /// <summary>Send an inventory now.</summary>
    public bool InventoryDue { get; init; }

    /// <summary>Ask Windows Update what is missing and send a <see cref="PatchReport"/> now.</summary>
    public bool PatchScanDue { get; init; }

    /// <summary>MatHub installs the updates of Windows: Windows does not install them by itself (null: this server does not say).</summary>
    public bool? ManageWindowsUpdate { get; init; }

    public IReadOnlyList<AgentJob> Jobs { get; init; } = [];

    /// <summary>The agent the server offers; another version than the running one is installed by the agent itself.</summary>
    public AgentRelease? Agent { get; init; }
}

public sealed record AgentRelease
{
    public string Version { get; init; } = string.Empty;

    public string Url { get; init; } = string.Empty;

    public string Sha256 { get; init; } = string.Empty;
}

public static class JobKinds
{
    /// <summary>A script (<see cref="AgentJob.Language"/>: powershell, cmd, bash).</summary>
    public const string Script = "script";

    public const string WingetInstall = "winget-install";

    /// <summary>winget upgrade of <see cref="AgentJob.Arguments"/> (an id), or of everything when it is empty.</summary>
    public const string WingetUpgrade = "winget-upgrade";

    public const string WingetUninstall = "winget-uninstall";

    /// <summary>Downloads <see cref="AgentJob.DownloadUrl"/> and runs msiexec /i … /qn.</summary>
    public const string MsiInstall = "msi-install";

    public const string MsiUninstall = "msi-uninstall";

    /// <summary>Downloads <see cref="AgentJob.DownloadUrl"/> and runs it with <see cref="AgentJob.Arguments"/>.</summary>
    public const string ExeInstall = "exe-install";

    /// <summary>Runs <see cref="AgentJob.Arguments"/> as a command line.</summary>
    public const string Command = "command";

    /// <summary>Sends an inventory.</summary>
    public const string Inventory = "inventory";

    /// <summary>Restarts the computer after one minute.</summary>
    public const string Restart = "restart";

    /// <summary>Installs the updates of Windows named in <see cref="AgentJob.Arguments"/> (update ids, comma separated) that are missing here.</summary>
    public const string PatchInstall = "patch-install";

    /// <summary>
    /// Restarts after updates: asks the person at the computer first (exit code <see cref="RestartPostponed"/> when they put it off); at once when nobody is
    /// signed in. <see cref="AgentJob.Arguments"/> = "force": no question, 15 minutes notice.
    /// </summary>
    public const string RestartAsk = "restart-ask";

    /// <summary>The exit code of <see cref="RestartAsk"/> when the person put the restart off (the run counts as done).</summary>
    public const int RestartPostponed = 1;
}

public sealed record AgentJob
{
    public long RunId { get; init; }

    public string Kind { get; init; } = JobKinds.Script;

    public string Language { get; init; } = "powershell";

    public string? Script { get; init; }

    public string? Arguments { get; init; }

    public string? DownloadUrl { get; init; }

    public string? Sha256 { get; init; }

    public string? FileName { get; init; }

    public int TimeoutSeconds { get; init; } = 600;

    /// <summary>The secrets the script names (name -> value; NAME_USER -> its user name): environment variables MATHUB_SECRET_NAME of the run, hidden in its output.</summary>
    public IReadOnlyDictionary<string, string>? Secrets { get; init; }

    /// <summary>What the job is called (the kiosk and its progress show it).</summary>
    public string? Title { get; init; }

    /// <summary>The files of the script: downloaded (and checked) into the folder it runs in, <c>MATHUB_FILES</c>.</summary>
    public IReadOnlyList<JobFile>? Files { get; init; }

    /// <summary>winget: exactly this version (<c>--version</c>); empty: the latest.</summary>
    public string? Version { get; init; }

    /// <summary>The platform of this installer: x64, x86, arm64 (null: every one). winget installs it with <c>--architecture</c>.</summary>
    public string? Architecture { get; init; }

    /// <summary>
    /// The same job for other platforms: the agent runs the one that fits its computer (arm64 → x64 → x86; a neutral one always fits). An agent that does not
    /// know them runs the job itself, which is the one for x64.
    /// </summary>
    public IReadOnlyList<AgentJob>? Alternatives { get; init; }
}

public static class Architectures
{
    public const string X64 = "x64";
    public const string X86 = "x86";
    public const string Arm64 = "arm64";

    /// <summary>The platforms that run on a computer, best first (an arm64 Windows runs x64 and x86 programs too).</summary>
    public static IReadOnlyList<string> Fitting(string computer) => computer switch
    {
        Arm64 => [Arm64, X64, X86],
        X64 => [X64, X86],
        _ => [X86],
    };

    /// <summary>The job of <paramref name="job"/> or its alternatives that fits the computer: the best platform, else a neutral one; null when none fits.</summary>
    public static AgentJob? Choose(AgentJob job, string computer)
    {
        if (job.Alternatives is not { Count: > 0 } all)
        {
            // one installer: it has to fit as well (an arm64 one on an x64 computer would only fail later with an unclear error)
            return job.Architecture is null || Fitting(computer).Contains(job.Architecture, StringComparer.OrdinalIgnoreCase) ? job : null;
        }

        foreach (var platform in Fitting(computer))
        {
            if (all.FirstOrDefault(a => string.Equals(a.Architecture, platform, StringComparison.OrdinalIgnoreCase)) is { } fit)
            {
                return fit with { RunId = job.RunId, Title = job.Title, Secrets = fit.Secrets ?? job.Secrets };
            }
        }

        return all.FirstOrDefault(a => a.Architecture is null) is { } neutral ? neutral with { RunId = job.RunId, Title = job.Title } : null;
    }
}

/// <summary>A file a script brings along (an XML, a configuration): its name in the folder of the run and where the agent downloads it.</summary>
public sealed record JobFile
{
    public string Name { get; init; } = string.Empty;

    public string Url { get; init; } = string.Empty;

    public string? Sha256 { get; init; }

    public long Size { get; init; }
}

public sealed record RunResult
{
    public bool Succeeded { get; init; }

    public int? ExitCode { get; init; }

    public string? Output { get; init; }
}

public sealed record InventoryReport
{
    public string HostName { get; init; } = string.Empty;

    public string? Domain { get; init; }

    public string? OperatingSystem { get; init; }

    public string? OsVersion { get; init; }

    public string? OsBuild { get; init; }

    public string? Architecture { get; init; }

    /// <summary>The platform of Windows the packages are chosen for: x64, x86, arm64.</summary>
    public string? Platform { get; init; }

    public string? Manufacturer { get; init; }

    public string? Model { get; init; }

    public string? SerialNumber { get; init; }

    public string? Processor { get; init; }

    public long? MemoryBytes { get; init; }

    public string? LastUser { get; init; }

    public DateTime? BootTime { get; init; }

    public string? BiosVersion { get; init; }

    public DateTime? BiosDate { get; init; }

    public int? ProcessorCores { get; init; }

    public int? ProcessorThreads { get; init; }

    /// <summary>The names of the graphics adapters.</summary>
    public IReadOnlyList<string>? Graphics { get; init; }

    public DateTime? OsInstallDate { get; init; }

    /// <summary>Secure Boot on (null: not known, e.g. a BIOS without UEFI).</summary>
    public bool? SecureBoot { get; init; }

    public IReadOnlyList<DiskInfo> Disks { get; init; } = [];

    public IReadOnlyList<NetworkInfo> Network { get; init; } = [];

    public IReadOnlyList<SoftwareInfo> Software { get; init; } = [];

    /// <summary>What winget would update (null: winget is not there or failed).</summary>
    public IReadOnlyList<WingetUpgradeInfo>? WingetUpgrades { get; init; }

    /// <summary>The installed packages winget knows by id (null: winget is not there or failed).</summary>
    public IReadOnlyList<WingetPackageInfo>? WingetInstalled { get; init; }

    /// <summary>The state of the protection of the computer (null: an older agent, or it could not be read).</summary>
    public SecurityInfo? Security { get; init; }

    public IReadOnlyList<PhysicalDiskInfo>? PhysicalDisks { get; init; }

    public BatteryInfo? Battery { get; init; }

    /// <summary>What the computer can do (null: an older agent). Tabs, buttons and menus follow it.</summary>
    public DeviceCapabilities? Capabilities { get; init; }
}

public static class DeviceKinds
{
    public const string Pc = "pc";
    public const string Server = "server";

    /// <summary>A server that holds the domain.</summary>
    public const string DomainController = "dc";
}

/// <summary>What a computer can do. Every value is optional: null = could not be read, the feature is then not offered.</summary>
public sealed record DeviceCapabilities
{
    /// <summary>One of <see cref="DeviceKinds"/>; null = could not be read (the device stays what it was).</summary>
    public string? Kind { get; init; }

    /// <summary>This Windows takes connections of a remote desktop at all (Home does not).</summary>
    public bool? RemoteDesktopHost { get; init; }

    public bool? RemoteDesktopOn { get; init; }

    public int? RemoteDesktopPort { get; init; }

    /// <summary>The installed roles of a server (the names of Windows: AD-Domain-Services, DNS, Web-Server …).</summary>
    public IReadOnlyList<string>? Roles { get; init; }

    /// <summary>The version of the Docker engine that answers; null: no Docker, or it does not run.</summary>
    public string? Docker { get; init; }

    /// <summary>Docker is installed, whether it runs or not.</summary>
    public bool? DockerInstalled { get; init; }

    /// <summary>windows or linux: the containers the engine runs now.</summary>
    public string? DockerPlatform { get; init; }

    public int? Containers { get; init; }

    /// <summary>The service of Hyper-V runs.</summary>
    public bool? HyperV { get; init; }

    public int? VirtualMachines { get; init; }

    /// <summary>The computer is a virtual machine; of Hyper-V: the name of its host.</summary>
    public bool? Virtual { get; init; }

    public string? VirtualHost { get; init; }

    /// <summary>The IPv4 networks of the computer (10.10.8.0/24): another one of the same network wakes it up.</summary>
    public IReadOnlyList<string>? Networks { get; init; }

    /// <summary>A network adapter with a cable may wake the computer up.</summary>
    public bool? WakeOnLan { get; init; }

    /// <summary>The shares people made (without the ones of Windows itself).</summary>
    public int? Shares { get; init; }

    /// <summary>Services that start with Windows and do not run (their shown names).</summary>
    public IReadOnlyList<string>? StoppedServices { get; init; }
}

/// <param name="Cpu">Percent of all cores.</param>
/// <param name="Memory">Percent of the memory in use.</param>
/// <param name="Network">Bits per second, both ways.</param>
public sealed record LoadInfo(int Cpu, int Memory, long Network);

/// <summary>A person who is signed in at a computer or on it (a remote desktop).</summary>
public sealed record SessionInfo
{
    public int Id { get; init; }

    /// <summary>DOMAIN\user.</summary>
    public string User { get; init; } = string.Empty;

    /// <summary>One of <see cref="SessionStates"/>.</summary>
    public string State { get; init; } = SessionStates.Active;

    /// <summary>The person sits at the computer itself (not a remote desktop).</summary>
    public bool Console { get; init; }

    /// <summary>The name of the computer a remote desktop comes from.</summary>
    public string? From { get; init; }

    public DateTime? Since { get; init; }

    /// <summary>Minutes without a key or the mouse (null: not known).</summary>
    public int? Idle { get; init; }

    /// <summary>The memory of the programs of the session.</summary>
    public long Memory { get; init; }
}

public static class SessionStates
{
    public const string Active = "active";
    public const string Disconnected = "disconnected";
}

/// <summary>How a computer is protected. Every value is optional: null = could not be read (a compliance rule then says "unknown", not "failed").</summary>
public sealed record SecurityInfo
{
    /// <summary>The antivirus in charge ("Microsoft Defender Antivirus").</summary>
    public string? Antivirus { get; init; }

    public bool? AntivirusOn { get; init; }

    public DateTime? SignatureDate { get; init; }

    public DateTime? LastScanDate { get; init; }

    public bool? FirewallDomain { get; init; }

    public bool? FirewallPrivate { get; init; }

    public bool? FirewallPublic { get; init; }

    /// <summary>BitLocker protects the drive of Windows.</summary>
    public bool? BitLocker { get; init; }

    public string? TpmVersion { get; init; }

    public bool? TpmReady { get; init; }

    public bool? Uac { get; init; }

    public bool? RemoteDesktop { get; init; }

    public bool? SmbV1 { get; init; }

    /// <summary>The members of the local group of the administrators.</summary>
    public IReadOnlyList<string>? LocalAdmins { get; init; }

    public bool? RebootPending { get; init; }
}

public sealed record PhysicalDiskInfo(string Name, string? Media, long SizeBytes, string? Health, string? Serial);

public sealed record BatteryInfo(long DesignCapacity, long FullCapacity, int? Cycles);

// ---- the updates of Windows ------------------------------------------------------------------------------------------------------

public static class PatchClasses
{
    public const string Security = "security";
    public const string Critical = "critical";
    public const string Definition = "definition";
    public const string Quality = "quality";
    public const string Feature = "feature";
    public const string Driver = "driver";

    public static readonly IReadOnlyList<string> All = [Security, Critical, Definition, Quality, Feature, Driver];
}

/// <summary>What Windows Update says about this computer.</summary>
public sealed record PatchReport
{
    /// <summary>False: the search failed (<see cref="Error"/>); the lists are empty then and change nothing.</summary>
    public bool Succeeded { get; init; }

    public string? Error { get; init; }

    public IReadOnlyList<PatchInfo> Missing { get; init; } = [];

    /// <summary>The latest installations (the history of Windows Update).</summary>
    public IReadOnlyList<PatchHistory> History { get; init; } = [];

    public bool RebootPending { get; init; }
}

public sealed record PatchInfo
{
    public string UpdateId { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    /// <summary>KB5012345.</summary>
    public string? Kb { get; init; }

    /// <summary>critical, important, moderate, low (of Microsoft; null: none given).</summary>
    public string? Severity { get; init; }

    /// <summary>One of <see cref="PatchClasses"/>.</summary>
    public string Class { get; init; } = PatchClasses.Quality;

    public long SizeBytes { get; init; }

    public DateTime? Released { get; init; }

    public string? Url { get; init; }
}

public sealed record PatchHistory(string UpdateId, string Title, string? Kb, DateTime Date, bool Succeeded, string? Error);

// ---- live: what somebody looks at or does on a computer right now ------------------------------------------------------------------

public static class LiveKinds
{
    public const string Processes = "processes";
    public const string KillProcess = "process-kill";
    public const string Services = "services";
    public const string StartService = "service-start";
    public const string StopService = "service-stop";
    public const string RestartService = "service-restart";
    public const string Events = "events";
    public const string Console = "console";
    public const string Message = "message";

    /// <summary>What the page of a person asks for itself. The kinds below are asked by the business layer only.</summary>
    public static readonly IReadOnlyList<string> All = [Processes, KillProcess, Services, StartService, StopService, RestartService, Events, Console, Message];

    /// <summary>A script of MatHub that answers with one line of JSON (<see cref="QueryRequest"/>): roles, containers, virtual machines …</summary>
    public const string Query = "query";

    /// <summary>The load of the last hour: <see cref="LoadHistory"/>.</summary>
    public const string Load = "load";

    /// <summary>The sessions right now: a list of <see cref="SessionInfo"/>.</summary>
    public const string Sessions = "sessions";

    /// <summary>The programs of a session (the argument is its id).</summary>
    public const string SessionPrograms = "session-programs";

    /// <summary>Does something with a session: <see cref="SessionRequest"/>.</summary>
    public const string Session = "session";

    /// <summary>Puts the computer to sleep.</summary>
    public const string Sleep = "sleep";

    /// <summary>Wakes other computers of the same network up: <see cref="WakeRequest"/>.</summary>
    public const string Wake = "wake";

    /// <summary>Opens a tunnel to a port of this computer: <see cref="TunnelRequest"/>.</summary>
    public const string Tunnel = "tunnel";

    /// <summary>Starts the program that shows the screen of a person who agrees: <see cref="HelpRequest"/>.</summary>
    public const string Help = "help";
}

/// <param name="Seconds">The script is stopped after this time.</param>
public sealed record QueryRequest(string Script, int Seconds = 60);

/// <param name="Cores">The logical processors.</param>
/// <param name="Memory">The memory of the computer in bytes.</param>
/// <param name="Speed">The speed of the fastest network adapter that is connected, in bits per second.</param>
/// <param name="Points">Oldest first, one every <paramref name="Seconds"/>.</param>
public sealed record LoadHistory(int Cores, long Memory, long Speed, int Seconds, IReadOnlyList<LoadInfo> Points);

/// <param name="Id">The session; 0 = everybody (only a message).</param>
/// <param name="Action">One of <see cref="SessionActions"/>.</param>
public sealed record SessionRequest(int Id, string Action, string? Text = null);

public static class SessionActions
{
    public const string Message = "message";
    public const string Lock = "lock";
    public const string Disconnect = "disconnect";
    public const string SignOut = "signout";

    /// <summary>Ends a program of the session (<see cref="SessionRequest.Text"/>: the name of its process).</summary>
    public const string End = "end";
}

/// <param name="Addresses">The MAC addresses (00:1a:2b:3c:4d:5e).</param>
/// <param name="Networks">The networks to send to (10.10.8.0/24).</param>
public sealed record WakeRequest(IReadOnlyList<string> Addresses, IReadOnlyList<string> Networks);

/// <summary>The agent opens <c>GET /api/agent/v1/tunnel/{Id}</c> and carries the bytes to the port of this computer.</summary>
public sealed record TunnelRequest(Guid Id, int Port);

/// <param name="Session">The session of the person (0: the one at the computer).</param>
/// <param name="FileName">The name the program must have: it says where it connects to.</param>
public sealed record HelpRequest(Guid Id, int Session, string FileName, string Sha256);

public sealed record WaitResponse
{
    /// <summary>A job waits: poll now.</summary>
    public bool Poll { get; init; }

    public IReadOnlyList<LiveRequest> Live { get; init; } = [];
}

/// <param name="Argument">The id of a process, the name of a service, a command, the text of a message.</param>
public sealed record LiveRequest(Guid Id, string Kind, string? Argument);

/// <param name="Data">JSON (lists) or text (the console).</param>
public sealed record LiveAnswer(bool Ok, string? Data);

public sealed record DiskInfo(string Name, string? FileSystem, long TotalBytes, long FreeBytes);

public sealed record NetworkInfo(string Name, string? MacAddress, IReadOnlyList<string> Addresses);

public sealed record SoftwareInfo(string Name, string? Version, string? Publisher);

public sealed record WingetUpgradeInfo(string Name, string Id, string? Version, string Available);

public sealed record WingetPackageInfo(string Name, string Id, string? Version);

// ---- the kiosk: offers the people at a computer start themselves ------------------------------------------------------------------

public sealed record KioskOffer
{
    public IReadOnlyList<KioskOfferItem> Items { get; init; } = [];
}

public sealed record KioskOfferItem
{
    public long Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public string? Description { get; init; }

    public string? Category { get; init; }

    /// <summary>The icon of the tile (a name of the icon set of the kiosk: box, download, wrench, printer, network, shield, user, terminal, …).</summary>
    public string Icon { get; init; } = "box";

    /// <summary>A question to answer before it starts.</summary>
    public string? Confirm { get; init; }

    /// <summary>script, package, sequence.</summary>
    public string Kind { get; init; } = "script";

    /// <summary>The last time it ran on this computer.</summary>
    public RunState? Last { get; init; }
}

public sealed record KioskStart
{
    /// <summary>Who started it (DOMAIN\user), for the activity log.</summary>
    public string? User { get; init; }
}

public sealed record KioskStarted
{
    public long RunId { get; init; }
}

public static class RunStates
{
    public const string Queued = "queued";
    public const string Running = "running";
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";
}

public sealed record RunState
{
    public long RunId { get; init; }

    /// <summary>queued, running, succeeded, failed, cancelled (<see cref="RunStates"/>).</summary>
    public string Status { get; init; } = RunStates.Queued;

    public int? ExitCode { get; init; }

    public DateTime? Finished { get; init; }

    /// <summary>A sequence: the step (1 = the first) and how many there are.</summary>
    public int Step { get; init; }

    public int Steps { get; init; }
}

// ---- dialogs: a script asks the person at the computer (the agent shows it in their session) -----------------------------------------

public static class UiKinds
{
    /// <summary>A message with OK.</summary>
    public const string Message = "message";

    /// <summary>A question: yes or no.</summary>
    public const string Question = "question";

    /// <summary>Fields on one or more pages (a wizard): the values come back.</summary>
    public const string Form = "form";

    /// <summary>A notice in the corner; the script goes on at once.</summary>
    public const string Notify = "notify";

    /// <summary>A window "please wait" that stays until the script ends or shows the next dialog.</summary>
    public const string Progress = "progress";
}

public sealed record UiDialog
{
    public string Kind { get; init; } = UiKinds.Message;

    public string? Title { get; init; }

    public string? Text { get; init; }

    /// <summary>A message: info, warning, error.</summary>
    public string? Level { get; init; }

    public IReadOnlyList<UiPage> Pages { get; init; } = [];

    /// <summary>Nobody answers in this time: the answer is "timeout".</summary>
    public int TimeoutSeconds { get; init; } = 300;
}

public sealed record UiPage
{
    public string? Title { get; init; }

    public string? Text { get; init; }

    public IReadOnlyList<UiField> Fields { get; init; } = [];
}

public sealed record UiField
{
    public string Name { get; init; } = string.Empty;

    public string Label { get; init; } = string.Empty;

    /// <summary>text, password, choice, check, number, multiline, info (a text without an input).</summary>
    public string Kind { get; init; } = "text";

    public IReadOnlyList<string>? Options { get; init; }

    public string? Default { get; init; }

    public bool Required { get; init; }
}

public sealed record UiReply
{
    /// <summary>ok, cancel, yes, no, timeout, nobody (nobody is signed in, or the kiosk of the agent does not run).</summary>
    public string Answer { get; init; } = "cancel";

    public IReadOnlyDictionary<string, string>? Values { get; init; }
}
