using System.Net.Http.Json;
using MatHub.Data;
using MatHub.Localization;
using MatHub.Services.Access;
using MatHub.Services.Deployments;
using MatHub.Services.Mail;
using MatHub.Services.Reports;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Services.Security;

/// <summary>The work in the background beside the planner of the assignments: compliance, repairs, updates of Windows, alerts, the figures of the day and the reports by mail.</summary>
public sealed class ManagementService(IServiceScopeFactory scopes, MailService mail, IHttpClientFactory http, ILogger<ManagementService> logger) : BackgroundService
{
    private DateTime _failedSince = DateTime.UtcNow;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                // every part on its own: one that fails does not stop the others
                await PartAsync("compliance", async (db, ct) => { await ComplianceService.EvaluateAsync(db, null, ct); await ComplianceService.RepairAsync(db, ct); }, stoppingToken);
                await PartAsync("updates", (db, ct) => PatchService.PlanAsync(db, ct), stoppingToken);
                await PartAsync("alerts", AlertAsync, stoppingToken);
                await PartAsync("figures", FiguresAsync, stoppingToken);
                await PartAsync("reports", (db, ct) => ReportService.SendDueAsync(db, mail, ct), stoppingToken);
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // the app stops
        }
    }

    private async Task PartAsync(string name, Func<AppDbContext, CancellationToken, Task> work, CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            System.Globalization.CultureInfo.CurrentUICulture = await Planner.AdminCultureAsync(db, ct);
            await work(db, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "The background work \"{Part}\" failed; it tries again in a minute.", name);
        }
    }

    /// <summary>New findings of rules with an alert, and failed jobs when wanted: one message with everything of the round.</summary>
    private async Task AlertAsync(AppDbContext db, CancellationToken ct)
    {
        var settings = await SettingsStore.LoadAsync(db, ct);
        var now = DateTime.UtcNow;
        var findings = await db.Findings.Include(f => f.ComplianceRule).Include(f => f.Client).Where(f => f.AlertDate == null && f.ComplianceRule!.Alert).OrderBy(f => f.Client!.Name).Take(200).ToListAsync(ct);
        var failed = settings.AlertFailedJobs
            ? await db.JobRuns.AsNoTracking().Where(r => r.Status == RunStatus.Failed && r.FinishedDate > _failedSince && r.FinishedDate <= now).OrderBy(r => r.FinishedDate)
                .Select(r => new { r.Job!.Name, Client = r.Client!.Name, r.ExitCode }).Take(200).ToListAsync(ct)
            : [];
        _failedSince = now;
        if (findings.Count + failed.Count == 0)
        {
            return;
        }

        var lines = findings.Select(f => $"{f.Client!.Name}: {ComplianceService.NameOf(f.ComplianceRule!)}{(f.Detail is null ? string.Empty : $" ({f.Detail})")}")
            .Concat(failed.Select(f => $"{f.Client}: {f.Name} – {Text.T("Alerts.JobFailed")}{(f.ExitCode is { } code ? $" ({code})" : string.Empty)}")).ToList();
        var subject = lines.Count == 1 ? lines[0] : Text.T("Alerts.Subject", lines.Count);
        foreach (var to in ReportService.Addresses(settings.AlertRecipients))
        {
            mail.Enqueue(new OutgoingMail(to, to, "MatHub: " + subject, string.Join('\n', lines)));
        }

        if (settings.AlertWebhook is { Length: > 0 } hook)
        {
            using var client = http.CreateClient("alerts");
            using var response = await client.PostAsJsonAsync(hook, new { text = "MatHub: " + subject + (lines.Count > 1 ? "\n" + string.Join('\n', lines) : string.Empty), title = subject, items = lines }, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("The webhook of the alerts answered {Status}.", (int)response.StatusCode);
            }
        }

        foreach (var f in findings)
        {
            f.AlertDate = now;
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>The figures of the last days for the lines of the overview; they are of all clients, so only somebody who reaches all of them sees them.</summary>
    public static async Task<IReadOnlyList<DailyFigure>> LastDaysAsync(AppDbContext db, Actor actor, int days, CancellationToken ct = default)
    {
        if (!actor.ReachesAll || !actor.Can(Permission.ClientsView))
        {
            return [];
        }

        var from = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-days + 1);
        return await db.DailyFigures.AsNoTracking().Where(f => f.Day >= from).OrderBy(f => f.Day).ToListAsync(ct);
    }

    public static async Task FiguresAsync(AppDbContext db, CancellationToken ct = default)
    {
        var day = DateOnly.FromDateTime(DateTime.UtcNow);
        var start = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var active = db.Clients.Where(c => c.Status == ClientStatus.Active);
        var row = await db.DailyFigures.FirstOrDefaultAsync(f => f.Day == day, ct);
        if (row is null)
        {
            db.DailyFigures.Add(row = new DailyFigure { Day = day });
        }

        row.Clients = await active.CountAsync(ct);
        row.Compliant = await active.CountAsync(c => c.WorstFinding < RuleSeverity.Warning, ct);
        row.PatchesMissing = await active.SumAsync(c => c.PatchesMissing, ct);
        row.PatchesSecurity = await active.SumAsync(c => c.PatchesSecurity, ct);
        row.RunsSucceeded = await db.JobRuns.CountAsync(r => r.Status == RunStatus.Succeeded && r.FinishedDate >= start, ct);
        row.RunsFailed = await db.JobRuns.CountAsync(r => r.Status == RunStatus.Failed && r.FinishedDate >= start, ct);
        await db.SaveChangesAsync(ct);
    }
}
