using System.Text.RegularExpressions;
using MatHub.Data;
using MatHub.Services.Access;

namespace MatHub.Services.Devices;

/// <param name="Permission">What the person needs.</param>
/// <param name="Fields">The values it takes, the one that names the thing first; nothing else reaches the device.</param>
/// <param name="Optional">Those of the fields that may be empty.</param>
/// <param name="Job">It takes longer: it runs as a job of this kind.</param>
/// <param name="SecondFactor">Only with a second factor, also on a device that is not protected.</param>
/// <param name="Check">The key of the text when a value is wrong, else null.</param>
public sealed record DeviceAction(string Permission, string[] Fields, string[]? Optional = null, JobKind? Job = null, int Seconds = 60, bool SecondFactor = false, Func<IReadOnlyDictionary<string, string>, string?>? Check = null)
{
    /// <summary>The script that does it: <c>docker/start</c> → <c>docker.do</c> with <c>$p.do = 'start'</c>.</summary>
    public string Script { get; init; } = string.Empty;

    public IEnumerable<string> Required => Fields.Where(f => Optional?.Contains(f) != true);
}

/// <summary>THE list of what a page may do on a device (area/verb). An entry, its branch in the script of the area and its text <c>Device.Did.*</c>: that is a new action.</summary>
public static partial class DeviceActions
{
    /// <summary>Values that are never written down.</summary>
    public static readonly IReadOnlySet<string> Silent = new HashSet<string>(StringComparer.Ordinal) { "password", "file", "compose", "version", "id", "text", "code" };

    private static readonly string[] Thing = ["name", "id"];

    public static IReadOnlyDictionary<string, DeviceAction> All { get; } = new Dictionary<string, DeviceAction>(StringComparer.Ordinal)
    {
        // Docker: a container by its id, a stack by its name
        ["docker/start"] = new(Permission.DevicesDocker, Thing),
        ["docker/stop"] = new(Permission.DevicesDocker, Thing, Seconds: 90),
        ["docker/restart"] = new(Permission.DevicesDocker, Thing, Seconds: 90),
        ["docker/remove"] = new(Permission.DevicesDocker, Thing, Seconds: 90),
        ["docker/image-remove"] = new(Permission.DevicesDocker, Thing, Seconds: 90),
        ["docker/pull"] = new(Permission.DevicesDocker, ["name"], Job: JobKind.Docker, Seconds: 3600, Check: v => ImageRegex().IsMatch(v["name"]) ? null : "Device.Error.Image"),
        ["docker/prune"] = new(Permission.DevicesDocker, [], Job: JobKind.Docker, Seconds: 1800),
        ["docker/stack-save"] = new(Permission.DevicesDocker, ["name", "compose", "version"], ["version"], JobKind.Docker, Seconds: 3600, Check: Stack),
        ["docker/stack-start"] = new(Permission.DevicesDocker, ["name"], Job: JobKind.Docker, Seconds: 1800, Check: Stack),
        ["docker/stack-stop"] = new(Permission.DevicesDocker, ["name"], Job: JobKind.Docker, Seconds: 600, Check: Stack),
        ["docker/stack-update"] = new(Permission.DevicesDocker, ["name"], Job: JobKind.Docker, Seconds: 3600, Check: Stack),
        ["docker/stack-remove"] = new(Permission.DevicesDocker, ["name"], Job: JobKind.Docker, Seconds: 600, Check: Stack),
        ["docker/install"] = new(Permission.DevicesDocker, [], Job: JobKind.Docker, Seconds: 3600, SecondFactor: true),

        // Hyper-V: a machine or a checkpoint by its id
        ["hyperv/start"] = new(Permission.DevicesHyperV, Thing),
        ["hyperv/shutdown"] = new(Permission.DevicesHyperV, Thing, Seconds: 180),
        ["hyperv/off"] = new(Permission.DevicesHyperV, Thing),
        ["hyperv/restart"] = new(Permission.DevicesHyperV, Thing, Seconds: 180),
        ["hyperv/save"] = new(Permission.DevicesHyperV, Thing, Seconds: 300),
        ["hyperv/checkpoint"] = new(Permission.DevicesHyperV, ["name", "id", "label"], ["label"], Seconds: 300),
        ["hyperv/revert"] = new(Permission.DevicesHyperV, ["name", "id"], Seconds: 300),
        ["hyperv/checkpoint-remove"] = new(Permission.DevicesHyperV, ["name", "id"], Seconds: 300),
        ["hyperv/create"] = new(Permission.DevicesHyperV, ["name", "processors", "memory", "disk", "switch", "iso"], ["switch", "iso"], JobKind.HyperV, 1800),
        ["hyperv/remove"] = new(Permission.DevicesHyperV, Thing, Seconds: 180),

        // the keyboard of a machine; what is typed is never written down
        ["hyperv/type"] = new(Permission.DevicesHyperV, ["name", "id", "text"], Check: v => v["text"].Length <= 200 ? null : "Device.Error.Text"),
        ["hyperv/key"] = new(Permission.DevicesHyperV, ["name", "id", "code"], Check: v => v["code"] is "13" or "9" or "27" or "38" or "40" or "8" ? null : "Live.Error.Argument"),
        ["hyperv/secure"] = new(Permission.DevicesHyperV, Thing),

        // remote desktop of the device itself
        ["remote/on"] = new(Permission.DevicesRoles, [], SecondFactor: true),
        ["remote/off"] = new(Permission.DevicesRoles, [], SecondFactor: true),
        ["remote/allow"] = new(Permission.DevicesRoles, ["account"], SecondFactor: true),
        ["remote/deny"] = new(Permission.DevicesRoles, ["account"], SecondFactor: true),

        ["shares/create"] = new(Permission.DevicesRoles, ["name", "path", "account", "right"]),
        ["shares/remove"] = new(Permission.DevicesRoles, ["name"]),
        ["shares/grant"] = new(Permission.DevicesRoles, ["name", "account", "right"]),
        ["shares/revoke"] = new(Permission.DevicesRoles, ["name", "account"]),
        ["shares/close"] = new(Permission.DevicesRoles, Thing),

        ["web/site-start"] = new(Permission.DevicesRoles, ["name"]),
        ["web/site-stop"] = new(Permission.DevicesRoles, ["name"]),
        ["web/site-create"] = new(Permission.DevicesRoles, ["name", "path", "port", "host", "certificate"], ["host", "certificate"]),
        ["web/site-remove"] = new(Permission.DevicesRoles, ["name"]),
        ["web/pool-start"] = new(Permission.DevicesRoles, ["name"]),
        ["web/pool-stop"] = new(Permission.DevicesRoles, ["name"]),
        ["web/pool-recycle"] = new(Permission.DevicesRoles, ["name"]),

        ["dns/add"] = new(Permission.DevicesRoles, ["name", "zone", "type", "value", "ttl"], ["ttl"]),
        ["dns/remove"] = new(Permission.DevicesRoles, ["name", "zone", "type", "value"]),

        ["dhcp/scope-create"] = new(Permission.DevicesRoles, ["name", "start", "end", "mask", "router", "dns"], ["router", "dns"]),
        ["dhcp/scope-on"] = new(Permission.DevicesRoles, ["name", "id"]),
        ["dhcp/scope-off"] = new(Permission.DevicesRoles, ["name", "id"]),
        ["dhcp/reserve"] = new(Permission.DevicesRoles, ["name", "scope", "address", "mac"]),
        ["dhcp/release"] = new(Permission.DevicesRoles, ["name", "scope", "address"], ["name"]),

        ["rds/drain"] = new(Permission.DevicesSessions, []),
        ["rds/allow"] = new(Permission.DevicesSessions, []),
        ["rds/collection-create"] = new(Permission.DevicesRoles, ["name", "hosts"], Job: JobKind.Device, Seconds: 1800),

        ["certificates/create"] = new(Permission.DevicesRoles, ["name", "days"]),
        ["certificates/import"] = new(Permission.DevicesRoles, ["name", "file", "password"], ["password"], SecondFactor: true),
        ["certificates/remove"] = new(Permission.DevicesRoles, Thing),

        // the people of the domain
        ["directory/unlock"] = new(Permission.DevicesDirectory, ["name"], SecondFactor: true),
        ["directory/enable"] = new(Permission.DevicesDirectory, ["name"], SecondFactor: true),
        ["directory/disable"] = new(Permission.DevicesDirectory, ["name"], SecondFactor: true),
        ["directory/password"] = new(Permission.DevicesDirectory, ["name", "password"], SecondFactor: true),
        ["directory/group-add"] = new(Permission.DevicesDirectory, ["name", "group"], SecondFactor: true),
        ["directory/group-remove"] = new(Permission.DevicesDirectory, ["name", "group"], SecondFactor: true),
    }.ToDictionary(x => x.Key, x => x.Value with { Script = x.Key[..x.Key.IndexOf('/')] + ".do" }, StringComparer.Ordinal);

    /// <summary>The key of the sentence that says what was done.</summary>
    public static string Did(string key) => "Device.Did." + key.Replace('/', '.');

    private static string? Stack(IReadOnlyDictionary<string, string> v) => StackRegex().IsMatch(v["name"]) ? null : "Device.Error.StackName";

    /// <summary>What compose takes as the name of a project (it is also the name of a folder).</summary>
    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,62}$")]
    private static partial Regex StackRegex();

    [GeneratedRegex("^[a-zA-Z0-9][a-zA-Z0-9._/:@-]{0,254}$")]
    private static partial Regex ImageRegex();
}
