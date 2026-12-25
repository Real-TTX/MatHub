using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using MatHub.Protocol;

namespace MatHub.Agent;

/// <summary>
/// The ways to a screen of this computer: a tunnel to its own remote desktop (the agent connects to the server and to the port, no port is opened to the network),
/// and the program that shows the screen of a person who agrees.
/// </summary>
public static class Remote
{
    /// <summary>Carries the bytes between the server and a port of this computer until one of them ends.</summary>
    public static async Task TunnelAsync(AgentClient client, TunnelRequest request, ILogger logger, CancellationToken ct)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var tcp = new TcpClient { NoDelay = true };
        await tcp.ConnectAsync("127.0.0.1", request.Port, ct);
        using var socket = await client.TunnelAsync(request.Id, ct);
        logger.LogInformation("A tunnel to port {Port} is open.", request.Port);
        var stream = tcp.GetStream();
        var up = Task.Run(async () =>
        {
            var buffer = new byte[64 * 1024];
            int read;
            while ((read = await stream.ReadAsync(buffer, end.Token)) > 0)
            {
                await socket.SendAsync(buffer.AsMemory(0, read), WebSocketMessageType.Binary, true, end.Token);
            }
        }, CancellationToken.None);
        var down = Task.Run(async () =>
        {
            var buffer = new byte[64 * 1024];
            while (true)
            {
                var got = await socket.ReceiveAsync(buffer.AsMemory(), end.Token);
                if (got.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                await stream.WriteAsync(buffer.AsMemory(0, got.Count), end.Token);
            }
        }, CancellationToken.None);
        await Task.WhenAny(up, down);
        await end.CancelAsync();
        await Task.WhenAll(up, down).ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        logger.LogInformation("The tunnel to port {Port} ended.", request.Port);
    }

    /// <summary>
    /// Fetches the program from the server and starts it in the session of the person. It lies in the folder of the agent, where people may read and start it but not
    /// change it. The person sees it and decides there.
    /// </summary>
    public static async Task HelpAsync(AgentClient client, HelpRequest request, CancellationToken ct)
    {
        var session = request.Session != 0 ? request.Session : Desktops.AtComputer() ?? throw new InvalidOperationException("nobody");
        var root = Path.Combine(AgentInfo.InstallDirectory, "help");
        CleanUp(root);
        var folder = Path.Combine(root, request.Id.ToString("N"));
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, Path.GetFileName(request.FileName));
        await client.DownloadAsync($"api/agent/v1/help/{request.Id}/file", file, ct);
        await using (var stream = File.OpenRead(file))
        {
            if (!string.Equals(Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct)), request.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The program does not match what the server announced.");
            }
        }

        Sessions.Start(session, file, $"\"{file}\"", folder);
    }

    /// <summary>What an earlier help left behind (a program that still runs keeps its file).</summary>
    private static void CleanUp(string root)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        foreach (var old in Directory.GetDirectories(root))
        {
            try
            {
                Directory.Delete(old, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // still open
            }
        }
    }
}
