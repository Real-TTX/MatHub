using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace MatHub.Services.Devices;

/// <summary>
/// The PowerShell that asks and changes devices (the files of <c>Services/Devices/Scripts</c>, built into the server): a new question needs no new agent. What a
/// person typed never becomes code: the values travel as base64 of JSON and are <c>$p</c> in the script.
/// </summary>
public static partial class DeviceScripts
{
    private static readonly ConcurrentDictionary<string, string> Files = new();

    /// <summary>The names of all scripts (<c>docker.read</c>).</summary>
    public static IReadOnlyList<string> Names { get; } = typeof(DeviceScripts).Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith("Device.", StringComparison.Ordinal)).Select(n => n[7..^4]).Order(StringComparer.Ordinal).ToList();

    public static string Source(string name) => Files.GetOrAdd(name, static n =>
    {
        using var stream = typeof(DeviceScripts).Assembly.GetManifestResourceStream($"Device.{n}.ps1") ?? throw new ArgumentException($"There is no device script \"{n}\".", nameof(name));
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal);
    });

    /// <summary>A question: the script puts its answer into <c>$data</c>, the agent brings it back as one line of JSON: <c>{"data": …}</c> or <c>{"error": "…"}</c>.</summary>
    public static string Query(string name, object? values = null)
        => Head(values) + "$data = $null\ntry {\n" + Source(name) + """

            [Console]::Out.WriteLine((ConvertTo-Json -InputObject @{ data = $data } -Depth 8 -Compress))
            } catch {
            [Console]::Out.WriteLine((ConvertTo-Json -InputObject @{ error = [string]$_.Exception.GetBaseException().Message } -Compress))
            }
            """;

    /// <summary>Work that takes longer: the script of a job. What it writes is the output of the run; an error ends it with 1.</summary>
    public static string Job(string name, object? values = null)
        => Head(values) + Reasons(name) + "try {\n" + Source(name) + "\n} catch {\n$said = [string]$_.Exception.GetBaseException().Message\nif ($reasons.ContainsKey($said)) { $said = $reasons[$said] }\nWrite-Output ('ERROR: ' + $said)\nexit 1\n}\nexit 0\n";

    /// <summary>The output of a job is read as it is: the reasons its script may give come along in the language of the person who starts it.</summary>
    private static string Reasons(string name)
    {
        var keys = ReasonRegex().Matches(Source("common") + Source(name)).Select(m => m.Groups[1].Value).Distinct().Where(k => Localization.TextCatalog.Entries.ContainsKey("Device.Reason." + k));
        return "$reasons = @{" + string.Join("; ", keys.Select(k => $"'mathub:{k}' = {Scripts.ScriptBlocks.Quote(Localization.Text.T("Device.Reason." + k))}")) + "}\n";
    }

    [System.Text.RegularExpressions.GeneratedRegex("'mathub:([a-z-]+)'")]
    private static partial System.Text.RegularExpressions.Regex ReasonRegex();

    private static string Head(object? values)
    {
        var json = JsonSerializer.Serialize(values ?? new { }, DeviceState.Json);
        return Source("common").TrimEnd() + "\n$p = ConvertFrom-Json ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('" + Convert.ToBase64String(Encoding.UTF8.GetBytes(json)) + "')))\n";
    }
}
