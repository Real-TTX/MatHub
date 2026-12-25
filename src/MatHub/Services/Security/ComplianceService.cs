using System.Globalization;
using System.Text.Json;
using MatHub.Data;
using MatHub.Protocol;
using MatHub.Services.Access;
using MatHub.Services.Jobs;
using MatHub.Services.Packages;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Services.Security;

public sealed record RuleForm(string Name, RuleKind Kind, string Value, RuleSeverity Severity, IReadOnlyList<long> GroupIds, long? ScriptId, bool Alert, bool IsActive);

public sealed record RuleRow(ComplianceRule Rule, int Failed);

public sealed record FindingRow(long Id, long ClientId, string Client, long RuleId, string Rule, RuleSeverity Severity, string? Detail, DateTime Since, DateTime? Repaired);

/// <summary>What a rule looks at of a client.</summary>
public sealed record ComplianceFacts(
    SecurityInfo? Security, bool? SecureBoot, long? DiskTotal, long? DiskFree, DateTime? RebootPendingSince, DateTime? OldestSecurityPatch, bool PatchesKnown, string? OsBuild, DateTime? LastSeen,
    IReadOnlyList<(string Name, string? Version)> Matching, bool InventoryKnown, IReadOnlyList<PhysicalDiskInfo>? Disks);

/// <summary>Compliance: rules over what the agents report, the clients that fail them, the repair by a script. An unknown value is never a failure.</summary>
public static class ComplianceService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>What <see cref="ComplianceRule.Value"/> is for a kind: a number, a text, or nothing.</summary>
    public static bool NeedsNumber(RuleKind kind) => kind is RuleKind.SignatureAge or RuleKind.FreeDisk or RuleKind.RebootPending or RuleKind.SecurityPatches or RuleKind.LastSeen or RuleKind.LocalAdmins;

    public static bool NeedsText(RuleKind kind) => kind is RuleKind.OsBuild or RuleKind.SoftwareForbidden or RuleKind.SoftwareRequired;

    /// <summary>The name of a rule: its own, or what it checks.</summary>
    public static string NameOf(ComplianceRule r) => r.Name.Length > 0 ? r.Name : Localization.Text.T("Compliance.Rule." + r.Kind, r.Value);

    /// <summary>Checks a client: true = fulfilled, false = not (with what was found), null = not known.</summary>
    public static (bool? Ok, string? Detail) Check(RuleKind kind, string value, ComplianceFacts f, DateTime now)
    {
        var number = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 0;
        var s = f.Security;
        static (bool?, string?) Flag(bool? ok, string? detail = null) => (ok, ok == false ? detail : null);
        (bool?, string?) Age(DateTime? since) => since is { } d ? Flag((now - d).TotalDays <= number, Math.Floor((now - d).TotalDays).ToString(CultureInfo.InvariantCulture) + " d") : (true, null);
        switch (kind)
        {
            case RuleKind.Antivirus:
                return Flag(s?.AntivirusOn, s?.Antivirus);
            case RuleKind.SignatureAge:
                return s?.SignatureDate is null ? (null, null) : Age(s.SignatureDate);
            case RuleKind.Firewall:
                var profiles = new[] { ("Domain", s?.FirewallDomain), ("Private", s?.FirewallPrivate), ("Public", s?.FirewallPublic) };
                return profiles.Any(p => p.Item2 == false) ? (false, string.Join(", ", profiles.Where(p => p.Item2 == false).Select(p => p.Item1))) : profiles.All(p => p.Item2 is null) ? (null, null) : (true, null);
            case RuleKind.BitLocker:
                return Flag(s?.BitLocker);
            case RuleKind.SecureBoot:
                return Flag(f.SecureBoot);
            case RuleKind.Tpm:
                return s?.TpmVersion is null ? (null, null) : Flag(s.TpmVersion.StartsWith('2') && s.TpmReady != false, s.TpmVersion);
            case RuleKind.FreeDisk:
                if (f.DiskTotal is not > 0 || f.DiskFree is null)
                {
                    return (null, null);
                }

                var free = f.DiskFree.Value * 100.0 / f.DiskTotal.Value;
                return Flag(free >= number, Math.Floor(free).ToString(CultureInfo.InvariantCulture) + " %");
            case RuleKind.RebootPending:
                return Age(f.RebootPendingSince);
            case RuleKind.SecurityPatches:
                return f.PatchesKnown ? Age(f.OldestSecurityPatch) : (null, null);
            case RuleKind.OsBuild:
                return string.IsNullOrEmpty(f.OsBuild) ? (null, null) : Flag(WingetCatalog.CompareVersions(f.OsBuild, value) >= 0, f.OsBuild);
            case RuleKind.LastSeen:
                return f.LastSeen is null ? (null, null) : Age(f.LastSeen);
            case RuleKind.SoftwareForbidden:
                return !f.InventoryKnown ? (null, null) : Flag(f.Matching.Count == 0, string.Join(", ", f.Matching.Take(3).Select(m => (m.Name + " " + m.Version).Trim())));
            case RuleKind.SoftwareRequired:
                return f.InventoryKnown ? Flag(f.Matching.Count > 0) : (null, null);
            case RuleKind.DiskHealth:
                var bad = f.Disks?.Where(d => !string.IsNullOrEmpty(d.Health) && !string.Equals(d.Health, "Healthy", StringComparison.OrdinalIgnoreCase) && d.Health != "Unknown").ToList();
                return bad is null ? (null, null) : Flag(bad.Count == 0, string.Join(", ", bad.Select(d => d.Name + ": " + d.Health)));
            case RuleKind.LocalAdmins:
                return s?.LocalAdmins is null ? (null, null) : Flag(s.LocalAdmins.Count <= number, string.Join(", ", s.LocalAdmins.Take(6)));
            case RuleKind.SmbV1:
                return Flag(!s?.SmbV1);
            default:
                return (null, null);
        }
    }

    /// <summary>Checks the clients (one, or all active ones) against every rule: findings appear, keep their date while they last, and go.</summary>
    public static async Task EvaluateAsync(AppDbContext db, long? clientId = null, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var rules = await db.ComplianceRules.AsNoTracking().Where(r => r.IsActive).ToListAsync(ct);
        var clients = await db.Clients.AsNoTracking().Where(c => c.Status == ClientStatus.Active && (clientId == null || c.Id == clientId))
            .Select(c => new { c.Id, c.Security, c.Inventory, c.RebootPendingSince, c.LastPatchScanDate, c.PatchScanError, c.OsBuild, c.LastSeenDate, c.LastInventoryDate, c.Findings, c.WorstFinding }).ToListAsync(ct);
        var groups = rules.Any(r => r.GroupIds.Count > 0) ? await PatchService.GroupsAsync(db, ct) : [];
        var oldest = rules.Any(r => r.Kind == RuleKind.SecurityPatches)
            ? await db.ClientPatches.AsNoTracking().Where(x => (clientId == null || x.ClientId == clientId) && x.State != PatchState.Installed && x.Patch!.Approval != PatchApproval.Declined
                    && (x.Patch.Class == PatchClasses.Security || x.Patch.Class == PatchClasses.Critical))
                .GroupBy(x => x.ClientId).Select(g => new { g.Key, Since = g.Min(x => x.CreateDate) }).ToDictionaryAsync(x => x.Key, x => (DateTime?)x.Since, ct)
            : [];
        var software = new Dictionary<long, ILookup<long, (string, string?)>>();
        foreach (var r in rules.Where(r => r.Kind is RuleKind.SoftwareForbidden or RuleKind.SoftwareRequired && r.Value.Length > 0))
        {
            var pattern = $"%{Escape(r.Value)}%";
            software[r.Id] = (await db.ClientSoftware.AsNoTracking().Where(s => (clientId == null || s.ClientId == clientId) && EF.Functions.ILike(s.Name, pattern))
                .Select(s => new { s.ClientId, s.Name, s.Version }).ToListAsync(ct)).ToLookup(s => s.ClientId, s => (s.Name, s.Version));
        }

        var current = (await db.Findings.Where(f => clientId == null || f.ClientId == clientId).ToListAsync(ct)).ToDictionary(f => (f.ClientId, f.ComplianceRuleId));
        foreach (var c in clients)
        {
            var security = Read<SecurityInfo>(c.Security);
            var inventory = Read<InventoryPart>(c.Inventory);
            var system = inventory?.Disks?.FirstOrDefault(d => d.Name.StartsWith('C')) ?? inventory?.Disks?.FirstOrDefault();
            var mine = groups.GetValueOrDefault(c.Id, []);
            var count = 0;
            var worst = RuleSeverity.None;
            foreach (var r in rules.Where(r => r.GroupIds.Count == 0 || r.GroupIds.Any(mine.Contains)))
            {
                var facts = new ComplianceFacts(security, inventory?.SecureBoot, system?.TotalBytes, system?.FreeBytes, c.RebootPendingSince, oldest.GetValueOrDefault(c.Id),
                    c.LastPatchScanDate is not null && c.PatchScanError is null, c.OsBuild, c.LastSeenDate, software.TryGetValue(r.Id, out var found) ? [.. found[c.Id]] : [], c.LastInventoryDate is not null, inventory?.PhysicalDisks);
                var (ok, detail) = Check(r.Kind, r.Value, facts, now);
                if (ok != false)
                {
                    continue;
                }

                count++;
                worst = (RuleSeverity)Math.Max((int)worst, (int)r.Severity);
                detail = detail is { Length: > 300 } ? detail[..300] : string.IsNullOrEmpty(detail) ? null : detail;
                if (current.Remove((c.Id, r.Id), out var known))
                {
                    known.Detail = detail;
                }
                else
                {
                    db.Findings.Add(new Finding { ClientId = c.Id, ComplianceRuleId = r.Id, Detail = detail });
                }
            }

            if (c.Findings != count || c.WorstFinding != worst)
            {
                await db.Clients.Where(x => x.Id == c.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.Findings, count).SetProperty(y => y.WorstFinding, worst), ct);
            }
        }

        db.Findings.RemoveRange(current.Values);
        await db.SaveChangesAsync(ct);
    }

    private sealed record InventoryPart(IReadOnlyList<DiskInfo>? Disks, bool? SecureBoot, IReadOnlyList<PhysicalDiskInfo>? PhysicalDisks);

    public static T? Read<T>(string? json) where T : class
    {
        try
        {
            return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<T>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string Escape(string text) => text.Trim().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    /// <summary>Starts the repairs of the findings: the script of the rule, at most once a day per client.</summary>
    public static async Task<int> RepairAsync(AppDbContext db, CancellationToken ct = default)
    {
        var limit = DateTime.UtcNow.AddDays(-1);
        var workable = AccessRules.Workable(db, Actor.Arranged).Select(c => c.Id);
        var due = await db.Findings.Include(f => f.ComplianceRule).Where(f => workable.Contains(f.ClientId) && f.ComplianceRule!.ScriptId != null && (f.RepairDate == null || f.RepairDate < limit)).ToListAsync(ct);
        var jobs = 0;
        foreach (var byRule in due.GroupBy(f => f.ComplianceRuleId))
        {
            var rule = byRule.First().ComplianceRule!;
            var outcome = await JobService.CreateAsync(db, Actor.Arranged, new JobRequest(JobKind.Script, rule.ScriptId, null, null, byRule.Select(f => f.ClientId).ToList(), []), "compliance", ct: ct);
            foreach (var f in byRule)
            {
                f.RepairDate = DateTime.UtcNow;
            }

            jobs += outcome.Ok ? 1 : 0;
        }

        await db.SaveChangesAsync(ct);
        return jobs;
    }

    public static async Task<IReadOnlyList<RuleRow>?> RulesAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.ComplianceView))
        {
            return null;
        }

        var reach = AccessRules.Clients(db, actor).Select(c => c.Id);
        var rows = await db.ComplianceRules.AsNoTracking().Include(r => r.Script)
            .Select(r => new { Rule = r, Failed = db.Findings.Count(f => f.ComplianceRuleId == r.Id && reach.Contains(f.ClientId)) }).ToListAsync(ct);
        return rows.OrderByDescending(r => r.Failed > 0).ThenByDescending(r => r.Rule.Severity).ThenByDescending(r => r.Failed).ThenBy(r => NameOf(r.Rule)).Select(r => new RuleRow(r.Rule, r.Failed)).ToList();
    }

    public static async Task<IReadOnlyList<FindingRow>> FindingsAsync(AppDbContext db, Actor actor, long? clientId, long? ruleId, CancellationToken ct = default)
    {
        if (!actor.Can(clientId is null ? Permission.ComplianceView : Permission.ClientsView))
        {
            return [];
        }

        var reach = AccessRules.Clients(db, actor).Select(c => c.Id);
        var rows = await db.Findings.AsNoTracking().Include(f => f.ComplianceRule)
            .Where(f => reach.Contains(f.ClientId) && (clientId == null || f.ClientId == clientId) && (ruleId == null || f.ComplianceRuleId == ruleId))
            .OrderByDescending(f => f.ComplianceRule!.Severity).ThenBy(f => f.CreateDate).Take(2000)
            .Select(f => new { f, Client = f.Client!.Name }).ToListAsync(ct);
        return rows.Select(x => new FindingRow(x.f.Id, x.f.ClientId, x.Client, x.f.ComplianceRuleId, NameOf(x.f.ComplianceRule!), x.f.ComplianceRule!.Severity, x.f.Detail, x.f.CreateDate, x.f.RepairDate)).ToList();
    }

    public static async Task<ComplianceRule?> GetAsync(AppDbContext db, Actor actor, long id, CancellationToken ct = default)
        => actor.Can(Permission.ComplianceView) ? await db.ComplianceRules.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct) : null;

    public static async Task<Outcome<ComplianceRule>> SaveAsync(AppDbContext db, Actor actor, long? id, RuleForm form, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.ComplianceManage) || !actor.ReachesAll)
        {
            return Outcome<ComplianceRule>.Denied();
        }

        var value = form.Value.Trim();
        if (NeedsNumber(form.Kind) && (!double.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < 0 || n > 10000))
        {
            return Outcome<ComplianceRule>.Fail(Localization.Text.T("Compliance.Error.Number"));
        }

        if (NeedsText(form.Kind) && value.Length == 0)
        {
            return Outcome<ComplianceRule>.Fail(Localization.Text.T("Compliance.Error.Value"));
        }

        // the repair runs a script on every client that fails: only who may run it
        if (form.ScriptId is { } script && (!actor.Can(Permission.ScriptsRun) || !await db.Scripts.AnyAsync(s => s.Id == script, ct)))
        {
            return Outcome<ComplianceRule>.Fail(Localization.Text.T("Compliance.Error.Script"));
        }

        var rule = id is { } existing ? await db.ComplianceRules.FirstOrDefaultAsync(r => r.Id == existing, ct) : new ComplianceRule();
        if (rule is null)
        {
            return Outcome<ComplianceRule>.Denied();
        }

        rule.Name = form.Name.Trim();
        rule.Kind = form.Kind;
        rule.Value = NeedsNumber(form.Kind) || NeedsText(form.Kind) ? value : string.Empty;
        rule.Severity = form.Severity is RuleSeverity.None ? RuleSeverity.Warning : form.Severity;
        rule.GroupIds = [.. form.GroupIds.Distinct()];
        rule.ScriptId = form.ScriptId;
        rule.Alert = form.Alert;
        rule.IsActive = form.IsActive;
        if (id is null)
        {
            db.ComplianceRules.Add(rule);
        }

        ActivityLog.Add(db, actor, "compliance", id is null ? "create" : "update", NameOf(rule));
        await db.SaveChangesAsync(ct);
        await EvaluateAsync(db, null, ct);
        return Outcome<ComplianceRule>.Success(rule);
    }

    public static async Task<Outcome<string>> DeleteAsync(AppDbContext db, Actor actor, long id, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.ComplianceManage) || !actor.ReachesAll || await db.ComplianceRules.FirstOrDefaultAsync(r => r.Id == id, ct) is not { } rule)
        {
            return Outcome<string>.Denied();
        }

        var name = NameOf(rule);
        db.ComplianceRules.Remove(rule);
        ActivityLog.Add(db, actor, "compliance", "delete", name);
        await db.SaveChangesAsync(ct);
        await EvaluateAsync(db, null, ct);
        return Outcome<string>.Success(name);
    }

    /// <summary>The rules a new installation starts with (nothing is repaired or alerted until somebody switches it on).</summary>
    public static async Task SeedAsync(AppDbContext db, CancellationToken ct = default)
    {
        if (await db.ComplianceRules.IgnoreQueryFilters().AnyAsync(ct))
        {
            return;
        }

        void Add(RuleKind kind, RuleSeverity severity, string value = "") => db.ComplianceRules.Add(new ComplianceRule { Kind = kind, Severity = severity, Value = value });
        Add(RuleKind.Antivirus, RuleSeverity.Critical);
        Add(RuleKind.SignatureAge, RuleSeverity.Warning, "7");
        Add(RuleKind.Firewall, RuleSeverity.Critical);
        Add(RuleKind.BitLocker, RuleSeverity.Warning);
        Add(RuleKind.SecurityPatches, RuleSeverity.Critical, "30");
        Add(RuleKind.RebootPending, RuleSeverity.Warning, "7");
        Add(RuleKind.FreeDisk, RuleSeverity.Warning, "10");
        Add(RuleKind.DiskHealth, RuleSeverity.Critical);
        Add(RuleKind.SmbV1, RuleSeverity.Warning);
        Add(RuleKind.LastSeen, RuleSeverity.Info, "30");
        await db.SaveChangesAsync(ct);
    }
}
