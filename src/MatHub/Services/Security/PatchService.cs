using System.Text.Json;
using MatHub.Data;
using MatHub.Protocol;
using MatHub.Services.Access;
using MatHub.Services.Jobs;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Services.Security;

public sealed record PatchCriteria(string? Search, string? State, string? Class, long? ClientId, string Sort, bool Descending, int Page, int PageSize);

public sealed record PatchRow(long Id, string Title, string? Kb, string Class, string? Severity, PatchApproval Approval, DateTime? Released, DateTime Seen, int Missing, int Installed, int Failed);

public sealed record PatchList(IReadOnlyList<PatchRow> Items, int Total, int Matching);

public sealed record PatchClientRow(long ClientId, string Client, PatchState State, DateTime Since, DateTime? Installed, string? Error);

public sealed record ClientPatchRow(long PatchId, string Title, string? Kb, string Class, string? Severity, PatchApproval Approval, PatchState State, DateTime Since, DateTime? Installed, string? Error);

public sealed record RingForm(string Name, string? Description, IReadOnlyList<long> GroupIds, IReadOnlyList<string> AutoClasses, int DelayDays, RebootBehaviour Reboot, int RebootDeadlineHours, bool ManageWindowsUpdate, bool IsActive, int SortOrder);

public sealed record RingRow(PatchRing Ring, int Clients, int Open);

/// <summary>The updates of Windows: what the agents report, the decision (approved, declined), the rings, and the jobs that install them and restart afterwards.</summary>
public static class PatchService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly string[] SecurityClasses = [PatchClasses.Security, PatchClasses.Critical];

    // ---- what an agent reports ----------------------------------------------------------------------------------------------------

    public static async Task ApplyAsync(AppDbContext db, Client client, PatchReport report, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        client.PatchScanRequested = false;
        client.LastPatchScanDate = now;
        client.PatchScanError = report.Succeeded ? null : Trim(report.Error, 500) ?? "?";
        client.RebootPendingSince = report.RebootPending ? client.RebootPendingSince ?? now : null;
        if (!report.Succeeded)
        {
            await db.SaveChangesAsync(ct);
            return;
        }

        var missing = report.Missing.Where(m => Guid.TryParse(m.UpdateId, out _)).DistinctBy(m => m.UpdateId.ToLowerInvariant()).ToDictionary(m => m.UpdateId.ToLowerInvariant());
        var patches = await EnsureAsync(db, missing.Values, ct);
        var rows = await db.ClientPatches.Include(x => x.Patch).Where(x => x.ClientId == client.Id).ToListAsync(ct);
        var history = report.History.GroupBy(h => h.UpdateId.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.MaxBy(h => h.Date)!);
        foreach (var row in rows)
        {
            var id = row.Patch!.UpdateId;
            history.TryGetValue(id, out var last);
            if (missing.ContainsKey(id))
            {
                if (row.State == PatchState.Installed)
                {
                    // it was there and is missing again (removed): it counts from now
                    row.CreateDate = now;
                }

                row.State = last is { Succeeded: false } ? PatchState.Failed : PatchState.Missing;
                row.Error = last is { Succeeded: false } ? Trim(last.Error, 500) : null;
                row.InstalledDate = null;
            }
            else if (row.State != PatchState.Installed)
            {
                if (last is { Succeeded: true })
                {
                    row.State = PatchState.Installed;
                    row.InstalledDate = last.Date.ToUniversalTime();
                    row.Error = null;
                }
                else
                {
                    // replaced by a newer one, or withdrawn
                    db.ClientPatches.Remove(row);
                }
            }
        }

        var known = rows.Select(r => r.PatchId).ToHashSet();
        foreach (var patch in patches.Where(p => !known.Contains(p.Id)))
        {
            db.ClientPatches.Add(new ClientPatch { ClientId = client.Id, PatchId = patch.Id });
        }

        await db.SaveChangesAsync(ct);
        await CountAsync(db, client.Id, ct);
    }

    /// <summary>The updates of a report in the catalog; two agents may report the same new one at the same time.</summary>
    private static async Task<List<Patch>> EnsureAsync(AppDbContext db, IReadOnlyCollection<PatchInfo> infos, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        foreach (var i in infos)
        {
            var url = Uri.TryCreate(i.Url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? Trim(i.Url, 500) : null;
            var cls = PatchClasses.All.Contains(i.Class) ? i.Class : PatchClasses.Quality;
            var severity = Trim(i.Severity, 20)?.ToLowerInvariant();
            var released = i.Released?.ToUniversalTime();
            var title = Trim(i.Title, 400) ?? i.UpdateId;
            var kb = Trim(i.Kb, 20);
            var id = i.UpdateId.ToLowerInvariant();
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "Patch" ("UpdateId", "Title", "Kb", "Severity", "Class", "SizeBytes", "ReleasedDate", "Url", "Approval", "CreateDate", "UpdateDate")
                VALUES ({id}, {title}, {kb}, {severity}, {cls}, {i.SizeBytes}, {released}, {url}, 1, {now}, {now}) ON CONFLICT ("UpdateId") DO NOTHING
                """, ct);
        }

        var ids = infos.Select(i => i.UpdateId.ToLowerInvariant()).ToList();
        return await db.Patches.AsNoTracking().Where(p => ids.Contains(p.UpdateId)).ToListAsync(ct);
    }

    /// <summary>The numbers of the clients (one, or all): missing updates without the declined ones, and those for security.</summary>
    public static Task CountAsync(AppDbContext db, long? clientId, CancellationToken ct = default)
        => db.Clients.Where(c => clientId == null || c.Id == clientId).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.PatchesMissing, c => db.ClientPatches.Count(x => x.ClientId == c.Id && x.State != PatchState.Installed && x.Patch!.Approval != PatchApproval.Declined))
            .SetProperty(c => c.PatchesSecurity, c => db.ClientPatches.Count(x => x.ClientId == c.Id && x.State != PatchState.Installed && x.Patch!.Approval != PatchApproval.Declined
                && SecurityClasses.Contains(x.Patch.Class))), ct);

    // ---- the lists ------------------------------------------------------------------------------------------------------------------

    public static async Task<PatchList?> ListAsync(AppDbContext db, Actor actor, PatchCriteria c, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.PatchesView))
        {
            return null;
        }

        var reach = AccessRules.Clients(db, actor).Select(x => x.Id);
        var q = db.Patches.AsNoTracking().Select(p => new
        {
            P = p,
            Missing = db.ClientPatches.Count(x => x.PatchId == p.Id && x.State == PatchState.Missing && reach.Contains(x.ClientId)),
            Installed = db.ClientPatches.Count(x => x.PatchId == p.Id && x.State == PatchState.Installed && reach.Contains(x.ClientId)),
            Failed = db.ClientPatches.Count(x => x.PatchId == p.Id && x.State == PatchState.Failed && reach.Contains(x.ClientId)),
        }).Where(x => x.Missing + x.Installed + x.Failed > 0);
        var total = await q.CountAsync(ct);
        if (!string.IsNullOrWhiteSpace(c.Search))
        {
            var s = $"%{c.Search.Trim()}%";
            q = q.Where(x => EF.Functions.ILike(x.P.Title, s) || EF.Functions.ILike(x.P.Kb ?? string.Empty, s));
        }

        q = c.State switch
        {
            "missing" => q.Where(x => x.Missing + x.Failed > 0 && x.P.Approval != PatchApproval.Declined),
            "open" => q.Where(x => x.P.Approval == PatchApproval.Open && x.Missing + x.Failed > 0),
            "approved" => q.Where(x => x.P.Approval == PatchApproval.Approved),
            "declined" => q.Where(x => x.P.Approval == PatchApproval.Declined),
            "failed" => q.Where(x => x.Failed > 0),
            "installed" => q.Where(x => x.Missing + x.Failed == 0),
            _ => q,
        };
        if (!string.IsNullOrEmpty(c.Class))
        {
            q = q.Where(x => x.P.Class == c.Class);
        }

        var matching = await q.CountAsync(ct);
        q = (c.Sort, c.Descending) switch
        {
            ("title", false) => q.OrderBy(x => x.P.Title),
            ("title", true) => q.OrderByDescending(x => x.P.Title),
            ("missing", false) => q.OrderBy(x => x.Missing + x.Failed).ThenBy(x => x.P.Title),
            ("missing", true) => q.OrderByDescending(x => x.Missing + x.Failed).ThenBy(x => x.P.Title),
            (_, false) => q.OrderBy(x => x.P.ReleasedDate).ThenBy(x => x.P.Title),
            _ => q.OrderByDescending(x => x.P.ReleasedDate).ThenBy(x => x.P.Title),
        };
        var rows = await q.Skip((c.Page - 1) * c.PageSize).Take(c.PageSize).ToListAsync(ct);
        return new PatchList(rows.Select(x => new PatchRow(x.P.Id, x.P.Title, x.P.Kb, x.P.Class, x.P.Severity, x.P.Approval, x.P.ReleasedDate, x.P.CreateDate, x.Missing, x.Installed, x.Failed)).ToList(), total, matching);
    }

    public static async Task<(Patch Patch, IReadOnlyList<PatchClientRow> Clients)?> GetAsync(AppDbContext db, Actor actor, long id, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.PatchesView) || await db.Patches.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct) is not { } patch)
        {
            return null;
        }

        var reach = AccessRules.Clients(db, actor).Select(x => x.Id);
        var rows = await db.ClientPatches.AsNoTracking().Where(x => x.PatchId == id && reach.Contains(x.ClientId)).OrderBy(x => x.State == PatchState.Installed).ThenBy(x => x.Client!.Name)
            .Select(x => new PatchClientRow(x.ClientId, x.Client!.Name, x.State, x.CreateDate, x.InstalledDate, x.Error)).Take(1000).ToListAsync(ct);
        return (patch, rows);
    }

    public static async Task<IReadOnlyList<ClientPatchRow>> OfClientAsync(AppDbContext db, Actor actor, long clientId, CancellationToken ct = default)
        => actor.Can(Permission.ClientsView) && await AccessRules.ReachesAsync(db, actor, clientId, ct)
            ? await db.ClientPatches.AsNoTracking().Where(x => x.ClientId == clientId).OrderBy(x => x.State == PatchState.Installed).ThenByDescending(x => x.Patch!.ReleasedDate)
                .Select(x => new ClientPatchRow(x.PatchId, x.Patch!.Title, x.Patch.Kb, x.Patch.Class, x.Patch.Severity, x.Patch.Approval, x.State, x.CreateDate, x.InstalledDate, x.Error)).ToListAsync(ct)
            : [];

    /// <summary>Approves, declines or takes back the decision for updates. It holds for every client, so only somebody who reaches all of them decides.</summary>
    public static async Task<Outcome<int>> DecideAsync(AppDbContext db, Actor actor, IReadOnlyList<long> ids, PatchApproval approval, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.PatchesManage) || !actor.ReachesAll)
        {
            return Outcome<int>.Denied();
        }

        var patches = await db.Patches.Where(p => ids.Contains(p.Id) && p.Approval != approval).ToListAsync(ct);
        foreach (var p in patches)
        {
            p.Approval = approval;
            p.DecidedDate = approval == PatchApproval.Open ? null : DateTime.UtcNow;
            p.DecidedUserId = approval == PatchApproval.Open ? null : actor.UserId;
            ActivityLog.Add(db, actor, "patch", approval switch { PatchApproval.Approved => "approve", PatchApproval.Declined => "decline", _ => "reopen" }, p.Kb ?? p.Title, p.Title);
        }

        await db.SaveChangesAsync(ct);
        await CountAsync(db, null, ct);
        return Outcome<int>.Success(patches.Count);
    }

    /// <summary>Asks clients to search for updates now.</summary>
    public static async Task<Outcome<int>> RequestScanAsync(AppDbContext db, Actor actor, long? clientId, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.PatchesManage))
        {
            return Outcome<int>.Denied();
        }

        var ids = await AccessRules.Clients(db, actor).Where(c => c.Status == ClientStatus.Active && (clientId == null || c.Id == clientId)).Select(c => c.Id).ToListAsync(ct);
        await db.Clients.Where(c => ids.Contains(c.Id)).ExecuteUpdateAsync(s => s.SetProperty(c => c.PatchScanRequested, true), ct);
        Agent.AgentLine.Wake(ids);
        return Outcome<int>.Success(ids.Count);
    }

    // ---- the rings ------------------------------------------------------------------------------------------------------------------

    /// <summary>The ring of a client: the first active one that has one of its groups (or is for everybody).</summary>
    public static PatchRing? RingOf(IEnumerable<PatchRing> rings, IReadOnlyCollection<long> groups)
        => rings.Where(r => r.IsActive).OrderBy(r => r.SortOrder).ThenBy(r => r.Id).FirstOrDefault(r => r.GroupIds.Count == 0 || r.GroupIds.Any(groups.Contains));

    /// <summary>
    /// Whether a ring installs an update now. A class the ring takes by itself: its delay after the update turned up. An approved one: its delay after the approval, so the rings stay one after
    /// the other – but an approval never makes an update later than it would have been without it.
    /// </summary>
    public static bool Allows(PatchRing ring, Patch patch, DateTime now)
        => patch.Approval != PatchApproval.Declined
            && ((ring.AutoClasses.Split(',').Contains(patch.Class) && patch.CreateDate.AddDays(ring.DelayDays) <= now)
                || (patch.Approval == PatchApproval.Approved && (patch.DecidedDate ?? patch.CreateDate).AddDays(ring.DelayDays) <= now));

    /// <summary>Whether Windows leaves the updates of a client to MatHub.</summary>
    public static async Task<bool> ManagesAsync(AppDbContext db, long clientId, CancellationToken ct = default)
    {
        var rings = await db.PatchRings.AsNoTracking().Where(r => r.IsActive).ToListAsync(ct);
        return rings.Count > 0 && RingOf(rings, await db.ClientGroupMembers.Where(m => m.ClientId == clientId).Select(m => m.ClientGroupId).ToListAsync(ct)) is { ManageWindowsUpdate: true };
    }

    public static async Task<IReadOnlyList<RingRow>?> RingsAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.PatchesView))
        {
            return null;
        }

        var rings = await db.PatchRings.AsNoTracking().OrderBy(r => r.SortOrder).ThenBy(r => r.Id).ToListAsync(ct);
        var clients = await AccessRules.Clients(db, actor).AsNoTracking().Where(c => c.Status == ClientStatus.Active).Select(c => new { c.Id, c.PatchesMissing }).ToListAsync(ct);
        var groups = await GroupsAsync(db, ct);
        var byRing = clients.Select(c => (Ring: RingOf(rings, groups.GetValueOrDefault(c.Id, []))?.Id, c.PatchesMissing)).ToLookup(x => x.Ring);
        return rings.Select(r => new RingRow(r, byRing[r.Id].Count(), byRing[r.Id].Count(x => x.PatchesMissing > 0))).ToList();
    }

    public static async Task<PatchRing?> RingAsync(AppDbContext db, Actor actor, long id, CancellationToken ct = default)
        => actor.Can(Permission.PatchesView) ? await db.PatchRings.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct) : null;

    public static async Task<Outcome<PatchRing>> SaveRingAsync(AppDbContext db, Actor actor, long? id, RingForm form, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.PatchesManage) || !actor.ReachesAll)
        {
            return Outcome<PatchRing>.Denied();
        }

        if (string.IsNullOrWhiteSpace(form.Name))
        {
            return Outcome<PatchRing>.Fail(Localization.Text.T("Common.NameRequired"));
        }

        var ring = id is { } existing ? await db.PatchRings.FirstOrDefaultAsync(r => r.Id == existing, ct) : new PatchRing();
        if (ring is null)
        {
            return Outcome<PatchRing>.Denied();
        }

        ring.Name = form.Name.Trim();
        ring.Description = Trim(form.Description, 1000);
        ring.GroupIds = [.. form.GroupIds.Distinct()];
        ring.AutoClasses = string.Join(',', PatchClasses.All.Where(form.AutoClasses.Contains));
        ring.DelayDays = Math.Clamp(form.DelayDays, 0, 365);
        ring.Reboot = form.Reboot;
        ring.RebootDeadlineHours = Math.Clamp(form.RebootDeadlineHours, 1, 720);
        ring.ManageWindowsUpdate = form.ManageWindowsUpdate;
        ring.IsActive = form.IsActive;
        ring.SortOrder = form.SortOrder;
        if (id is null)
        {
            db.PatchRings.Add(ring);
        }

        ActivityLog.Add(db, actor, "patch", id is null ? "create" : "update", ring.Name);
        await db.SaveChangesAsync(ct);
        return Outcome<PatchRing>.Success(ring);
    }

    /// <summary>The ring to start with: every client gets security and critical updates and definitions by itself, three days after they turned up.</summary>
    public static Task<Outcome<PatchRing>> AddUsualRingAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
        => SaveRingAsync(db, actor, null, new RingForm(Localization.Text.T("Rings.Usual.Name"), null, [], [PatchClasses.Security, PatchClasses.Critical, PatchClasses.Definition], 3, RebootBehaviour.Ask, 48, true, true, 100), ct);

    public static async Task<Outcome<string>> DeleteRingAsync(AppDbContext db, Actor actor, long id, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.PatchesManage) || !actor.ReachesAll || await db.PatchRings.FirstOrDefaultAsync(r => r.Id == id, ct) is not { } ring)
        {
            return Outcome<string>.Denied();
        }

        db.PatchRings.Remove(ring);
        ActivityLog.Add(db, actor, "patch", "delete", ring.Name);
        await db.SaveChangesAsync(ct);
        return Outcome<string>.Success(ring.Name);
    }

    // ---- the work --------------------------------------------------------------------------------------------------------------------

    /// <summary>The groups of every client.</summary>
    public static async Task<Dictionary<long, List<long>>> GroupsAsync(AppDbContext db, CancellationToken ct)
        => (await db.ClientGroupMembers.AsNoTracking().Select(m => new { m.ClientId, m.ClientGroupId }).ToListAsync(ct)).GroupBy(m => m.ClientId).ToDictionary(g => g.Key, g => g.Select(m => m.ClientGroupId).ToList());

    /// <summary>
    /// One round: per ring a job with the updates it allows for the clients that miss one, and the restarts Windows waits for. Left alone: a client with an open run
    /// of updates, for six hours after a failed one and an hour after one that worked, and one that has to restart first.
    /// </summary>
    public static async Task<int> PlanAsync(AppDbContext db, CancellationToken ct = default)
    {
        var rings = await db.PatchRings.AsNoTracking().Where(r => r.IsActive).ToListAsync(ct);
        if (rings.Count == 0)
        {
            return 0;
        }

        var now = DateTime.UtcNow;
        var groups = await GroupsAsync(db, ct);
        var clients = await db.Clients.AsNoTracking().Where(c => c.Status == ClientStatus.Active && (c.PatchesMissing > 0 || c.RebootPendingSince != null))
            .Select(c => new { c.Id, c.RebootPendingSince }).ToListAsync(ct);
        var ids = clients.Select(c => c.Id).ToList();
        var recent = await db.JobRuns.AsNoTracking()
            .Where(r => ids.Contains(r.ClientId) && (r.Job!.Kind == JobKind.PatchInstall || r.Job.Kind == JobKind.PatchRestart)
                && (r.Status == RunStatus.Queued || r.Status == RunStatus.Running || r.FinishedDate > now.AddHours(-6)))
            .Select(r => new { r.ClientId, r.Job!.Kind, r.Status, r.FinishedDate }).ToListAsync(ct);
        var open = recent.Where(r => r.Status is RunStatus.Queued or RunStatus.Running).Select(r => r.ClientId).ToHashSet();
        var installed = recent.Where(r => r.Kind == JobKind.PatchInstall && (r.Status == RunStatus.Failed || r.FinishedDate > now.AddHours(-1))).Select(r => r.ClientId).ToHashSet();
        var asked = recent.Where(r => r.Kind == JobKind.PatchRestart && r.FinishedDate > now.AddHours(-4)).Select(r => r.ClientId).ToHashSet();
        var missing = (await db.ClientPatches.AsNoTracking().Include(x => x.Patch).Where(x => ids.Contains(x.ClientId) && x.State != PatchState.Installed && x.Patch!.Approval != PatchApproval.Declined).ToListAsync(ct))
            .ToLookup(x => x.ClientId, x => x.Patch!);
        var jobs = 0;
        foreach (var byRing in clients.Where(c => !open.Contains(c.Id)).GroupBy(c => RingOf(rings, groups.GetValueOrDefault(c.Id, []))?.Id).Where(g => g.Key is not null))
        {
            var ring = rings.First(r => r.Id == byRing.Key);
            var install = new List<long>();
            var updates = new HashSet<string>();
            foreach (var c in byRing.Where(c => c.RebootPendingSince is null && !installed.Contains(c.Id)))
            {
                var allowed = missing[c.Id].Where(p => Allows(ring, p, now)).Select(p => p.UpdateId).ToList();
                if (allowed.Count > 0)
                {
                    install.Add(c.Id);
                    updates.UnionWith(allowed);
                }
            }

            if (install.Count > 0)
            {
                Add(db, JobKind.PatchInstall, Localization.Text.T("Patches.Job.Install", ring.Name), new AgentJob { Kind = JobKinds.PatchInstall, Arguments = string.Join(',', updates), TimeoutSeconds = 3 * 3600 }, install);
                jobs++;
            }

            if (ring.Reboot == RebootBehaviour.Never)
            {
                continue;
            }

            var due = byRing.Where(c => c.RebootPendingSince is not null).ToList();
            var force = due.Where(c => ring.Reboot == RebootBehaviour.Force || c.RebootPendingSince!.Value.AddHours(ring.RebootDeadlineHours) <= now).Select(c => c.Id).ToList();
            foreach (var (list, argument) in new[] { (force, "force"), (due.Select(c => c.Id).Except(force).Where(id => !asked.Contains(id)).ToList(), "ask") })
            {
                // forced ones too only once in four hours: the notice of 15 minutes has to end first
                var targets = list.Where(id => argument == "ask" || !recent.Any(r => r.ClientId == id && r.Kind == JobKind.PatchRestart && r.FinishedDate > now.AddMinutes(-30))).ToList();
                if (targets.Count > 0)
                {
                    Add(db, JobKind.PatchRestart, Localization.Text.T("Patches.Job.Restart"), new AgentJob { Kind = JobKinds.RestartAsk, Arguments = argument, TimeoutSeconds = 900 }, targets);
                    jobs++;
                }
            }
        }

        await db.SaveChangesAsync(ct);
        return jobs;
    }

    /// <summary>A person installs the approved and automatic updates of clients now, without waiting for ring delays or windows. Declined ones never.</summary>
    public static async Task<Outcome<int>> InstallNowAsync(AppDbContext db, Actor actor, IReadOnlyList<long> clientIds, long? patchId, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.PatchesManage))
        {
            return Outcome<int>.Denied();
        }

        var targets = await JobService.TargetsAsync(db, actor, clientIds, [], ct);
        if (await AccessRules.NeedsFactorAsync(db, actor, targets, ct))
        {
            return Outcome<int>.Fail(Localization.Text.T("Device.Error.SecondFactor"));
        }

        var rows = await db.ClientPatches.AsNoTracking().Where(x => targets.Contains(x.ClientId) && x.State != PatchState.Installed && x.Patch!.Approval != PatchApproval.Declined && (patchId == null || x.PatchId == patchId))
            .Select(x => new { x.ClientId, x.Patch!.UpdateId, x.Patch.Class }).ToListAsync(ct);
        if (patchId is null)
        {
            // drivers and new versions of Windows only when somebody chose exactly them
            rows = rows.Where(r => r.Class is not (PatchClasses.Driver or PatchClasses.Feature)).ToList();
        }

        if (rows.Count == 0)
        {
            return Outcome<int>.Fail(Localization.Text.T("Patches.Error.Nothing"));
        }

        var clients = rows.Select(r => r.ClientId).Distinct().ToList();
        Add(db, JobKind.PatchInstall, Localization.Text.T("Patches.Job.InstallNow"),
            new AgentJob { Kind = JobKinds.PatchInstall, Arguments = string.Join(',', rows.Select(r => r.UpdateId).Distinct()), TimeoutSeconds = 3 * 3600 }, clients, "manual");
        ActivityLog.Add(db, actor, "patch", "run", Localization.Text.T("Patches.Job.InstallNow"), Ui.ClientCount(clients.Count));
        await db.SaveChangesAsync(ct);
        Agent.AgentLine.Wake(clients);
        return Outcome<int>.Success(clients.Count);
    }

    private static void Add(AppDbContext db, JobKind kind, string name, AgentJob template, IReadOnlyList<long> clients, string origin = "patch")
        => db.Jobs.Add(new Job
        {
            Kind = kind, Name = Trim(name, 200)!, Origin = origin, TimeoutSeconds = template.TimeoutSeconds, Payload = JsonSerializer.Serialize(template, Json),
            Runs = clients.Select(id => new JobRun { ClientId = id }).ToList(),
        });

    private static string? Trim(string? text, int max)
    {
        var t = text?.Replace("\0", string.Empty, StringComparison.Ordinal).Trim();
        return string.IsNullOrEmpty(t) ? null : t.Length > max ? t[..max] : t;
    }
}
