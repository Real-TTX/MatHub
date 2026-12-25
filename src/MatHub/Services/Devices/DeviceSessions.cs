using MatHub.Data;
using MatHub.Protocol;
using MatHub.Services.Access;
using MatHub.Services.Clients;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Services.Devices;

/// <summary>A session on a device, as the list shows it.</summary>
public sealed record SessionRow(long ClientId, string ClientName, DeviceKind Kind, bool Host, SessionInfo Session)
{
    /// <summary>The name without the domain: what people read.</summary>
    public string Name => DeviceSessions.ShortName(Session.User);

    public bool Active => Session.State == SessionStates.Active;

    /// <summary>Nothing was typed for a quarter of an hour.</summary>
    public bool Away => Active && Session.Idle >= 15;

    public string Key => $"{ClientId}-{Session.Id}";
}

/// <summary>A session host with its load.</summary>
public sealed record SessionHost(long Id, string Name, int Sessions, int? Cpu, int? Memory);

public sealed record SessionProgram(string Name, string Process, long Memory, int Count);

/// <summary>Who is signed in on the devices, and what can be done with a session. The list comes from the last call of the agents, a single session right from its device.</summary>
public static class DeviceSessions
{
    public static async Task<IReadOnlyList<SessionRow>?> ListAsync(AppDbContext db, Actor actor, long? clientId = null, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.DevicesSessions))
        {
            return null;
        }

        var since = DateTime.UtcNow - ClientService.OnlineWindow;
        var rows = await AccessRules.Clients(db, actor).AsNoTracking()
            .Where(c => c.Status == ClientStatus.Active && c.LastSeenDate > since && c.SessionCount > 0 && (clientId == null || c.Id == clientId))
            .Select(c => new { c.Id, c.Name, c.Kind, c.IsSessionHost, c.Sessions }).ToListAsync(ct);
        return rows.SelectMany(c => DeviceState.SessionsOf(c.Sessions).Select(s => new SessionRow(c.Id, c.Name, c.Kind, c.IsSessionHost, s)))
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.ClientName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static async Task<IReadOnlyList<SessionHost>> HostsAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.DevicesSessions))
        {
            return [];
        }

        var since = DateTime.UtcNow - ClientService.OnlineWindow;
        return await AccessRules.Clients(db, actor).AsNoTracking().Where(c => c.Status == ClientStatus.Active && c.IsSessionHost && c.LastSeenDate > since)
            .OrderBy(c => c.Name).Select(c => new SessionHost(c.Id, c.Name, c.SessionCount, c.LoadCpu, c.LoadMemory)).ToListAsync(ct);
    }

    /// <summary>The sessions of one device right now.</summary>
    public static async Task<Outcome<IReadOnlyList<SessionRow>>> NowAsync(AppDbContext db, Actor actor, long clientId, CancellationToken ct = default)
    {
        var open = await DeviceService.OpenAsync(db, actor, clientId, Permission.DevicesSessions, change: false, ct: ct);
        if (!open.Ok)
        {
            return new Outcome<IReadOnlyList<SessionRow>>(null, open.Error, open.NotAllowed);
        }

        var client = open.Value!;
        var now = await DeviceService.NativeAsync<List<SessionInfo>>(clientId, LiveKinds.Sessions, null, 20, ct);
        return now.Ok
            ? Outcome<IReadOnlyList<SessionRow>>.Success((now.Value ?? []).Select(s => new SessionRow(client.Id, client.Name, client.Kind, client.IsSessionHost, s)).ToList())
            : Outcome<IReadOnlyList<SessionRow>>.Fail(now.Error!);
    }

    public static async Task<Outcome<List<SessionProgram>>> ProgramsAsync(AppDbContext db, Actor actor, long clientId, int session, CancellationToken ct = default)
    {
        var open = await DeviceService.OpenAsync(db, actor, clientId, Permission.DevicesSessions, change: false, ct: ct);
        return open.Ok
            ? await DeviceService.NativeAsync<List<SessionProgram>>(clientId, LiveKinds.SessionPrograms, session.ToString(System.Globalization.CultureInfo.InvariantCulture), 30, ct)
            : new Outcome<List<SessionProgram>>(null, open.Error, open.NotAllowed);
    }

    /// <summary>Message, lock, disconnect, sign out, end a program. <paramref name="session"/> 0: everybody there (a message only).</summary>
    public static async Task<Outcome<string>> DoAsync(AppDbContext db, Actor actor, long clientId, int session, string action, string? text, CancellationToken ct = default)
    {
        if (action is not (SessionActions.Message or SessionActions.Lock or SessionActions.Disconnect or SessionActions.SignOut or SessionActions.End))
        {
            return Outcome<string>.Denied();
        }

        // a message changes nothing: it needs no second factor, on no device
        var open = await DeviceService.OpenAsync(db, actor, clientId, Permission.DevicesSessions, change: action != SessionActions.Message, ct: ct);
        if (!open.Ok)
        {
            return new Outcome<string>(null, open.Error, open.NotAllowed);
        }

        text = ClientService.Clean(text, 1000);
        if ((text is null && action is SessionActions.Message or SessionActions.End) || (session == 0 && action != SessionActions.Message))
        {
            return Outcome<string>.Fail(Localization.Text.T("Live.Error.Argument"));
        }

        var client = open.Value!;
        var who = DeviceState.SessionsOf(client.Sessions).FirstOrDefault(s => s.Id == session)?.User;
        ActivityLog.Add(db, actor, "client", "session-" + action, client.Name, string.Join(": ", new[] { who, text }.Where(x => x is not null)), clientId);
        await db.SaveChangesAsync(ct);
        var done = await DeviceService.NativeAsync<object>(clientId, LiveKinds.Session, new SessionRequest(session, action, text), 30, ct);
        if (!done.Ok)
        {
            return Outcome<string>.Fail(done.Error!);
        }

        if (action is SessionActions.Disconnect or SessionActions.SignOut)
        {
            // the list has it with the next call of the agent: soon
            Agent.AgentLine.Wake([clientId]);
        }

        return Outcome<string>.Success(Localization.Text.T("Sessions.Did." + action, who is null ? client.Name : ShortName(who)));
    }

    /// <summary>The name without the domain.</summary>
    public static string ShortName(string user) => user[(user.LastIndexOf('\\') + 1)..];
}

/// <param name="Single">The sessions of one device: without the column of the device.</param>
public sealed record SessionTable(IReadOnlyList<SessionRow> Rows, string Zone, bool Single);
