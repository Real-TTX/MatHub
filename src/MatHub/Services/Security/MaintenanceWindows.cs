using MatHub.Data;
using MatHub.Services.Access;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Services.Security;

public sealed record WindowForm(string Name, IReadOnlyList<long> GroupIds, int Days, int StartMinute, int DurationMinutes, string TimeZone, bool IsActive);

/// <summary>
/// The maintenance windows: when MatHub may work by itself on a client. The queue is where it is decided (<see cref="ClosedAsync"/> in <c>JobService.TakeAsync</c>):
/// the planners make their jobs at any time, the agent gets them when a window opens.
/// </summary>
public static class MaintenanceWindows
{
    /// <summary>The origins of the work MatHub does by itself.</summary>
    public static readonly string[] Automatic = ["planner", "patch", "compliance"];

    /// <summary>Whether the window is open at a moment. A window that starts late in the evening goes on into the next day.</summary>
    public static bool IsOpen(MaintenanceWindow w, DateTime utc)
    {
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(w.TimeZone, out var found) ? found : TimeZoneInfo.Utc;
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        for (var back = 0; back <= 1; back++)
        {
            var start = local.Date.AddDays(-back).AddMinutes(w.StartMinute);
            if ((w.Days & (1 << (int)start.DayOfWeek)) != 0 && local >= start && local < start.AddMinutes(w.DurationMinutes))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether work of MatHub itself has to wait on this client: windows apply to it and none is open. A computer enrolled today is set up at once.</summary>
    public static async Task<bool> ClosedAsync(AppDbContext db, long clientId, DateTime utc, CancellationToken ct = default)
    {
        var windows = await db.MaintenanceWindows.AsNoTracking().Where(w => w.IsActive).ToListAsync(ct);
        if (windows.Count == 0 || await db.Clients.AnyAsync(c => c.Id == clientId && c.CreateDate > utc.AddDays(-1), ct))
        {
            return false;
        }

        var groups = await db.ClientGroupMembers.Where(m => m.ClientId == clientId).Select(m => m.ClientGroupId).ToListAsync(ct);
        var mine = windows.Where(w => w.GroupIds.Count == 0 || w.GroupIds.Intersect(groups).Any()).ToList();
        return mine.Count > 0 && !mine.Any(w => IsOpen(w, utc));
    }

    /// <summary>The next moment (in quarter hours, at most a week ahead) a window of the client is open; null: no window applies to it.</summary>
    public static async Task<DateTime?> NextAsync(AppDbContext db, long clientId, DateTime utc, CancellationToken ct = default)
    {
        var windows = await db.MaintenanceWindows.AsNoTracking().Where(w => w.IsActive).ToListAsync(ct);
        var groups = await db.ClientGroupMembers.Where(m => m.ClientId == clientId).Select(m => m.ClientGroupId).ToListAsync(ct);
        var mine = windows.Where(w => w.GroupIds.Count == 0 || w.GroupIds.Intersect(groups).Any()).ToList();
        if (mine.Count == 0)
        {
            return null;
        }

        if (mine.Any(w => IsOpen(w, utc)))
        {
            return utc;
        }

        var start = new DateTime(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, DateTimeKind.Utc);
        for (var minute = 0; minute <= 8 * 24 * 60; minute += 5)
        {
            if (start.AddMinutes(minute) is var at && at > utc && mine.Any(w => IsOpen(w, at)))
            {
                return at;
            }
        }

        return null;
    }

    public static async Task<IReadOnlyList<MaintenanceWindow>?> ListAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
        => actor.Can(Permission.PatchesView) ? await db.MaintenanceWindows.AsNoTracking().OrderBy(w => w.Name).ToListAsync(ct) : null;

    public static async Task<MaintenanceWindow?> GetAsync(AppDbContext db, Actor actor, long id, CancellationToken ct = default)
        => actor.Can(Permission.PatchesView) ? await db.MaintenanceWindows.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id, ct) : null;

    public static async Task<Outcome<MaintenanceWindow>> SaveAsync(AppDbContext db, Actor actor, long? id, WindowForm form, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.PatchesManage) || !actor.ReachesAll)
        {
            return Outcome<MaintenanceWindow>.Denied();
        }

        if (string.IsNullOrWhiteSpace(form.Name))
        {
            return Outcome<MaintenanceWindow>.Fail(Localization.Text.T("Common.NameRequired"));
        }

        if ((form.Days & 127) == 0)
        {
            return Outcome<MaintenanceWindow>.Fail(Localization.Text.T("Windows.Error.Days"));
        }

        var w = id is { } existing ? await db.MaintenanceWindows.FirstOrDefaultAsync(x => x.Id == existing, ct) : new MaintenanceWindow();
        if (w is null)
        {
            return Outcome<MaintenanceWindow>.Denied();
        }

        w.Name = form.Name.Trim();
        w.GroupIds = [.. form.GroupIds.Distinct()];
        w.Days = form.Days & 127;
        w.StartMinute = Math.Clamp(form.StartMinute, 0, 1439);
        w.DurationMinutes = Math.Clamp(form.DurationMinutes, 15, 1440);
        w.TimeZone = Dates.IsZone(form.TimeZone) ? form.TimeZone : "Europe/Berlin";
        w.IsActive = form.IsActive;
        if (id is null)
        {
            db.MaintenanceWindows.Add(w);
        }

        ActivityLog.Add(db, actor, "patch", id is null ? "create" : "update", w.Name);
        await db.SaveChangesAsync(ct);
        return Outcome<MaintenanceWindow>.Success(w);
    }

    public static async Task<Outcome<string>> DeleteAsync(AppDbContext db, Actor actor, long id, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.PatchesManage) || !actor.ReachesAll || await db.MaintenanceWindows.FirstOrDefaultAsync(x => x.Id == id, ct) is not { } w)
        {
            return Outcome<string>.Denied();
        }

        db.MaintenanceWindows.Remove(w);
        ActivityLog.Add(db, actor, "patch", "delete", w.Name);
        await db.SaveChangesAsync(ct);
        return Outcome<string>.Success(w.Name);
    }
}
