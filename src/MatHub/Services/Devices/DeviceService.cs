using System.Text.Json;
using System.Text.Json.Serialization;
using MatHub.Data;
using MatHub.Protocol;
using MatHub.Services.Access;
using MatHub.Services.Agent;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Services.Devices;

/// <summary>
/// The way to a device for everything of <c>Services/Devices</c>: may the person do this there (<see cref="OpenAsync"/>), a question to it
/// (<see cref="ReadAsync{T}"/>), a change on it (<see cref="DoAsync"/>, by the list of <see cref="DeviceActions"/>).
/// </summary>
public static class DeviceService
{
    private static readonly JsonSerializerOptions Json = new(DeviceState.Json) { NumberHandling = JsonNumberHandling.AllowReadingFromString };

    private sealed record Answer<T>(T? Data, string? Error);

    /// <summary>
    /// The active device when the person has the permission and reaches it. A change also needs that they may work on it (protected devices) and, for a protected
    /// device or where <paramref name="secondFactor"/> asks for it, a sign-in with a second factor.
    /// </summary>
    public static async Task<Outcome<Client>> OpenAsync(AppDbContext db, Actor actor, long clientId, string permission, bool change, bool secondFactor = false, CancellationToken ct = default)
    {
        if (!actor.Can(permission) || await AccessRules.Clients(db, actor).AsNoTracking().FirstOrDefaultAsync(c => c.Id == clientId && c.Status == ClientStatus.Active, ct) is not { } client)
        {
            return Outcome<Client>.Denied();
        }

        if (change && !await AccessRules.Workable(db, actor).AnyAsync(c => c.Id == clientId, ct))
        {
            return Outcome<Client>.Fail(Localization.Text.T("Device.Error.Protected"));
        }

        return change && (secondFactor || DeviceState.IsProtected(client)) && !actor.SecondFactor
            ? Outcome<Client>.Fail(Localization.Text.T("Device.Error.SecondFactor"))
            : Outcome<Client>.Success(client);
    }

    /// <summary>Asks the device something (nothing changes, nothing is logged).</summary>
    public static async Task<Outcome<T>> ReadAsync<T>(AppDbContext db, Actor actor, long clientId, string permission, string script, object? values = null, int seconds = 60, CancellationToken ct = default)
        where T : class
    {
        var open = await OpenAsync(db, actor, clientId, permission, change: false, ct: ct);
        return open.Ok ? await QueryAsync<T>(clientId, script, values, seconds, ct) : new Outcome<T>(null, open.Error, open.NotAllowed);
    }

    /// <summary>Does something on the device right away, or as a job when it takes longer. Written down before it happens.</summary>
    public static async Task<Outcome<DeviceDone>> DoAsync(AppDbContext db, Actor actor, long clientId, string key, IReadOnlyDictionary<string, string> form, CancellationToken ct = default)
    {
        if (!DeviceActions.All.TryGetValue(key, out var action))
        {
            return Outcome<DeviceDone>.Denied();
        }

        var open = await OpenAsync(db, actor, clientId, action.Permission, change: true, action.SecondFactor, ct);
        if (!open.Ok)
        {
            return new Outcome<DeviceDone>(null, open.Error, open.NotAllowed);
        }

        // only the values the action knows; a value is data for the script, never code
        var values = action.Fields.Where(form.ContainsKey).ToDictionary(f => f, f => form[f].Trim(), StringComparer.Ordinal);
        if (action.Required.FirstOrDefault(f => string.IsNullOrEmpty(values.GetValueOrDefault(f))) is not null)
        {
            return Outcome<DeviceDone>.Fail(Localization.Text.T("Live.Error.Argument"));
        }

        if (action.Check?.Invoke(values) is { } wrong)
        {
            return Outcome<DeviceDone>.Fail(Localization.Text.T(wrong));
        }

        values["do"] = key[(key.IndexOf('/') + 1)..];
        var what = string.Join(' ', action.Fields.Where(f => !DeviceActions.Silent.Contains(f)).Select(f => values.GetValueOrDefault(f)).Where(v => !string.IsNullOrEmpty(v)));
        if (action.Job is { } kind)
        {
            var name = Localization.Text.T(DeviceActions.Did(key), values.GetValueOrDefault(action.Fields.FirstOrDefault() ?? string.Empty) ?? string.Empty);
            var job = await Jobs.JobService.CreateAsync(db, actor, new Jobs.JobRequest(kind, null, null, null, [clientId], []) { Work = new Jobs.DeviceWork(name, DeviceScripts.Job(action.Script, values), action.Seconds, action.SecondFactor) }, ct: ct);
            return job.Ok ? Outcome<DeviceDone>.Success(new DeviceDone(name, null, job.Value!.Id)) : new Outcome<DeviceDone>(null, job.Error, job.NotAllowed);
        }

        ActivityLog.Add(db, actor, "client", "device", open.Value!.Name, Localization.Text.T(DeviceActions.Did(key), what), clientId);
        await db.SaveChangesAsync(ct);
        var answer = await QueryAsync<JsonElement?>(clientId, action.Script, values, action.Seconds, ct);
        if (!answer.Ok)
        {
            return Outcome<DeviceDone>.Fail(answer.Error!);
        }

        return Outcome<DeviceDone>.Success(new DeviceDone(Localization.Text.T(DeviceActions.Did(key), values.GetValueOrDefault(action.Fields.FirstOrDefault() ?? string.Empty) ?? string.Empty), answer.Value, null));
    }

    /// <summary>One question to the agent and its answer, read as <typeparamref name="T"/>. The caller has checked the person.</summary>
    internal static async Task<Outcome<T>> QueryAsync<T>(long clientId, string script, object? values, int seconds, CancellationToken ct)
    {
        var request = JsonSerializer.Serialize(new QueryRequest(DeviceScripts.Query(script, values), seconds), DeviceState.Json);
        var answer = await AgentLine.AskAsync(clientId, LiveKinds.Query, request, TimeSpan.FromSeconds(seconds + 10), ct);
        if (answer is null)
        {
            return Outcome<T>.Fail(Localization.Text.T("Live.Error.NoAnswer"));
        }

        if (!answer.Ok || answer.Data is null)
        {
            return Outcome<T>.Fail(Reason(answer.Data));
        }

        try
        {
            var read = JsonSerializer.Deserialize<Answer<T>>(answer.Data, Json);
            return read?.Error is { } error ? Outcome<T>.Fail(Reason(error)) : new Outcome<T>(read is null ? default : read.Data, null);
        }
        catch (JsonException ex)
        {
            return Outcome<T>.Fail(ex.Message);
        }
    }

    /// <summary>A native question of the agent (not a script): sessions, load.</summary>
    internal static async Task<Outcome<T>> NativeAsync<T>(long clientId, string kind, object? argument, int seconds, CancellationToken ct) where T : class
    {
        var text = argument as string ?? (argument is null ? null : JsonSerializer.Serialize(argument, DeviceState.Json));
        var answer = await AgentLine.AskAsync(clientId, kind, text, TimeSpan.FromSeconds(seconds), ct);
        if (answer is null)
        {
            return Outcome<T>.Fail(Localization.Text.T("Live.Error.NoAnswer"));
        }

        if (!answer.Ok)
        {
            return Outcome<T>.Fail(answer.Data == "nobody" ? Localization.Text.T("Live.Error.Nobody") : Reason(answer.Data));
        }

        return new Outcome<T>(answer.Data is null ? null : JsonSerializer.Deserialize<T>(answer.Data, Json), null);
    }

    /// <summary>What a device said about a failure; the reasons a script gives by name are worded here.</summary>
    private static string Reason(string? text)
    {
        var t = text?.Trim();
        if (string.IsNullOrEmpty(t))
        {
            return Localization.Text.T("Live.Error.NoAnswer");
        }

        return t.StartsWith("mathub:", StringComparison.Ordinal) && Localization.TextCatalog.Entries.ContainsKey("Device.Reason." + t[7..]) ? Localization.Text.T("Device.Reason." + t[7..]) : t;
    }
}

/// <param name="Message">What to tell the person.</param>
/// <param name="JobId">It goes on as this job.</param>
public sealed record DeviceDone(string Message, JsonElement? Data, long? JobId);
