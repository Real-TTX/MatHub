using MatHub.Data;
using MatHub.Protocol;
using MatHub.Services.Access;
using MatHub.Services.Agent;
using MatHub.Services.Clients;
using MatHub.Services.Jobs;
using MatHub.Services.Security;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Services.Devices;

/// <summary>Who would be interrupted on a device.</summary>
public sealed record PowerTarget(long Id, string Name, DeviceKind Kind, bool Online, IReadOnlyList<string> People, bool CanWake, bool Protected);

/// <summary>Restart, shut down, sleep and wake up. Restart and shutdown are jobs (now, in a maintenance window, when nobody is signed in); a device that is off is woken by another one of its network.</summary>
public static class PowerService
{
    /// <summary>What a person chose: at once with a minute, or a quarter of an hour of notice; else the window or nobody signed in.</summary>
    public static readonly string[] Whens = ["now", "notice", "window", "idle"];

    public static async Task<Outcome<Job>> StopAsync(AppDbContext db, Actor actor, IReadOnlyList<long> clientIds, bool restart, string when, bool tell, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.DevicesPower) || !Whens.Contains(when))
        {
            return Outcome<Job>.Denied();
        }

        var request = new JobRequest(restart ? JobKind.Restart : JobKind.Shutdown, null, null, null, clientIds, [])
        {
            Start = when switch { "window" => JobStart.Window, "idle" => JobStart.Idle, _ => JobStart.Now },
            NoticeSeconds = when == "notice" || (when == "window" && tell) ? 900 : 60,
        };
        var job = await JobService.CreateAsync(db, actor, request, ct: ct);
        if (job.Ok && when == "idle")
        {
            // a session host takes nobody new while it waits; after the restart it does again
            foreach (var host in await db.Clients.Where(c => clientIds.Contains(c.Id) && c.IsSessionHost && db.JobRuns.Any(r => r.JobId == job.Value!.Id && r.ClientId == c.Id)).Select(c => c.Id).ToListAsync(ct))
            {
                await DeviceService.QueryAsync<object>(host, "rds.do", new { @do = "drain" }, 20, ct);
            }
        }

        return job;
    }

    public static async Task<Outcome<string>> SleepAsync(AppDbContext db, Actor actor, long clientId, CancellationToken ct = default)
    {
        var open = await DeviceService.OpenAsync(db, actor, clientId, Permission.DevicesPower, change: true, ct: ct);
        if (!open.Ok || open.Value!.Kind != DeviceKind.Pc)
        {
            return open.Ok ? Outcome<string>.Denied() : new Outcome<string>(null, open.Error, open.NotAllowed);
        }

        ActivityLog.Add(db, actor, "client", "sleep", open.Value.Name, clientId: clientId);
        await db.SaveChangesAsync(ct);
        var done = await DeviceService.NativeAsync<object>(clientId, LiveKinds.Sleep, null, 20, ct);
        return done.Ok ? Outcome<string>.Success(Localization.Text.T("Power.Did.sleep", open.Value.Name)) : Outcome<string>.Fail(done.Error!);
    }

    /// <summary>The device that would wake it up: online, on the line, in the same network.</summary>
    public static async Task<(long Id, string Name)?> WakerAsync(AppDbContext db, Client client, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(client.Networks) || string.IsNullOrEmpty(client.MacAddresses))
        {
            return null;
        }

        var networks = client.Networks.Split(',');
        var others = await db.Clients.AsNoTracking().Where(c => c.Id != client.Id && c.Status == ClientStatus.Active && c.Networks != null)
            .OrderByDescending(c => c.Kind != DeviceKind.Pc).ThenBy(c => c.Name).Select(c => new { c.Id, c.Name, c.Networks }).ToListAsync(ct);
        return others.FirstOrDefault(o => o.Networks!.Split(',').Intersect(networks).Any() && AgentLine.Connected(o.Id)) is { } found ? (found.Id, found.Name) : null;
    }

    public static async Task<Outcome<string>> WakeAsync(AppDbContext db, Actor actor, long clientId, CancellationToken ct = default)
    {
        var open = await DeviceService.OpenAsync(db, actor, clientId, Permission.DevicesPower, change: true, ct: ct);
        if (!open.Ok)
        {
            return new Outcome<string>(null, open.Error, open.NotAllowed);
        }

        var client = open.Value!;
        if (await WakerAsync(db, client, ct) is not { } waker)
        {
            return Outcome<string>.Fail(Localization.Text.T("Power.Error.NoWaker", client.Name));
        }

        ActivityLog.Add(db, actor, "client", "wake", client.Name, waker.Name, clientId);
        await db.SaveChangesAsync(ct);
        var request = new WakeRequest(client.MacAddresses!.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries), client.Networks!.Split(','));
        var done = await DeviceService.NativeAsync<object>(waker.Id, LiveKinds.Wake, request, 20, ct);
        return done.Ok ? Outcome<string>.Success(Localization.Text.T("Power.Did.wake", client.Name, waker.Name)) : Outcome<string>.Fail(done.Error!);
    }

    /// <summary>The devices of a choice with the people who are signed in there (the page asks before).</summary>
    public static async Task<IReadOnlyList<PowerTarget>> TargetsAsync(AppDbContext db, Actor actor, IReadOnlyList<long> clientIds, CancellationToken ct = default)
    {
        var rows = await AccessRules.Workable(db, actor).AsNoTracking().Where(c => clientIds.Contains(c.Id) && c.Status == ClientStatus.Active).OrderBy(c => c.Name).ToListAsync(ct);
        return rows.Select(c => new PowerTarget(c.Id, c.Name, c.Kind, ClientService.IsOnline(c.LastSeenDate), People(c), !string.IsNullOrEmpty(c.Networks) && !string.IsNullOrEmpty(c.MacAddresses), DeviceState.IsProtected(c))).ToList();
    }

    public static IReadOnlyList<string> People(Client c)
        => ClientService.IsOnline(c.LastSeenDate) ? DeviceState.SessionsOf(c.Sessions).Select(s => s.User[(s.User.LastIndexOf('\\') + 1)..]).Distinct(StringComparer.OrdinalIgnoreCase).ToList() : [];

    /// <summary>When the next maintenance window of the device opens; null: none applies to it.</summary>
    public static async Task<DateTime?> NextWindowAsync(AppDbContext db, long clientId, CancellationToken ct = default) => await MaintenanceWindows.NextAsync(db, clientId, DateTime.UtcNow, ct);
}
