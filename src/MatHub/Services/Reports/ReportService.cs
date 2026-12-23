using System.Globalization;
using System.Net.Mail;
using System.Text.Json;
using MatHub.Data;
using MatHub.Localization;
using MatHub.Services.Access;
using MatHub.Services.Clients;
using MatHub.Services.Mail;
using MatHub.Services.Security;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Services.Reports;

public enum ReportOperator
{
    Contains = 1,
    ContainsNot = 2,
    Equals = 3,
    Greater = 4,
    Less = 5,
    Empty = 6,
    NotEmpty = 7,
}

public sealed record ReportCondition(string Column, ReportOperator Operator, string Value);

public sealed record ReportForm(string Name, string? Description, ReportKind Kind, IReadOnlyList<string> Columns, IReadOnlyList<ReportCondition> Conditions, long? GroupId, ReportSchedule Schedule, string? Recipients);

public sealed record ReportTable(string Name, IReadOnlyList<string> Columns, IReadOnlyList<string> Heads, IReadOnlyList<IReadOnlyList<object?>> Rows, bool Cut);

public sealed record ReportListRow(long Id, string Name, string? Description, ReportKind Kind, ReportSchedule Schedule, DateTime? LastSent);

/// <summary>
/// Reports: a list (clients, software, updates, findings, jobs) with chosen columns and conditions, on the page, as Excel or CSV, or by mail. A report shows only the
/// clients the person reaches; one by mail those of the person who made it.
/// </summary>
public static class ReportService
{
    public const int MaxRows = 50000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The columns of a kind (their texts: Reports.Column.*); the first ones are chosen for a new report.</summary>
    public static readonly IReadOnlyDictionary<ReportKind, string[]> Columns = new Dictionary<ReportKind, string[]>
    {
        [ReportKind.Clients] = ["name", "state", "os", "build", "model", "serial", "user", "lastSeen", "findings", "patches", "patchesSecurity", "updates", "manufacturer", "domain", "ip", "mac", "cpu", "memoryGb", "diskGb", "diskFreePercent",
            "antivirus", "antivirusOn", "firewall", "bitLocker", "tpm", "secureBoot", "admins", "reboot", "agent", "tags", "description", "inventoryNumber", "assignedTo", "location", "costCenter", "supplier", "purchase", "warranty", "enrolled"],
        [ReportKind.Software] = ["program", "version", "publisher", "name", "available", "user", "os", "location"],
        [ReportKind.Patches] = ["name", "patch", "kb", "class", "severity", "patchState", "since", "installed", "approval", "error"],
        [ReportKind.Findings] = ["name", "rule", "severity", "detail", "since", "user", "location"],
        [ReportKind.Jobs] = ["job", "name", "runState", "started", "finished", "exitCode", "origin"],
    };

    public static List<ReportCondition> ConditionsOf(Report r) => ComplianceService.Read<List<ReportCondition>>(r.Conditions) ?? [];

    public static async Task<IReadOnlyList<ReportListRow>?> ListAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
        => actor.Can(Permission.ReportsView)
            ? await db.Reports.AsNoTracking().OrderBy(r => r.Name).Select(r => new ReportListRow(r.Id, r.Name, r.Description, r.Kind, r.Schedule, r.LastSentDate)).ToListAsync(ct)
            : null;

    public static async Task<Report?> GetAsync(AppDbContext db, Actor actor, long id, CancellationToken ct = default)
        => actor.Can(Permission.ReportsView) ? await db.Reports.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct) : null;

    public static async Task<Outcome<Report>> SaveAsync(AppDbContext db, Actor actor, long? id, ReportForm form, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.ReportsManage))
        {
            return Outcome<Report>.Denied();
        }

        if (string.IsNullOrWhiteSpace(form.Name))
        {
            return Outcome<Report>.Fail(Text.T("Common.NameRequired"));
        }

        var known = Columns[form.Kind];
        var columns = form.Columns.Where(known.Contains).Distinct().ToList();
        if (columns.Count == 0)
        {
            return Outcome<Report>.Fail(Text.T("Reports.Error.Columns"));
        }

        if (form.Schedule != ReportSchedule.None && Addresses(form.Recipients).Count == 0)
        {
            return Outcome<Report>.Fail(Text.T("Reports.Error.Recipients"));
        }

        var r = id is { } existing ? await db.Reports.FirstOrDefaultAsync(x => x.Id == existing, ct) : new Report();
        if (r is null)
        {
            return Outcome<Report>.Denied();
        }

        r.Name = form.Name.Trim();
        r.Description = string.IsNullOrWhiteSpace(form.Description) ? null : form.Description.Trim();
        r.Kind = form.Kind;
        r.Columns = string.Join(',', columns);
        r.Conditions = JsonSerializer.Serialize(form.Conditions.Where(c => known.Contains(c.Column) && (c.Operator is ReportOperator.Empty or ReportOperator.NotEmpty || !string.IsNullOrWhiteSpace(c.Value))).Take(10), Json);
        r.ClientGroupId = form.GroupId;
        r.Schedule = form.Schedule;
        r.Recipients = string.Join(", ", Addresses(form.Recipients));
        // the mails show what the person who set them up may see: whoever changes it is that person from now on
        r.CreateUserId = actor.UserId ?? r.CreateUserId;
        if (id is null)
        {
            db.Reports.Add(r);
        }

        ActivityLog.Add(db, actor, "report", id is null ? "create" : "update", r.Name);
        await db.SaveChangesAsync(ct);
        return Outcome<Report>.Success(r);
    }

    /// <summary>The reports most people want, as a start: devices, software, missing security updates, findings, warranties that end.</summary>
    public static async Task<Outcome<int>> AddUsualAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
    {
        var there = (await ListAsync(db, actor, ct) ?? []).Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        ReportForm[] usual =
        [
            Usual("Devices", ReportKind.Clients, ["name", "state", "os", "build", "model", "serial", "user", "lastSeen", "findings", "patchesSecurity"]),
            Usual("Protection", ReportKind.Clients, ["name", "user", "antivirus", "antivirusOn", "firewall", "bitLocker", "tpm", "secureBoot", "admins", "reboot"]),
            Usual("Warranty", ReportKind.Clients, ["name", "model", "serial", "inventoryNumber", "assignedTo", "location", "purchase", "warranty"], new ReportCondition("warranty", ReportOperator.Less, "90")),
            Usual("Software", ReportKind.Software, ["program", "version", "publisher", "name"]),
            Usual("Patches", ReportKind.Patches, ["name", "patch", "kb", "class", "severity", "since", "approval"], new ReportCondition("patchState", ReportOperator.ContainsNot, Text.T("Patches.State.installed"))),
            Usual("Findings", ReportKind.Findings, ["name", "rule", "severity", "detail", "since", "user"]),
        ];
        var added = 0;
        foreach (var form in usual.Where(f => !there.Contains(f.Name)))
        {
            if ((await SaveAsync(db, actor, null, form, ct)).NotAllowed)
            {
                return Outcome<int>.Denied();
            }

            added++;
        }

        return Outcome<int>.Success(added);
    }

    private static ReportForm Usual(string key, ReportKind kind, string[] columns, params ReportCondition[] conditions)
        => new(Text.T("Reports.Usual." + key), null, kind, columns, conditions, null, ReportSchedule.None, null);

    public static async Task<Outcome<string>> DeleteAsync(AppDbContext db, Actor actor, long id, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.ReportsManage) || await db.Reports.FirstOrDefaultAsync(x => x.Id == id, ct) is not { } r)
        {
            return Outcome<string>.Denied();
        }

        db.Reports.Remove(r);
        ActivityLog.Add(db, actor, "report", "delete", r.Name);
        await db.SaveChangesAsync(ct);
        return Outcome<string>.Success(r.Name);
    }

    // ---- the rows ------------------------------------------------------------------------------------------------------------------

    /// <summary>Runs a report for an actor: the rows it may see that fulfil every condition.</summary>
    public static async Task<ReportTable> RunAsync(AppDbContext db, Actor actor, Report r, CancellationToken ct = default)
    {
        var clients = AccessRules.Clients(db, actor).AsNoTracking();
        if (r.ClientGroupId is { } group)
        {
            clients = clients.Where(c => db.ClientGroupMembers.Any(m => m.ClientId == c.Id && m.ClientGroupId == group));
        }

        var conditions = ConditionsOf(r);
        var rows = await RowsAsync(db, clients, r.Kind, conditions, ct);
        var columns = r.Columns.Split(',').Where(Columns[r.Kind].Contains).ToList();
        var result = rows.Where(row => conditions.All(c => Fulfils(row.GetValueOrDefault(c.Column), c.Operator, c.Value))).Take(MaxRows + 1)
            .Select(row => (IReadOnlyList<object?>)columns.Select(c => row.GetValueOrDefault(c)).ToList()).ToList();
        return new ReportTable(r.Name, columns, columns.Select(c => Text.T("Reports.Column." + c)).ToList(), result.Take(MaxRows).ToList(), result.Count > MaxRows);
    }

    public static bool Fulfils(object? cell, ReportOperator op, string value)
    {
        var text = Show(cell, null);
        value = value.Trim();
        switch (op)
        {
            case ReportOperator.Empty:
                return text.Length == 0;
            case ReportOperator.NotEmpty:
                return text.Length > 0;
            case ReportOperator.Contains:
                return text.Contains(value, StringComparison.OrdinalIgnoreCase);
            case ReportOperator.ContainsNot:
                return !text.Contains(value, StringComparison.OrdinalIgnoreCase);
            case ReportOperator.Equals:
                return string.Equals(text, value, StringComparison.OrdinalIgnoreCase);
        }

        int? order = cell switch
        {
            null => null,
            DateTime d => Date(value) is { } v ? d.CompareTo(v.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)) : null,
            DateOnly d => Date(value) is { } v ? d.CompareTo(v) : null,
            int or long or double or decimal => double.TryParse(value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? Convert.ToDouble(cell, CultureInfo.InvariantCulture).CompareTo(n) : null,
            _ => Packages.WingetCatalog.CompareVersions(text, value),
        };
        return op == ReportOperator.Greater ? order > 0 : order < 0;
    }

    /// <summary>A day: 2026-12-24, 24.12.2026, or days from today (-30).</summary>
    private static DateOnly? Date(string value)
        => int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var days) ? DateOnly.FromDateTime(DateTime.UtcNow.AddDays(Math.Clamp(days, -36500, 36500)))
            : DateOnly.TryParseExact(value, ["yyyy-MM-dd", "d.M.yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    /// <summary>A cell as text (on the page, in CSV and for the conditions).</summary>
    public static string Show(object? cell, string? zone)
        => cell switch
        {
            null => string.Empty,
            string s => s,
            bool b => Text.T(b ? "Common.Yes" : "Common.No"),
            DateTime d => zone is null ? d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : Dates.Stamp(d, zone),
            DateOnly d => d.ToString("d", CultureInfo.CurrentUICulture),
            double d => d.ToString("0.#", CultureInfo.CurrentUICulture),
            _ => Convert.ToString(cell, CultureInfo.InvariantCulture) ?? string.Empty,
        };

    private static async Task<IEnumerable<Dictionary<string, object?>>> RowsAsync(AppDbContext db, IQueryable<Client> clients, ReportKind kind, List<ReportCondition> conditions, CancellationToken ct)
    {
        // more than the limit, so that a condition still finds something behind it; the page says when it was cut
        const int Load = 400000;
        string? Part(string column) => conditions.FirstOrDefault(c => c.Column == column && c.Operator is ReportOperator.Contains or ReportOperator.Equals && c.Column == column) is { } x ? $"%{ComplianceService.Escape(x.Value)}%" : null;
        switch (kind)
        {
            case ReportKind.Software:
                var q = db.ClientSoftware.AsNoTracking().Where(s => clients.Select(c => c.Id).Contains(s.ClientId));
                if (Part("program") is { } program)
                {
                    q = q.Where(s => EF.Functions.ILike(s.Name, program));
                }

                if (Part("publisher") is { } publisher)
                {
                    q = q.Where(s => EF.Functions.ILike(s.Publisher ?? string.Empty, publisher));
                }

                return (await q.OrderBy(s => s.Name).ThenBy(s => s.Client!.Name).Take(Load)
                        .Select(s => new { s.Name, s.Version, s.Publisher, Client = s.Client!.Name, s.AvailableVersion, User = s.Client.AssignedTo ?? s.Client.LastUser, s.Client.OperatingSystem, s.Client.Location }).ToListAsync(ct))
                    .Select(s => new Dictionary<string, object?>
                    {
                        ["program"] = s.Name, ["version"] = s.Version, ["publisher"] = s.Publisher, ["name"] = s.Client, ["available"] = s.AvailableVersion, ["user"] = s.User, ["os"] = Ui.Os(s.OperatingSystem), ["location"] = s.Location,
                    });
            case ReportKind.Patches:
                return (await db.ClientPatches.AsNoTracking().Where(x => clients.Select(c => c.Id).Contains(x.ClientId)).OrderBy(x => x.Client!.Name).ThenByDescending(x => x.Patch!.ReleasedDate).Take(Load)
                        .Select(x => new { Client = x.Client!.Name, x.Patch!.Title, x.Patch.Kb, x.Patch.Class, x.Patch.Severity, x.State, x.CreateDate, x.InstalledDate, x.Patch.Approval, x.Error }).ToListAsync(ct))
                    .Select(x => new Dictionary<string, object?>
                    {
                        ["name"] = x.Client, ["patch"] = x.Title, ["kb"] = x.Kb, ["class"] = Text.T("Patches.Class." + x.Class), ["severity"] = x.Severity is null ? null : Text.T("Patches.Severity." + x.Severity),
                        ["patchState"] = Text.T("Patches.State." + x.State.ToString().ToLowerInvariant()), ["since"] = x.CreateDate, ["installed"] = x.InstalledDate, ["approval"] = Text.T("Patches.Approval." + x.Approval), ["error"] = x.Error,
                    });
            case ReportKind.Findings:
                return (await db.Findings.AsNoTracking().Include(f => f.ComplianceRule).Where(f => clients.Select(c => c.Id).Contains(f.ClientId)).OrderBy(f => f.Client!.Name).Take(Load)
                        .Select(f => new { Client = f.Client!.Name, Rule = f.ComplianceRule!, f.Detail, f.CreateDate, User = f.Client.AssignedTo ?? f.Client.LastUser, f.Client.Location }).ToListAsync(ct))
                    .Select(f => new Dictionary<string, object?>
                    {
                        ["name"] = f.Client, ["rule"] = ComplianceService.NameOf(f.Rule), ["severity"] = Text.T("Compliance.Severity." + f.Rule.Severity), ["detail"] = f.Detail, ["since"] = f.CreateDate, ["user"] = f.User, ["location"] = f.Location,
                    });
            case ReportKind.Jobs:
                return (await db.JobRuns.AsNoTracking().Where(x => clients.Select(c => c.Id).Contains(x.ClientId)).OrderByDescending(x => x.Id).Take(Load)
                        .Select(x => new { Job = x.Job!.Name, Client = x.Client!.Name, x.Status, x.StartedDate, x.FinishedDate, x.ExitCode, x.Job.Origin }).ToListAsync(ct))
                    .Select(x => new Dictionary<string, object?>
                    {
                        ["job"] = x.Job, ["name"] = x.Client, ["runState"] = Text.T(JobUi.StatusKey(x.Status)), ["started"] = x.StartedDate, ["finished"] = x.FinishedDate, ["exitCode"] = x.ExitCode, ["origin"] = Text.T("Jobs.Origin." + x.Origin),
                    });
            default:
                return (await clients.OrderBy(c => c.Name).Take(Load).ToListAsync(ct)).Select(ClientRow);
        }
    }

    private static Dictionary<string, object?> ClientRow(Client c)
    {
        var s = ComplianceService.Read<Protocol.SecurityInfo>(c.Security);
        var state = c.Status switch { ClientStatus.Pending => "Pending", ClientStatus.Disabled => "Disabled", _ => ClientService.IsOnline(c.LastSeenDate) ? "Online" : "Offline" };
        bool? firewall = s is null || (s.FirewallDomain is null && s.FirewallPrivate is null && s.FirewallPublic is null) ? null : s.FirewallDomain != false && s.FirewallPrivate != false && s.FirewallPublic != false;
        bool? secureBoot = null;
        if (c.Inventory is { } inventory)
        {
            using var doc = JsonDocument.Parse(inventory);
            secureBoot = doc.RootElement.TryGetProperty("secureBoot", out var sb) && sb.ValueKind is JsonValueKind.True or JsonValueKind.False ? sb.GetBoolean() : null;
        }

        return new Dictionary<string, object?>
        {
            ["name"] = c.Name, ["state"] = Text.T("Clients.State." + state), ["os"] = c.OperatingSystem is null ? null : Ui.Os(c.OperatingSystem), ["build"] = c.OsBuild, ["model"] = c.Model, ["serial"] = c.SerialNumber,
            ["user"] = c.LastUser, ["lastSeen"] = c.LastSeenDate, ["findings"] = c.Findings, ["patches"] = c.PatchesMissing, ["patchesSecurity"] = c.PatchesSecurity, ["updates"] = c.UpdatesAvailable,
            ["manufacturer"] = c.Manufacturer, ["domain"] = c.Domain, ["ip"] = c.IpAddresses, ["mac"] = c.MacAddresses, ["cpu"] = c.Processor, ["memoryGb"] = c.MemoryBytes is { } m ? Math.Round(m / 1073741824.0) : null,
            ["diskGb"] = c.DiskTotalBytes is { } t ? Math.Round(t / 1073741824.0) : null, ["diskFreePercent"] = c.DiskTotalBytes is > 0 && c.DiskFreeBytes is { } f ? Math.Round(f * 100.0 / c.DiskTotalBytes.Value) : null,
            ["antivirus"] = s?.Antivirus, ["antivirusOn"] = s?.AntivirusOn, ["firewall"] = firewall, ["bitLocker"] = s?.BitLocker, ["tpm"] = s?.TpmVersion, ["secureBoot"] = secureBoot,
            ["admins"] = s?.LocalAdmins is null ? null : string.Join(", ", s.LocalAdmins), ["reboot"] = c.RebootPendingSince, ["agent"] = c.AgentVersion, ["tags"] = c.Tags, ["description"] = c.Description,
            ["inventoryNumber"] = c.InventoryNumber, ["assignedTo"] = c.AssignedTo, ["location"] = c.Location, ["costCenter"] = c.CostCenter, ["supplier"] = c.Supplier, ["purchase"] = c.PurchaseDate, ["warranty"] = c.WarrantyDate, ["enrolled"] = c.CreateDate,
        };
    }

    public static byte[] Excel(ReportTable t, string zone) => TableFile.Excel(t.Name, t.Heads, t.Rows, d => Dates.Local(d, zone), c => Show(c, zone));

    public static byte[] Csv(ReportTable t, string zone) => TableFile.Csv(t.Heads, t.Rows, c => Show(c, zone));

    // ---- by mail -------------------------------------------------------------------------------------------------------------------

    public static IReadOnlyList<string> Addresses(string? text)
        => (text ?? string.Empty).Split([',', ';', '\n', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(a => MailAddress.TryCreate(a, out _)).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList();

    /// <summary>The last moment a schedule was due (06:00: every day, on Mondays, on the first of the month), in local time.</summary>
    public static DateTime LastDue(ReportSchedule schedule, DateTime local)
    {
        var day = local.Date.AddHours(6) > local ? local.Date.AddDays(-1) : local.Date;
        return schedule switch
        {
            ReportSchedule.Weekly => day.AddDays(-(((int)day.DayOfWeek + 6) % 7)),
            ReportSchedule.Monthly => new DateTime(day.Year, day.Month, 1),
            _ => day,
        }
        + TimeSpan.FromHours(6);
    }

    public static async Task SendDueAsync(AppDbContext db, MailService mail, CancellationToken ct = default)
    {
        if (!mail.IsConfigured)
        {
            return;
        }

        var reports = await db.Reports.Where(r => r.Schedule != ReportSchedule.None && r.Recipients != null).ToListAsync(ct);
        foreach (var r in reports)
        {
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == r.CreateUserId && u.IsActive, ct);
            if (user is null)
            {
                continue;
            }

            var local = Dates.Local(DateTime.UtcNow, user.TimeZone);
            if (Dates.Local(r.LastSentDate ?? r.UpdateDate, user.TimeZone) >= LastDue(r.Schedule, local))
            {
                continue;
            }

            var (permissions, all, groups) = await AccessRules.LoadAsync(db, user, ct);
            var actor = new Actor(user.Id, user.Role == UserRole.Admin, permissions, all, groups);
            if (!actor.Can(Permission.ReportsView))
            {
                continue;
            }

            var table = await RunAsync(db, actor, r, ct);
            var file = new MailFile(string.Concat(r.Name.Where(c => !Path.GetInvalidFileNameChars().Contains(c) && c != '/')) + $" {local:yyyy-MM-dd}.xlsx", TableFile.ExcelType, Excel(table, user.TimeZone));
            foreach (var to in Addresses(r.Recipients))
            {
                mail.Enqueue(new OutgoingMail(to, to, "MatHub: " + r.Name, Text.T("Reports.Mail", r.Name, table.Rows.Count), file));
            }

            r.LastSentDate = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
    }
}
