using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using MatHub.Data;
using MatHub.Protocol;
using MatHub.Services.Access;
using MatHub.Services.Agent;
using MatHub.Services.Clients;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Services.Devices;

/// <summary>
/// Carries a remote desktop between MatGate and a computer it cannot reach: MatGate opens <c>/api/tunnel/{token}</c>, the agent of the computer is asked for its side
/// (<see cref="LiveKinds.Tunnel"/>) and opens <c>/api/agent/v1/tunnel/{id}</c>; the bytes go from one to the other. Only in memory: a restart of MatHub ends them.
/// </summary>
public static class TunnelRelay
{
    /// <summary>As long as a working day: a session that breaks off comes back with the same address.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(10);

    private sealed record Way(long ClientId, long? UserId, int Port, DateTime Until);

    private sealed record Meeting(long ClientId, TaskCompletionSource<WebSocket> Agent, TaskCompletionSource End);

    private static readonly ConcurrentDictionary<string, Way> Ways = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<Guid, Meeting> Meetings = new();

    /// <summary>A way to a port of a computer; who has the token may use it. The caller has checked the person.</summary>
    public static string Open(long clientId, long? userId, int port)
    {
        foreach (var old in Ways.Where(w => w.Value.Until < DateTime.UtcNow).ToList())
        {
            Ways.TryRemove(old.Key, out _);
        }

        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        Ways[token] = new Way(clientId, userId, port, DateTime.UtcNow + Lifetime);
        return token;
    }

    public static void MapTunnels(this WebApplication app)
    {
        app.Map("/api/tunnel/{token}", async (string token, HttpContext http, IServiceScopeFactory scopes, IHostApplicationLifetime life) =>
        {
            if (!http.WebSockets.IsWebSocketRequest || !Ways.TryGetValue(token, out var way) || way.Until < DateTime.UtcNow || !await StillAllowedAsync(scopes, way, http.RequestAborted))
            {
                return Results.NotFound();
            }

            using var stop = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, life.ApplicationStopping);
            var id = Guid.NewGuid();
            var meeting = new Meeting(way.ClientId, new(TaskCreationOptions.RunContinuationsAsynchronously), new(TaskCreationOptions.RunContinuationsAsynchronously));
            Meetings[id] = meeting;
            try
            {
                // the agent answers this question only when the tunnel ends, or when it could not open it
                var request = System.Text.Json.JsonSerializer.Serialize(new TunnelRequest(id, way.Port), DeviceState.Json);
                var answer = AgentLine.AskAsync(way.ClientId, LiveKinds.Tunnel, request, TimeSpan.FromSeconds(20), stop.Token);
                if (await Task.WhenAny(meeting.Agent.Task, answer) == answer && !meeting.Agent.Task.IsCompleted)
                {
                    return Results.StatusCode(StatusCodes.Status502BadGateway);
                }

                using var gate = await http.WebSockets.AcceptWebSocketAsync();
                var watch = WatchAsync(scopes, way, stop);
                await CarryAsync(gate, await meeting.Agent.Task, stop.Token);
                await stop.CancelAsync();
                await watch;
                return Results.Empty;
            }
            catch (OperationCanceledException)
            {
                return Results.Empty;
            }
            finally
            {
                Meetings.TryRemove(id, out _);
                meeting.End.TrySetResult();
            }
        }).AllowAnonymous().DisableAntiforgery();
    }

    /// <summary>The side of the agent: it stays until the tunnel ends.</summary>
    public static async Task<IResult> AgentAsync(HttpContext http, long clientId, Guid id)
    {
        if (!http.WebSockets.IsWebSocketRequest || !Meetings.TryGetValue(id, out var meeting) || meeting.ClientId != clientId)
        {
            return Results.NotFound();
        }

        using var socket = await http.WebSockets.AcceptWebSocketAsync();
        if (meeting.Agent.TrySetResult(socket))
        {
            await meeting.End.Task;
        }

        return Results.Empty;
    }

    /// <summary>The person may still connect: as they are now, not as they were when the address was made.</summary>
    private static async Task<bool> StillAllowedAsync(IServiceScopeFactory scopes, Way way, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await StillAllowedAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), way.UserId, way.ClientId, ct);
    }

    internal static async Task<bool> StillAllowedAsync(AppDbContext db, long? userId, long clientId, CancellationToken ct = default)
    {
        if (await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.IsActive, ct) is not { } user)
        {
            return false;
        }

        var (permissions, all, groups) = await AccessRules.LoadAsync(db, user, ct);
        // the second factor was asked for when the address was made
        var actor = new Actor(user.Id, user.Role == UserRole.Admin, permissions, all, groups) { SecondFactor = true };
        return (await DeviceService.OpenAsync(db, actor, clientId, Permission.DevicesConnect, change: true, ct: ct)).Ok;
    }

    /// <summary>Ends an open tunnel soon after the person lost the right to it.</summary>
    private static async Task WatchAsync(IServiceScopeFactory scopes, Way way, CancellationTokenSource stop)
    {
        try
        {
            using var minute = new PeriodicTimer(TimeSpan.FromMinutes(1));
            while (await minute.WaitForNextTickAsync(stop.Token))
            {
                try
                {
                    if (!await StillAllowedAsync(scopes, way, stop.Token))
                    {
                        await stop.CancelAsync();
                    }
                }
                catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException && !stop.IsCancellationRequested)
                {
                    // the database is away for a moment: asked again in a minute
                }
            }
        }
        catch (Exception) when (stop.IsCancellationRequested)
        {
            // the tunnel is over
        }
    }

    private static async Task CarryAsync(WebSocket gate, WebSocket agent, CancellationToken ct)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var up = PumpAsync(gate, agent, end.Token);
        var down = PumpAsync(agent, gate, end.Token);
        await Task.WhenAny(up, down);
        // the other side learns that it is over before the sockets go
        using var soon = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        foreach (var socket in new[] { gate, agent }.Where(s => s.State is WebSocketState.Open or WebSocketState.CloseReceived))
        {
            try
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, soon.Token);
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or InvalidOperationException)
            {
                // gone already
            }
        }

        await end.CancelAsync();
        await Task.WhenAll(up, down);
    }

    private static async Task PumpAsync(WebSocket from, WebSocket to, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        try
        {
            while (true)
            {
                var got = await from.ReceiveAsync(buffer.AsMemory(), ct);
                if (got.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                await to.SendAsync(buffer.AsMemory(0, got.Count), WebSocketMessageType.Binary, got.EndOfMessage, ct);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or InvalidOperationException)
        {
            // one side went away: the tunnel is over
        }
    }
}
