using MatHub.Data;
using MatHub.Services.Clients;
using MatHub.Services.Jobs;
using MatPlatform;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Services;

/// <summary>The numbers of the installation (the start page, the platform tiles, the admin page System).</summary>
public sealed record InstanceSnapshot(
    int Users,
    int Admins,
    int Clients,
    int Online,
    int Pending,
    int ClientsWithUpdates,
    int Scripts,
    int Packages,
    int OpenRuns,
    int FailedRuns24h,
    int RolloutsWaiting,
    DateTime? LastActivityUtc);

/// <summary>
/// The settings of the system (admin page System and the platform contract). <see cref="PublicUrl"/> is the address in force: the value of <c>MAT_PUBLIC_URL</c>
/// while it is set (then <see cref="PublicUrlFixed"/>), else the stored one.
/// </summary>
public sealed record HubSettings(bool RegistrationOpen, string? PublicUrl, int AgentPollSeconds, int InventoryHours, int JobDays, string? BootUrl, bool PublicUrlFixed = false)
{
    public int PatchScanHours { get; init; }

    public bool RequireTwoFactor { get; init; }

    public string? AlertRecipients { get; init; }

    public string? AlertWebhook { get; init; }

    public bool AlertFailedJobs { get; init; }

    public string? RemoteUrl { get; init; }

    /// <summary>The MatGate that shows remote desktops; its key is only known to be there.</summary>
    public string? GateUrl { get; init; }

    public bool GateKeySet { get; init; }
}

/// <summary>What to change of the settings; a <c>null</c> leaves a value as it is, an empty address clears it.</summary>
public sealed record HubSettingsChange(bool? RegistrationOpen = null, string? PublicUrl = null, int? AgentPollSeconds = null, int? InventoryHours = null, int? JobDays = null, string? BootUrl = null)
{
    public int? PatchScanHours { get; init; }

    public bool? RequireTwoFactor { get; init; }

    public string? AlertRecipients { get; init; }

    public string? AlertWebhook { get; init; }

    public bool? AlertFailedJobs { get; init; }

    /// <summary>The address of the remote control with <c>{name}</c>, <c>{ip}</c>, <c>{serial}</c>.</summary>
    public string? RemoteUrl { get; init; }

    /// <summary>MatGate; empty takes its key away too.</summary>
    public string? GateUrl { get; init; }

    /// <summary>A new key; empty leaves the one that is there.</summary>
    public string? GateKey { get; init; }
}

/// <summary>What the housekeeping removed.</summary>
public sealed record CleanUpResult(int Sessions, int Jobs, int LostRuns, int Rollouts);

/// <summary>
/// The installation as a whole: its numbers, the settings of the system, the state of the database and the housekeeping. The admin page System, the start page,
/// the platform contract (<c>Platform/MatHubPlatform</c>) and the background housekeeping go through it. A broker such as Mattiverse may set the public address
/// (<c>MAT_PUBLIC_URL</c>): then it wins and the stored value stays as it is (it comes back when the variable goes).
/// </summary>
public sealed class InstanceService(AppDbContext db, AccountService accounts, MatPlatformSettings platform, IConfiguration configuration, Microsoft.AspNetCore.DataProtection.IDataProtectionProvider protection)
{
    /// <summary>The public address in force: <c>MAT_PUBLIC_URL</c>, else the stored one; null = the address of the request.</summary>
    public static string? PublicUrlOf(SystemSetting s, MatPlatformSettings platform) => platform.AppPublicUrl ?? NormalizePublicUrl(s.PublicUrl);

    /// <summary>Can the database be reached (the health check)?</summary>
    public async Task<bool> CanConnectAsync(CancellationToken ct = default)
    {
        try
        {
            return await db.Database.CanConnectAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>Can the data folder be written (installers, boot images)?</summary>
    public bool CanWriteFiles()
    {
        try
        {
            var dir = configuration["DataDirectory"] ?? "/data";
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, ".write-probe");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public async Task<InstanceSnapshot> SnapshotAsync(CancellationToken ct = default)
    {
        var since = DateTime.UtcNow - ClientService.OnlineWindow;
        var dayAgo = DateTime.UtcNow.AddDays(-1);
        return new InstanceSnapshot(
            Users: await db.Users.CountAsync(u => u.IsActive, ct),
            Admins: await db.Users.CountAsync(u => u.IsActive && u.Role == UserRole.Admin, ct),
            Clients: await db.Clients.CountAsync(c => c.Status == ClientStatus.Active, ct),
            Online: await db.Clients.CountAsync(c => c.Status == ClientStatus.Active && c.LastSeenDate > since, ct),
            Pending: await db.Clients.CountAsync(c => c.Status == ClientStatus.Pending, ct),
            ClientsWithUpdates: await db.Clients.CountAsync(c => c.Status == ClientStatus.Active && c.UpdatesAvailable > 0, ct),
            Scripts: await db.Scripts.CountAsync(ct),
            Packages: await db.Packages.CountAsync(ct),
            OpenRuns: await db.JobRuns.CountAsync(r => r.Status == RunStatus.Queued || r.Status == RunStatus.Running, ct),
            FailedRuns24h: await db.JobRuns.CountAsync(r => r.Status == RunStatus.Failed && r.FinishedDate > dayAgo, ct),
            RolloutsWaiting: await db.RolloutTasks.CountAsync(t => t.Status == RolloutStatus.Waiting || t.Status == RolloutStatus.Installing, ct),
            LastActivityUtc: await db.Activities.MaxAsync(a => (DateTime?)a.OccurredDate, ct));
    }

    public Task<bool> AnyUserAsync() => accounts.AnyUserAsync();

    /// <summary>Where the data is: <c>PostgreSQL host:port/database</c> (for the admin page; never in the platform API).</summary>
    public string DatabaseName()
    {
        var cs = new Npgsql.NpgsqlConnectionStringBuilder(db.Database.GetConnectionString());
        return $"PostgreSQL {cs.Host}:{cs.Port}/{cs.Database}";
    }

    /// <summary>Whether sign-up is open and the public address in force (null = the address of the request).</summary>
    public async Task<(bool RegistrationOpen, string? PublicUrl)> SettingsAsync()
    {
        var s = await accounts.SettingsAsync();
        return (s.RegistrationOpen, PublicUrlOf(s, platform));
    }

    public async Task<HubSettings> HubSettingsAsync()
    {
        var s = await accounts.SettingsAsync();
        return new HubSettings(s.RegistrationOpen, PublicUrlOf(s, platform), s.AgentPollSeconds, s.InventoryHours, s.JobDays, NormalizePublicUrl(s.BootUrl),
            platform.AppPublicUrl is not null)
        {
            PatchScanHours = s.PatchScanHours, RequireTwoFactor = s.RequireTwoFactor, AlertRecipients = s.AlertRecipients, AlertWebhook = s.AlertWebhook, AlertFailedJobs = s.AlertFailedJobs, RemoteUrl = s.RemoteUrl,
            GateUrl = s.GateUrl, GateKeySet = s.GateKeyProtected is not null,
        };
    }

    /// <summary>
    /// Saves the settings of the system. An address that a variable sets (<c>MAT_PUBLIC_URL</c>) is left as it is. Answers the field and the message of the first
    /// wrong value (nothing is saved then), else <c>null</c>.
    /// </summary>
    public async Task<(string Field, string Message)?> SaveSettingsAsync(HubSettingsChange change)
    {
        var publicUrl = platform.AppPublicUrl is null ? change.PublicUrl : null;
        if (publicUrl is not null && NormalizePublicUrl(publicUrl) is { } p && !IsPublicUrl(p))
        {
            return ("PublicUrl", Localization.Text.T("System.PublicUrl.Invalid"));
        }

        if (change.BootUrl is not null && NormalizePublicUrl(change.BootUrl) is { } b && !IsPublicUrl(b))
        {
            return ("BootUrl", Localization.Text.T("System.PublicUrl.Invalid"));
        }

        if (change.AgentPollSeconds is < 10 or > 3600)
        {
            return ("AgentPollSeconds", Localization.Text.T("System.Range", 10, 3600));
        }

        if (change.InventoryHours is < 1 or > 168)
        {
            return ("InventoryHours", Localization.Text.T("System.Range", 1, 168));
        }

        if (change.JobDays is < 1 or > 3650)
        {
            return ("JobDays", Localization.Text.T("System.Range", 1, 3650));
        }

        if (change.PatchScanHours is < 1 or > 168)
        {
            return ("PatchScanHours", Localization.Text.T("System.Range", 1, 168));
        }

        if (!string.IsNullOrWhiteSpace(change.AlertWebhook) && !IsPublicUrl(change.AlertWebhook.Trim()))
        {
            return ("AlertWebhook", Localization.Text.T("System.PublicUrl.Invalid"));
        }

        // the address of a remote control may be one of an app on the computer (anydesk:123), never a script
        if (!string.IsNullOrWhiteSpace(change.RemoteUrl) && !IsRemoteUrl(change.RemoteUrl.Trim()))
        {
            return ("RemoteUrl", Localization.Text.T("System.PublicUrl.Invalid"));
        }

        if (!string.IsNullOrWhiteSpace(change.GateUrl) && !IsPublicUrl(change.GateUrl.Trim()))
        {
            return ("GateUrl", Localization.Text.T("System.PublicUrl.Invalid"));
        }

        if (!string.IsNullOrWhiteSpace(change.AlertRecipients) && Reports.ReportService.Addresses(change.AlertRecipients).Count == 0)
        {
            return ("AlertRecipients", Localization.Text.T("Account.Email.Invalid"));
        }

        var s = await SettingsStore.LoadAsync(db);
        s.PatchScanHours = change.PatchScanHours ?? s.PatchScanHours;
        if (change.RequireTwoFactor is { } two && two != s.RequireTwoFactor)
        {
            s.RequireTwoFactor = two;
            SessionService.Invalidate();
        }

        s.AlertFailedJobs = change.AlertFailedJobs ?? s.AlertFailedJobs;
        s.AlertRecipients = change.AlertRecipients is null ? s.AlertRecipients : string.Join(", ", Reports.ReportService.Addresses(change.AlertRecipients));
        s.AlertWebhook = change.AlertWebhook is null ? s.AlertWebhook : NullIfEmpty(change.AlertWebhook);
        s.RemoteUrl = change.RemoteUrl is null ? s.RemoteUrl : NullIfEmpty(change.RemoteUrl);
        if (change.GateUrl is not null)
        {
            s.GateUrl = NormalizePublicUrl(change.GateUrl);
            s.GateKeyProtected = s.GateUrl is null ? null : string.IsNullOrWhiteSpace(change.GateKey) ? s.GateKeyProtected : Devices.ConnectService.Protect(protection, change.GateKey.Trim());
        }

        if (change.RegistrationOpen is { } open)
        {
            s.RegistrationOpen = open;
        }

        if (publicUrl is not null)
        {
            s.PublicUrl = NormalizePublicUrl(publicUrl);
        }

        if (change.BootUrl is not null)
        {
            s.BootUrl = NormalizePublicUrl(change.BootUrl);
        }

        s.AgentPollSeconds = change.AgentPollSeconds ?? s.AgentPollSeconds;
        s.InventoryHours = change.InventoryHours ?? s.InventoryHours;
        s.JobDays = change.JobDays ?? s.JobDays;
        await db.SaveChangesAsync();
        return null;
    }

    private static string? NullIfEmpty(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static bool IsRemoteUrl(string url)
        => Uri.TryCreate(url.Replace("{", string.Empty, StringComparison.Ordinal).Replace("}", string.Empty, StringComparison.Ordinal), UriKind.Absolute, out var uri)
           && uri.Scheme is not ("javascript" or "data" or "vbscript" or "file" or "blob");

    /// <summary>The address without spaces and the last slash; <c>null</c> when empty.</summary>
    public static string? NormalizePublicUrl(string? url)
    {
        var trimmed = (url ?? string.Empty).Trim().TrimEnd('/');
        return trimmed.Length == 0 ? null : trimmed;
    }

    public static bool IsPublicUrl(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    /// <summary>The address MatHub is reached at for this request: the public address in force, else scheme and host of the request.</summary>
    public async Task<string> BaseUrlAsync(HttpRequest request)
        => (await SettingsAsync()).PublicUrl ?? $"{request.Scheme}://{request.Host}";

    /// <summary>
    /// The housekeeping: ended sessions go; runs that never came back fail; jobs older than the days of the settings go with their runs; finished rollout tasks
    /// older than 30 days go.
    /// </summary>
    public async Task<CleanUpResult> CleanUpAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var settings = await accounts.SettingsAsync();
        var sessions = await db.Sessions.Where(s => s.IsRevoked || s.ExpiresDate < now.AddDays(-1)).ExecuteDeleteAsync(ct);
        var lost = await JobService.FailLostRunsAsync(db, ct);
        var limit = now.AddDays(-Math.Max(1, settings.JobDays));
        var jobs = await db.Jobs
            .Where(j => j.CreateDate < limit && !db.JobRuns.Any(r => r.JobId == j.Id && (r.Status == RunStatus.Queued || r.Status == RunStatus.Running)))
            .ExecuteDeleteAsync(ct);
        // a task that booted half a day ago and never finished (setup failed, no agent): its files (the passwords) are not served any longer
        await db.RolloutTasks.Where(t => t.Status == RolloutStatus.Installing && t.BootedDate < now.AddHours(-12))
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, RolloutStatus.Cancelled).SetProperty(t => t.UpdateDate, now), ct);
        var rolloutLimit = now.AddDays(-30);
        var rollouts = await db.RolloutTasks
            .Where(t => (t.Status == RolloutStatus.Completed || t.Status == RolloutStatus.Cancelled) && t.UpdateDate < rolloutLimit)
            .ExecuteDeleteAsync(ct);
        return new CleanUpResult(sessions, jobs, lost, rollouts);
    }
}
