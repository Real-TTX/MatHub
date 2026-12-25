using MatHub.Data;
using MatHub.Services.Access;
using MatHub.Services.Jobs;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Services.Devices;

/// <param name="When">now or window.</param>
/// <param name="Point">A PC: a restore point first. A virtual machine on a host MatHub knows: a checkpoint first.</param>
public sealed record FeatureChange(IReadOnlyList<string> Add, IReadOnlyList<string> Remove, string When, bool Point, bool Restart);

/// <summary>Roles and features of Windows: what a change brings along, and the job that makes it on one or several devices of the same kind.</summary>
public static class FeatureService
{
    private static bool Name(string n) => n.Length is > 0 and <= 120 && n.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    public static async Task<Outcome<FeaturePreview>> PreviewAsync(AppDbContext db, Actor actor, long clientId, IReadOnlyList<string> add, IReadOnlyList<string> remove, CancellationToken ct = default)
        => add.Concat(remove).All(Name)
            ? await DeviceService.ReadAsync<FeaturePreview>(db, actor, clientId, Permission.DevicesRoles, "features.preview", new { add, remove }, 180, ct)
            : Outcome<FeaturePreview>.Denied();

    /// <summary>The machine on a Hyper-V host of MatHub this device is (its name, the host): there a checkpoint can be made first.</summary>
    public static async Task<Client?> HostOfAsync(AppDbContext db, Client client, CancellationToken ct = default)
    {
        var host = DeviceState.CapabilitiesOf(client)?.VirtualHost?.Split('.')[0];
        return host is null ? null : await db.Clients.AsNoTracking().FirstOrDefaultAsync(c => c.Status == ClientStatus.Active && c.HasHyperV && c.Name.ToLower() == host.ToLower(), ct);
    }

    public static async Task<Outcome<Job>> ApplyAsync(AppDbContext db, Actor actor, IReadOnlyList<long> clientIds, FeatureChange change, CancellationToken ct = default)
    {
        if (change.Add.Count + change.Remove.Count is 0 or > 200 || !change.Add.Concat(change.Remove).All(Name) || clientIds.Count == 0)
        {
            return Outcome<Job>.Fail(Localization.Text.T("Features.Error.Nothing"));
        }

        var clients = new List<Client>();
        foreach (var id in clientIds.Distinct())
        {
            var open = await DeviceService.OpenAsync(db, actor, id, Permission.DevicesRoles, change: true, secondFactor: true, ct);
            if (!open.Ok)
            {
                return new Outcome<Job>(null, open.Error, open.NotAllowed);
            }

            clients.Add(open.Value!);
        }

        if (clients.Select(c => c.Kind == DeviceKind.Pc).Distinct().Count() > 1)
        {
            // the features of a PC and of a server have other names
            return Outcome<Job>.Fail(Localization.Text.T("Features.Error.Mixed"));
        }

        if (change.Point && change.When == "now")
        {
            foreach (var c in clients)
            {
                if (await HostOfAsync(db, c, ct) is { } host && (await DeviceService.OpenAsync(db, actor, host.Id, Permission.DevicesHyperV, change: true, ct: ct)).Ok)
                {
                    var machines = await DeviceService.QueryAsync<HyperVState>(host.Id, "hyperv.read", null, 90, ct);
                    if (machines.Value?.Machines?.FirstOrDefault(m => string.Equals(m.Name, c.Name, StringComparison.OrdinalIgnoreCase)) is { } machine)
                    {
                        var made = await DeviceService.DoAsync(db, actor, host.Id, "hyperv/checkpoint", new Dictionary<string, string> { ["name"] = machine.Name, ["id"] = machine.Id, ["label"] = Localization.Text.T("Features.Checkpoint") }, ct);
                        if (!made.Ok)
                        {
                            return Outcome<Job>.Fail(Localization.Text.T("Features.Error.Checkpoint", c.Name, made.Error ?? string.Empty));
                        }
                    }
                }
            }
        }

        var names = change.Add.Select(n => "+" + n).Concat(change.Remove.Select(n => "-" + n)).ToList();
        var name = Localization.Text.T("Jobs.Name.Features", string.Join(' ', names.Take(3)) + (names.Count > 3 ? " …" : string.Empty));
        var script = DeviceScripts.Job("features.do", new { add = change.Add, remove = change.Remove, point = change.Point, restart = change.Restart, text = Localization.Text.T("Jobs.Notice.Restart", 2) });
        return await JobService.CreateAsync(db, actor, new JobRequest(JobKind.Features, null, null, null, clientIds, [])
        {
            Work = new DeviceWork(name, script, 7200, SecondFactor: true), Start = change.When == "window" ? JobStart.Window : JobStart.Now,
        }, ct: ct);
    }
}
