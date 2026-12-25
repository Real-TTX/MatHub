using System.Globalization;
using MatHub.Controls;
using MatHub.Data;
using MatHub.Services.Access;

namespace MatHub.Services.Devices;

/// <param name="Name">The name of the value in <see cref="DeviceAction.Fields"/>; its label is <c>Device.Field.*</c>.</param>
/// <param name="Kind">A kind of <c>mh-field</c>, or "file".</param>
public sealed record DeviceField(string Name, string Kind = "text", string? Value = null, string? Placeholder = null, string? Hint = null, string? Min = null, string? Max = null, string[]? Choices = null, int Length = 260, string? ShowIf = null);

/// <param name="Fixed">Values the address brings along (the name of the share a person is added to).</param>
/// <param name="Options">Fills the choices of its fields from the device.</param>
public sealed record DeviceForm(string Icon, DeviceField[] Fields, string[]? Fixed = null, Func<AppDbContext, Actor, long, IReadOnlyDictionary<string, string>, CancellationToken, Task<DeviceFormData>>? Load = null, string? Note = null);

/// <summary>What a form gets from the device: choices and values of its fields, or why it cannot be asked.</summary>
public sealed record DeviceFormData(IReadOnlyDictionary<string, IReadOnlyList<Choice>>? Options = null, IReadOnlyDictionary<string, string>? Values = null, string? Error = null);

/// <summary>THE list of the forms: an action of <see cref="DeviceActions"/> that needs more than a click has its page here (<c>/clients/{id}/do/{section}/{verb}</c>).</summary>
public static class DeviceForms
{
    private const string Compose = """
        services:
          web:
            image: nginx:alpine
            restart: unless-stopped
            ports:
              - "8080:80"
        """;

    private static readonly string[] Rights = ["read", "change", "full"];

    public static IReadOnlyDictionary<string, DeviceForm> All { get; } = new Dictionary<string, DeviceForm>(StringComparer.Ordinal)
    {
        ["docker/stack-save"] = new("whale", [new("name", Placeholder: "website", Length: 63), new("compose", "textarea", Compose, Length: 200_000)], ["version"], Load: StackAsync),
        ["docker/pull"] = new("download", [new("name", Placeholder: "nginx:alpine", Length: 255)]),
        ["hyperv/create"] = new("server",
            [new("name", Placeholder: "SRV-APP01", Length: 60), new("processors", "number", "2", Min: "1", Max: "64"), new("memory", "number", "4", Min: "1", Max: "1024"), new("disk", "number", "80", Min: "10", Max: "16000"), new("switch", "select"), new("iso", Placeholder: @"D:\ISO\server.iso")],
            Load: SwitchesAsync),
        ["hyperv/checkpoint"] = new("clock", [new("label", Length: 100)], ["name", "id"]),
        ["remote/allow"] = new("user", [new("account", Placeholder: @"FIRMA\anna.berger")]),
        ["shares/create"] = new("folder", [new("name", Placeholder: "Projekte", Length: 80), new("path", Placeholder: @"D:\Projekte"), new("account", Placeholder: @"FIRMA\Technik"), new("right", "radios", "change", Choices: Rights)]),
        ["shares/grant"] = new("user", [new("account", Placeholder: @"FIRMA\Technik"), new("right", "radios", "change", Choices: Rights)], ["name"]),
        ["web/site-create"] = new("globe", [new("name", Placeholder: "Intranet", Length: 80), new("path", Placeholder: @"C:\inetpub\intranet"), new("port", "number", "80", Min: "1", Max: "65535"), new("host", Placeholder: "intranet.firma.de"), new("certificate", "select")], Load: CertificatesAsync),
        ["dns/add"] = new("globe", [new("type", "select", "A", Choices: DnsRecord.Types), new("name", Placeholder: "drucker"), new("value", Placeholder: "10.0.0.20"), new("ttl", "number", "3600", Min: "30", Max: "604800")], ["zone"]),
        ["dhcp/scope-create"] = new("network", [new("name", Placeholder: "Büro", Length: 80), new("start", Placeholder: "10.0.10.50"), new("end", Placeholder: "10.0.10.200"), new("mask", Value: "255.255.255.0"), new("router", Placeholder: "10.0.10.1"), new("dns", Placeholder: "10.0.0.10")]),
        ["dhcp/reserve"] = new("network", [new("name", Placeholder: "drucker-eg", Length: 80), new("address", Placeholder: "10.0.10.20"), new("mac", Placeholder: "00-11-22-33-44-55")], ["scope"]),
        ["rds/collection-create"] = new("users", [new("name", Placeholder: "Büro", Length: 80), new("hosts", Placeholder: "rds01.firma.local, rds02.firma.local", Length: 1000)]),
        ["certificates/create"] = new("key", [new("name", Placeholder: "intranet.firma.de"), new("days", "number", "365", Min: "1", Max: "3650")]),
        ["certificates/import"] = new("key", [new("name", Length: 200), new("file", "file"), new("password", "password")]),
        ["directory/password"] = new("lock", [new("password", "password")], ["name"]),
        ["directory/group-add"] = new("users", [new("group", "select")], ["name"], GroupsAsync),
    };

    /// <summary>The choices that are fixed, worded: <c>Device.Option.*</c>, a record type as it is.</summary>
    public static IReadOnlyList<Choice> Fixed(DeviceField f)
        => (f.Choices ?? []).Select(c => new Choice(c, Localization.TextCatalog.Entries.ContainsKey("Device.Option." + c) ? Localization.Text.T("Device.Option." + c) : c)).ToList();

    private static async Task<DeviceFormData> StackAsync(AppDbContext db, Actor actor, long id, IReadOnlyDictionary<string, string> values, CancellationToken ct)
    {
        if (!values.TryGetValue("name", out var name) || name.Length == 0)
        {
            return new DeviceFormData();
        }

        var stack = await DeviceService.ReadAsync<DockerStack>(db, actor, id, Permission.DevicesDocker, "docker.stack", new { name }, 30, ct);
        return stack.Ok && stack.Value is { } s ? new DeviceFormData(Values: new Dictionary<string, string> { ["name"] = s.Name, ["compose"] = s.Compose, ["version"] = s.Version ?? string.Empty }) : new DeviceFormData(Error: stack.Error);
    }

    private static async Task<DeviceFormData> SwitchesAsync(AppDbContext db, Actor actor, long id, IReadOnlyDictionary<string, string> values, CancellationToken ct)
    {
        var host = await DeviceService.ReadAsync<HyperVState>(db, actor, id, Permission.DevicesHyperV, "hyperv.read", null, 90, ct);
        var switches = (host.Value?.Switches ?? []).Select(s => new Choice(s.Name, s.Name)).ToList();
        return new DeviceFormData(new Dictionary<string, IReadOnlyList<Choice>> { ["switch"] = switches }, switches.Count > 0 ? new Dictionary<string, string> { ["switch"] = switches[0].Value } : null, host.Error);
    }

    private static async Task<DeviceFormData> CertificatesAsync(AppDbContext db, Actor actor, long id, IReadOnlyDictionary<string, string> values, CancellationToken ct)
    {
        var all = await DeviceService.ReadAsync<CertificateState>(db, actor, id, Permission.DevicesRoles, "certificates.read", null, 30, ct);
        var list = (all.Value?.Items ?? []).Where(c => c is { Key: true, DaysLeft: > 0 })
            .Select(c => new Choice(c.Id, c.Name, Localization.Text.T("Device.Until", c.Until!.Value.ToString("d", CultureInfo.CurrentUICulture)))).ToList();
        return new DeviceFormData(new Dictionary<string, IReadOnlyList<Choice>> { ["certificate"] = list }, null, all.Error);
    }

    private static async Task<DeviceFormData> GroupsAsync(AppDbContext db, Actor actor, long id, IReadOnlyDictionary<string, string> values, CancellationToken ct)
    {
        var d = await DeviceService.ReadAsync<DirectoryState>(db, actor, id, Permission.DevicesDirectory, "directory.read", new { search = values.GetValueOrDefault("name") ?? string.Empty, view = string.Empty }, 120, ct);
        return new DeviceFormData(new Dictionary<string, IReadOnlyList<Choice>> { ["group"] = (d.Value?.Groups ?? []).Select(g => new Choice(g, g)).ToList() }, null, d.Error);
    }
}
