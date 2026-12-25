using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MatHub.Data;
using MatHub.Protocol;
using MatHub.Services.Access;
using Microsoft.AspNetCore.DataProtection;

namespace MatHub.Services.Devices;

/// <param name="Url">The address that opens it (at MatGate); null: <paramref name="File"/>.</param>
/// <param name="File">A file for the remote desktop program of Windows, for an installation without MatGate.</param>
public sealed record Connection(string Name, string? Url, byte[]? File = null);

/// <summary>
/// To the screen of a device: a remote desktop and the help for the person who sits there. MatGate shows both in the browser; MatHub hands them over with its key
/// (<c>POST /api/handoff</c>) and gets an address that is good once. No password goes through MatHub: MatGate asks for it.
/// </summary>
public static class ConnectService
{
    public const string HttpClientName = "gate";

    private const string Purpose = "MatHub.GateKey";

    private sealed record Asked(long ClientId, string ClientName, int Session, Actor Actor, DateTime Until);

    private sealed record Program(long ClientId, string Path);

    private static readonly ConcurrentDictionary<string, Asked> Helps = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<Guid, Program> Programs = new();

    public static string Protect(IDataProtectionProvider protection, string key) => protection.CreateProtector(Purpose).Protect(key);

    public static async Task<bool> HasGateAsync(AppDbContext db) => await SettingsStore.LoadAsync(db) is { GateUrl: not null, GateKeyProtected: not null };

    /// <param name="baseUrl">Where MatGate and the browser reach MatHub.</param>
    public static async Task<Outcome<Connection>> RemoteDesktopAsync(AppDbContext db, IHttpClientFactory http, IDataProtectionProvider protection, Actor actor, long clientId, string baseUrl, CancellationToken ct = default)
    {
        var open = await DeviceService.OpenAsync(db, actor, clientId, Permission.DevicesConnect, change: true, ct: ct);
        if (!open.Ok)
        {
            return new Outcome<Connection>(null, open.Error, open.NotAllowed);
        }

        var client = open.Value!;
        var port = DeviceState.CapabilitiesOf(client)?.RemoteDesktopPort ?? 3389;
        // the name, not an address: a computer has several (a VPN, Docker), and the same private one may be somebody else's
        var host = client.Domain is { } domain && domain.Contains('.', StringComparison.Ordinal) ? $"{client.Name}.{domain}" : client.Name;
        ActivityLog.Add(db, actor, "client", "connect", client.Name, clientId: clientId);
        await db.SaveChangesAsync(ct);

        if (!await HasGateAsync(db))
        {
            var file = $"full address:s:{host}{(port == 3389 ? string.Empty : ":" + port.ToString(System.Globalization.CultureInfo.InvariantCulture))}\r\nprompt for credentials:i:1\r\nauthentication level:i:2\r\n";
            return Outcome<Connection>.Success(new Connection(client.Name, null, Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(file)).ToArray()));
        }

        var relay = new UriBuilder(baseUrl.TrimEnd('/') + "/api/tunnel/" + TunnelRelay.Open(clientId, actor.UserId, port));
        relay.Scheme = relay.Scheme == "https" ? "wss" : "ws";
        return await HandOffAsync(db, http, protection, client.Name, new { kind = "rdp", name = client.Name, host, port, relay = relay.Uri.ToString() }, ct);
    }

    /// <summary>
    /// QuickDesk for the person in a session: MatGate makes an invitation for the one who helps and calls back with the address of its program
    /// (<see cref="StartHelpAsync"/>), the agent starts it there, the person agrees.
    /// </summary>
    public static async Task<Outcome<Connection>> HelpAsync(AppDbContext db, IHttpClientFactory http, IDataProtectionProvider protection, Actor actor, long clientId, int session, string baseUrl, CancellationToken ct = default)
    {
        var open = await DeviceService.OpenAsync(db, actor, clientId, Permission.DevicesConnect, change: true, ct: ct);
        if (!open.Ok)
        {
            return new Outcome<Connection>(null, open.Error, open.NotAllowed);
        }

        if (!await HasGateAsync(db))
        {
            return Outcome<Connection>.Fail(Localization.Text.T("Connect.NoGate"));
        }

        if (!AgentLine(clientId))
        {
            return Outcome<Connection>.Fail(Localization.Text.T("Live.Error.NoAnswer"));
        }

        foreach (var old in Helps.Where(h => h.Value.Until < DateTime.UtcNow).ToList())
        {
            Helps.TryRemove(old.Key, out _);
        }

        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        Helps[token] = new Asked(clientId, open.Value!.Name, session, actor, DateTime.UtcNow.AddMinutes(10));
        return await HandOffAsync(db, http, protection, open.Value.Name, new { kind = "help", name = open.Value.Name, callback = baseUrl.TrimEnd('/') + "/api/help/" + token }, ct);
    }

    /// <summary>MatGate says where the program of the invitation is: MatHub fetches it and the agent starts it in the session.</summary>
    public static async Task<Outcome<string>> StartHelpAsync(AppDbContext db, IHttpClientFactory http, string folder, string token, string? program, CancellationToken ct = default)
    {
        if (!Helps.TryRemove(token, out var asked) || asked.Until < DateTime.UtcNow || !Uri.TryCreate(program, UriKind.Absolute, out var address)
            || (await SettingsStore.LoadAsync(db)).GateUrl is not { } gate)
        {
            return Outcome<string>.Denied();
        }

        // always from the MatGate of the settings, whatever address it knows itself by (a path that starts with // would name another host)
        var source = new Uri(gate);
        var from = new Uri(source, address.PathAndQuery);
        if (from.Scheme != source.Scheme || from.Authority != source.Authority)
        {
            return Outcome<string>.Denied();
        }

        var id = Guid.NewGuid();
        var root = Path.Combine(folder, "help");
        CleanUp(root);
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, id.ToString("N"));
        string name;
        string hash;
        try
        {
            using var client = http.CreateClient(HttpClientName);
            using var answer = await client.GetAsync(from, HttpCompletionOption.ResponseHeadersRead, ct);
            answer.EnsureSuccessStatusCode();
            // its name says where it connects to
            var sent = answer.Content.Headers.ContentDisposition;
            name = Path.GetFileName((sent?.FileNameStar ?? sent?.FileName ?? "QuickDesk.exe").Trim('"'));
            await using (var file = File.Create(path))
            {
                await answer.Content.CopyToAsync(file, ct);
            }

            await using var read = File.OpenRead(path);
            hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(read, ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return Outcome<string>.Fail(Localization.Text.T("Connect.GateSilent"));
        }

        Programs[id] = new Program(asked.ClientId, path);
        ActivityLog.Add(db, asked.Actor, "client", "help", asked.ClientName, clientId: asked.ClientId);
        await db.SaveChangesAsync(ct);
        var done = await DeviceService.NativeAsync<object>(asked.ClientId, LiveKinds.Help, new HelpRequest(id, asked.Session, name, hash), 90, ct);
        return done.Ok ? Outcome<string>.Success(asked.ClientName) : Outcome<string>.Fail(done.Error!);
    }

    /// <summary>The program for the agent that was asked to start it.</summary>
    public static string? ProgramFor(long clientId, Guid id) => Programs.TryGetValue(id, out var p) && p.ClientId == clientId && File.Exists(p.Path) ? p.Path : null;

    private static bool AgentLine(long clientId) => Agent.AgentLine.Connected(clientId);

    private static async Task<Outcome<Connection>> HandOffAsync(AppDbContext db, IHttpClientFactory http, IDataProtectionProvider protection, string name, object ticket, CancellationToken ct)
    {
        var settings = await SettingsStore.LoadAsync(db);
        try
        {
            using var client = http.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Post, settings.GateUrl!.TrimEnd('/') + "/api/handoff")
            {
                // small letters, as MatGate reads them
                Content = new StringContent(JsonSerializer.Serialize(ticket, DeviceState.Json), Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", protection.CreateProtector(Purpose).Unprotect(settings.GateKeyProtected!));
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(15));
            using var answer = await client.SendAsync(request, limit.Token);
            if (answer.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                return Outcome<Connection>.Fail(Localization.Text.T("Connect.GateKey"));
            }

            answer.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(limit.Token));
            // the address is one of MatGate, never another
            return json.RootElement.GetProperty("url").GetString() is { } url && url.StartsWith("/handoff/", StringComparison.Ordinal)
                ? Outcome<Connection>.Success(new Connection(name, settings.GateUrl.TrimEnd('/') + url))
                : Outcome<Connection>.Fail(Localization.Text.T("Connect.GateSilent"));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException or CryptographicException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return Outcome<Connection>.Fail(Localization.Text.T(ex is CryptographicException ? "Connect.GateKey" : "Connect.GateSilent"));
        }
    }

    private static void CleanUp(string root)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        foreach (var old in new DirectoryInfo(root).GetFiles().Where(f => f.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-1)))
        {
            foreach (var p in Programs.Where(p => p.Value.Path == old.FullName).ToList())
            {
                Programs.TryRemove(p.Key, out _);
            }

            try
            {
                old.Delete();
            }
            catch (IOException)
            {
                // still read
            }
        }
    }
}
