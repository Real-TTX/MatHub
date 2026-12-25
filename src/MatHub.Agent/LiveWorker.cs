using System.Diagnostics;
using System.ServiceProcess;
using System.Text.Json;
using MatHub.Protocol;

namespace MatHub.Agent;

/// <summary>
/// The line that is always open: a call the server holds until there is something to do. A job then starts at once instead of at the next poll, and what
/// somebody looks at in MatHub right now (processes, services, events, the console) is answered – beside the jobs, so a long installation does not block it.
/// An older server (404) or one that cannot be reached: the polls go on as before.
/// </summary>
public sealed class LiveWorker(AgentClient client, AgentSignal signal, UiBroker broker, LoadMeter meter, ILogger<LiveWorker> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private const string Events = """
        $ErrorActionPreference = 'SilentlyContinue'
        $ProgressPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = [Text.Encoding]::UTF8
        $rows = @(Get-WinEvent -FilterHashtable @{ LogName = 'System', 'Application'; Level = 1, 2, 3; StartTime = (Get-Date).AddDays(-7) } -MaxEvents 150 | ForEach-Object {
            $m = [string]$_.Message; if ($m.Length -gt 600) { $m = $m.Substring(0, 600) + ' …' }
            [pscustomobject]@{ time = $_.TimeCreated.ToUniversalTime().ToString('o'); level = [int]$_.Level; log = $_.LogName; source = $_.ProviderName; id = $_.Id; message = $m } })
        ConvertTo-Json -InputObject $rows -Depth 3 -Compress
        """;

    /// <summary>
    /// A command of the console. It travels as text and is parsed on its own, so a wrong bracket is an error to read and not a broken frame; what goes to the other
    /// streams (errors, warnings, Write-Host) stands between the output, where it happened, instead of the XML PowerShell writes for them.
    /// </summary>
    public static string ConsoleScript(string? command)
        => $$"""
            $ProgressPreference = 'SilentlyContinue'
            [Console]::OutputEncoding = [Text.Encoding]::UTF8
            $code = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(command ?? string.Empty))}}'))
            try {
                & ([scriptblock]::Create($code)) *>&1 | ForEach-Object { if ($_ -is [Management.Automation.ErrorRecord]) { '! ' + $_.ToString() } else { $_ } } | Out-String -Width 160
            } catch { '! ' + $_.Exception.Message; exit 1 }
            """;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var answer = await client.WaitAsync(stoppingToken);
                if (answer is null)
                {
                    await Task.Delay(TimeSpan.FromMinutes(30), stoppingToken);
                    continue;
                }

                if (answer.Poll)
                {
                    signal.Wake();
                }

                foreach (var request in answer.Live)
                {
                    _ = AnswerAsync(request, stoppingToken);
                }

            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // the loop of the polls says that the server is not there; no two of the same message
                logger.LogDebug("The open line ended: {Message}", ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(ex is AgentRejectedException ? 300 : 20), stoppingToken).ContinueWith(_ => { }, CancellationToken.None);
            }
        }
    }

    private async Task AnswerAsync(LiveRequest request, CancellationToken ct)
    {
        LiveAnswer answer;
        try
        {
            answer = await RunAsync(request, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            answer = new LiveAnswer(false, ex.InnerException?.Message ?? ex.Message);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            await client.AnswerLiveAsync(request.Id, answer, ct);
        }
        catch (Exception ex)
        {
            logger.LogDebug("A live answer was not taken: {Message}", ex.Message);
        }
    }

    private async Task<LiveAnswer> RunAsync(LiveRequest request, CancellationToken ct)
    {
        var argument = request.Argument?.Trim() ?? string.Empty;
        switch (request.Kind)
        {
            case LiveKinds.Processes:
                return new LiveAnswer(true, JsonSerializer.Serialize(Processes(), Json));
            case LiveKinds.KillProcess:
                using (var process = Process.GetProcessById(int.Parse(argument, System.Globalization.CultureInfo.InvariantCulture)))
                {
                    process.Kill();
                    await process.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(10), ct);
                }

                return new LiveAnswer(true, null);
            case LiveKinds.Services:
                return new LiveAnswer(true, JsonSerializer.Serialize(Services(), Json));
            case LiveKinds.StartService:
            case LiveKinds.StopService:
            case LiveKinds.RestartService:
                await Task.Run(() => ChangeService(request.Kind, argument), ct);
                return new LiveAnswer(true, null);
            case LiveKinds.Events:
                var events = await PowerShell.RunAsync(Events, TimeSpan.FromSeconds(60), ct);
                return new LiveAnswer(events.ExitCode == 0, events.Output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith('[')) ?? "[]");
            case LiveKinds.Console:
                var result = await PowerShell.RunAsync(ConsoleScript(argument), TimeSpan.FromSeconds(60), ct);
                var output = result.Output.TrimEnd();
                return new LiveAnswer(result.ExitCode == 0 && !result.TimedOut, output.Length > 60000 ? output[^60000..] : output);
            case LiveKinds.Message:
                var reply = await broker.AskAsync(new UiDialog { Kind = UiKinds.Message, Title = "IT", Text = argument, Level = "info", TimeoutSeconds = 60 }, wait: false, ct);
                return reply.Answer == "nobody" ? new LiveAnswer(false, "nobody") : new LiveAnswer(true, null);
            case LiveKinds.Query:
                var query = Read<QueryRequest>(argument);
                return await PowerShell.QueryAsync(query.Script, TimeSpan.FromSeconds(Math.Clamp(query.Seconds, 5, 600)), ct);
            case LiveKinds.Load:
                return new LiveAnswer(true, JsonSerializer.Serialize(meter.History(), Json));
            case LiveKinds.Sessions:
                return new LiveAnswer(true, JsonSerializer.Serialize(Desktops.List(), Json));
            case LiveKinds.SessionPrograms:
                return new LiveAnswer(true, JsonSerializer.Serialize(Desktops.Programs(int.Parse(argument, System.Globalization.CultureInfo.InvariantCulture)), Json));
            case LiveKinds.Session:
                Desktops.Do(Read<SessionRequest>(argument));
                return new LiveAnswer(true, null);
            case LiveKinds.Sleep:
                Power.Sleep();
                return new LiveAnswer(true, null);
            case LiveKinds.Wake:
                await Power.WakeAsync(Read<WakeRequest>(argument), ct);
                return new LiveAnswer(true, null);
            case LiveKinds.Tunnel:
                // open is what the server waits for (its side of the line); the answer only says when it did not work
                await Remote.TunnelAsync(client, Read<TunnelRequest>(argument), logger, ct);
                return new LiveAnswer(true, null);
            case LiveKinds.Help:
                await Remote.HelpAsync(client, Read<HelpRequest>(argument), ct);
                return new LiveAnswer(true, null);
            default:
                return new LiveAnswer(false, $"This agent ({AgentInfo.Version}) does not know \"{request.Kind}\".");
        }
    }

    private static T Read<T>(string argument) where T : class
        => JsonSerializer.Deserialize<T>(argument, Json) ?? throw new InvalidOperationException("The request has no value.");

    private static List<object> Processes()
    {
        var rows = new List<(long Memory, object Row)>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    double? cpu = null;
                    DateTime? started = null;
                    try
                    {
                        cpu = Math.Round(p.TotalProcessorTime.TotalSeconds, 1);
                        started = p.StartTime.ToUniversalTime();
                    }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
                    {
                        // a protected process does not say
                    }

                    rows.Add((p.WorkingSet64, new { id = p.Id, name = p.ProcessName, memory = p.WorkingSet64, cpu, started, session = p.SessionId }));
                }
                catch (InvalidOperationException)
                {
                    // it ended meanwhile
                }
            }
        }

        return rows.OrderByDescending(r => r.Memory).Select(r => r.Row).ToList();
    }

    private static List<object> Services()
    {
        var rows = new List<object>();
        foreach (var s in ServiceController.GetServices().OrderBy(s => s.DisplayName, StringComparer.CurrentCultureIgnoreCase))
        {
            using (s)
            {
                string start;
                try
                {
                    start = s.StartType.ToString().ToLowerInvariant();
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    start = "unknown";
                }

                rows.Add(new { name = s.ServiceName, title = s.DisplayName, running = s.Status == ServiceControllerStatus.Running, state = s.Status.ToString().ToLowerInvariant(), start });
            }
        }

        return rows;
    }

    private static void ChangeService(string kind, string name)
    {
        if (string.Equals(name, AgentInfo.ServiceName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The agent does not stop itself.");
        }

        using var service = new ServiceController(name);
        var limit = TimeSpan.FromSeconds(40);

        // Windows stops what depends on a service together with it, but does not start it again: a restart does
        var depending = new List<string>();
        if (kind == LiveKinds.RestartService && service.Status != ServiceControllerStatus.Stopped)
        {
            Depending(name, depending);
        }

        if (kind is LiveKinds.StopService or LiveKinds.RestartService && service.Status != ServiceControllerStatus.Stopped)
        {
            service.Stop();
            service.WaitForStatus(ServiceControllerStatus.Stopped, limit);
        }

        if (kind is LiveKinds.StartService or LiveKinds.RestartService && service.Status != ServiceControllerStatus.Running)
        {
            service.Start();
            service.WaitForStatus(ServiceControllerStatus.Running, limit);
        }

        var failed = new List<string>();
        foreach (var other in depending)
        {
            using var controller = new ServiceController(other);
            try
            {
                if (controller.Status != ServiceControllerStatus.Running)
                {
                    controller.Start();
                    controller.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15));
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or System.ServiceProcess.TimeoutException)
            {
                // Windows may have started it by itself meanwhile
                controller.Refresh();
                if (controller.Status is not (ServiceControllerStatus.Running or ServiceControllerStatus.StartPending))
                {
                    failed.Add(controller.DisplayName);
                }
            }
        }

        if (failed.Count > 0)
        {
            throw new InvalidOperationException("Restarted, but not running again: " + string.Join(", ", failed));
        }
    }

    /// <summary>The running services that need this one, in the order they have to start: first those the others need.</summary>
    private static void Depending(string name, List<string> found)
    {
        // a controller of its own: Stop() of the caller's one uses the same list
        using var service = new ServiceController(name);
        foreach (var other in service.DependentServices)
        {
            using (other)
            {
                if (other.Status != ServiceControllerStatus.Stopped)
                {
                    found.Remove(other.ServiceName);
                    found.Add(other.ServiceName);
                    Depending(other.ServiceName, found);
                }
            }
        }
    }
}
