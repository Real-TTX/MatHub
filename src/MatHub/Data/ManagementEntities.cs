namespace MatHub.Data;

// ==== Updates of Windows ==============================================================================================================

public enum PatchApproval
{
    /// <summary>Nobody decided: only a ring that takes its class by itself installs it.</summary>
    Open = 1,

    /// <summary>Installed by every ring (after its delay).</summary>
    Approved = 2,

    /// <summary>Never installed, and no longer counted as missing.</summary>
    Declined = 3,
}

/// <summary>An update of Windows that is or was missing on a client, as Windows Update describes it.</summary>
public sealed class Patch : Entity
{
    /// <summary>The id of Windows Update (a GUID).</summary>
    public string UpdateId { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string? Kb { get; set; }

    /// <summary>critical, important, moderate, low; null = none given.</summary>
    public string? Severity { get; set; }

    /// <summary>One of <c>PatchClasses</c> of the protocol.</summary>
    public string Class { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    public DateTime? ReleasedDate { get; set; }

    public string? Url { get; set; }

    public PatchApproval Approval { get; set; } = PatchApproval.Open;

    public DateTime? DecidedDate { get; set; }

    public long? DecidedUserId { get; set; }
}

public enum PatchState
{
    Missing = 1,
    Installed = 2,
    Failed = 3,
}

/// <summary>An update on a client: missing since, installed on, or the error of the last try.</summary>
public sealed class ClientPatch : Entity
{
    public long ClientId { get; set; }

    public Client? Client { get; set; }

    public long PatchId { get; set; }

    public Patch? Patch { get; set; }

    public PatchState State { get; set; } = PatchState.Missing;

    public DateTime? InstalledDate { get; set; }

    public string? Error { get; set; }
}

public enum RebootBehaviour
{
    /// <summary>MatHub restarts nothing.</summary>
    Never = 1,

    /// <summary>The person at the computer is asked and may put it off until the deadline; nobody signed in: at once.</summary>
    Ask = 2,

    /// <summary>At once, with 15 minutes notice.</summary>
    Force = 3,
}

/// <summary>
/// How a group of clients gets the updates of Windows: which classes by themselves, how many days after they turned up (the pilot group first, everybody later),
/// and how they restart. A client belongs to the first ring (by <see cref="SortOrder"/>) one of its groups is in.
/// </summary>
public sealed class PatchRing : SoftEntity
{
    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    /// <summary>The groups of the ring; empty = every client no ring before took.</summary>
    public List<long> GroupIds { get; set; } = [];

    /// <summary>The classes that need no approval, comma separated.</summary>
    public string AutoClasses { get; set; } = string.Empty;

    public int DelayDays { get; set; }

    public RebootBehaviour Reboot { get; set; } = RebootBehaviour.Ask;

    /// <summary>Ask: after these hours the restart is no longer put off.</summary>
    public int RebootDeadlineHours { get; set; } = 48;

    /// <summary>Windows does not install updates by itself on these clients.</summary>
    public bool ManageWindowsUpdate { get; set; } = true;

    public bool IsActive { get; set; } = true;

    public int SortOrder { get; set; }
}

/// <summary>
/// When MatHub may work by itself on clients (assignments, updates, repairs, restarts). A client with windows gets that work only while one of them is open; what a
/// person starts runs at once.
/// </summary>
public sealed class MaintenanceWindow : SoftEntity
{
    public string Name { get; set; } = string.Empty;

    /// <summary>The groups it applies to; empty = every client.</summary>
    public List<long> GroupIds { get; set; } = [];

    /// <summary>The days it starts on: bit 0 = Sunday … bit 6 = Saturday.</summary>
    public int Days { get; set; } = 127;

    /// <summary>The start in minutes after midnight, in <see cref="TimeZone"/>.</summary>
    public int StartMinute { get; set; } = 22 * 60;

    public int DurationMinutes { get; set; } = 240;

    public string TimeZone { get; set; } = "Europe/Berlin";

    public bool IsActive { get; set; } = true;
}

// ==== Compliance ======================================================================================================================

public enum RuleSeverity
{
    None = 0,
    Info = 1,
    Warning = 2,
    Critical = 3,
}

public enum RuleKind
{
    Antivirus = 1,

    /// <summary>The signatures of the antivirus are at most n days old.</summary>
    SignatureAge = 2,

    Firewall = 3,
    BitLocker = 4,
    SecureBoot = 5,
    Tpm = 6,

    /// <summary>At least n percent of the system drive are free.</summary>
    FreeDisk = 7,

    /// <summary>A restart waits for at most n days.</summary>
    RebootPending = 8,

    /// <summary>No security update is missing for more than n days.</summary>
    SecurityPatches = 9,

    /// <summary>Windows has at least this build (26100).</summary>
    OsBuild = 10,

    /// <summary>The agent called in the last n days.</summary>
    LastSeen = 11,

    SoftwareForbidden = 12,
    SoftwareRequired = 13,
    DiskHealth = 14,

    /// <summary>At most n local administrators.</summary>
    LocalAdmins = 15,

    SmbV1 = 16,
}

/// <summary>What a client has to fulfil. A client that does not gets a <see cref="Finding"/>; the rule may repair it with a script and raise an alert.</summary>
public sealed class ComplianceRule : SoftEntity
{
    public string Name { get; set; } = string.Empty;

    public RuleKind Kind { get; set; } = RuleKind.Antivirus;

    /// <summary>The number or the name of the kind; empty when it needs none.</summary>
    public string Value { get; set; } = string.Empty;

    public RuleSeverity Severity { get; set; } = RuleSeverity.Warning;

    /// <summary>The groups it applies to; empty = every client.</summary>
    public List<long> GroupIds { get; set; } = [];

    /// <summary>A script that repairs it: runs on every client that fails, at most once a day.</summary>
    public long? ScriptId { get; set; }

    public Script? Script { get; set; }

    public bool Alert { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>A client that does not fulfil a rule, since when (<c>CreateDate</c>) and with what value. It goes when the client fulfils it.</summary>
public sealed class Finding : Entity
{
    public long ClientId { get; set; }

    public Client? Client { get; set; }

    public long ComplianceRuleId { get; set; }

    public ComplianceRule? ComplianceRule { get; set; }

    /// <summary>What was found, without words of a language ("12 %", "AnyDesk 8.0").</summary>
    public string? Detail { get; set; }

    public DateTime? RepairDate { get; set; }

    public DateTime? AlertDate { get; set; }
}

/// <summary>The state of the fleet at the end of a day (the lines of the overview).</summary>
public sealed class DailyFigure : Entity
{
    public DateOnly Day { get; set; }

    public int Clients { get; set; }

    public int Compliant { get; set; }

    public int PatchesMissing { get; set; }

    public int PatchesSecurity { get; set; }

    public int RunsSucceeded { get; set; }

    public int RunsFailed { get; set; }
}

// ==== Licences ========================================================================================================================

/// <summary>Bought licences of a program; how many are used comes from the inventory.</summary>
public sealed class License : SoftEntity
{
    public string Name { get; set; } = string.Empty;

    public string? Publisher { get; set; }

    /// <summary>The installed programs it covers: part of the name.</summary>
    public string SoftwareMatch { get; set; } = string.Empty;

    /// <summary>0 = no limit.</summary>
    public int Seats { get; set; }

    public DateOnly? PurchaseDate { get; set; }

    public DateOnly? ExpiresDate { get; set; }

    /// <summary>What it costs a year or once, as the person writes it down.</summary>
    public decimal? Cost { get; set; }

    public string? ContractNumber { get; set; }

    /// <summary>The licence key, encrypted (DataProtection).</summary>
    public string? KeyProtected { get; set; }

    public string? Notes { get; set; }
}

// ==== Reports and views ===============================================================================================================

public enum ReportKind
{
    Clients = 1,
    Software = 2,
    Patches = 3,
    Findings = 4,
    Jobs = 5,
}

public enum ReportSchedule
{
    None = 0,
    Daily = 1,
    Weekly = 2,
    Monthly = 3,
}

/// <summary>A saved evaluation: what it lists, with which columns and conditions; on request it goes out by mail as an Excel file.</summary>
public sealed class Report : SoftEntity
{
    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public ReportKind Kind { get; set; } = ReportKind.Clients;

    /// <summary>The columns in their order, comma separated.</summary>
    public string Columns { get; set; } = string.Empty;

    /// <summary>The conditions as JSON (<c>ReportCondition</c>).</summary>
    public string Conditions { get; set; } = "[]";

    public long? ClientGroupId { get; set; }

    public ReportSchedule Schedule { get; set; } = ReportSchedule.None;

    public string? Recipients { get; set; }

    public DateTime? LastSentDate { get; set; }
}

/// <summary>A view of a list a person saved: its name and the query of the address.</summary>
public sealed class SavedView : Entity
{
    public long UserId { get; set; }

    /// <summary>clients.</summary>
    public string List { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>The query without the question mark.</summary>
    public string Query { get; set; } = string.Empty;

    public int SortOrder { get; set; }
}
