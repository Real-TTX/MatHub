using MatHub.Data;
using MatHub.Protocol;
using MatHub.Services.Access;

namespace MatHub.Services.Devices;

/// <param name="Permission">What a person needs to see it.</param>
/// <param name="Has">Whether the device has it.</param>
/// <param name="Values">The values of the address the question takes (a search, a zone).</param>
public sealed record DeviceArea(string Key, string Icon, string Permission, Func<Client, DeviceCapabilities?, bool> Has, DeviceArea.Reader Read, bool Tab = false, params string[] Values)
{
    /// <summary>Asks the device for what the page shows.</summary>
    public delegate Task<Outcome<object>> Reader(AppDbContext db, Actor actor, DeviceArea area, long clientId, IReadOnlyDictionary<string, string> values, CancellationToken ct);

    /// <summary>The key of its name.</summary>
    public string Title => "Device.Area." + Key;

    public string View => "Areas/_" + char.ToUpperInvariant(Key[0]) + Key[1..];
}

/// <summary>THE list of the areas of a device: which ones there are, who sees them, when a device has them. Tabs, the card "On this device" and the menu follow it.</summary>
public static class DeviceAreas
{
    public static IReadOnlyList<DeviceArea> All { get; } =
    [
        new("docker", "whale", Permission.DevicesDocker, (c, _) => c.HasDocker, Ask<DockerState>(90), true),
        new("hyperv", "server", Permission.DevicesHyperV, (c, _) => c.HasHyperV, Ask<HyperVState>(90), true),
        new("features", "layers", Permission.DevicesRoles, (_, k) => k is not null, Ask<FeatureState>(120), true),
        new("remote", "monitor", Permission.DevicesRoles, (_, k) => k?.RemoteDesktopHost == true, Ask<RemoteState>(60)),
        new("rds", "users", Permission.DevicesSessions, (_, k) => Role(k, DeviceState.SessionHostRole, "RDS-Connection-Broker", "RDS-Licensing", "Remote-Desktop-Services"), Ask<RdsState>(120)),
        new("directory", "users", Permission.DevicesDirectory, (_, k) => Role(k, "AD-Domain-Services"), Ask<DirectoryState>(120), false, "search", "view"),
        new("dns", "globe", Permission.DevicesRoles, (_, k) => Role(k, "DNS"), Ask<DnsState>(90), false, "zone", "search"),
        new("dhcp", "network", Permission.DevicesRoles, (_, k) => Role(k, "DHCP"), Ask<DhcpState>(90), false, "scope", "search"),
        new("web", "globe", Permission.DevicesRoles, (_, k) => Role(k, "Web-Server"), Ask<WebState>(60)),
        new("shares", "folder", Permission.DevicesRoles, (c, k) => k is not null && (c.Kind != DeviceKind.Pc || k.Shares > 0), Ask<ShareState>(60)),
        new("certificates", "key", Permission.DevicesRoles, (c, k) => k is not null && c.Kind != DeviceKind.Pc, Ask<CertificateState>(60)),
    ];

    private static DeviceArea.Reader Ask<T>(int seconds) where T : class
        => async (db, actor, area, id, values, ct) =>
        {
            var answer = await DeviceService.ReadAsync<T>(db, actor, id, area.Permission, area.Key + ".read", values, seconds, ct);
            return new Outcome<object>(answer.Value, answer.Ok && answer.Value is null ? Localization.Text.T("Live.Error.NoAnswer") : answer.Error, answer.NotAllowed);
        };

    public static DeviceArea? Find(string? key) => All.FirstOrDefault(a => a.Key == key);

    /// <summary>Those the device has and the person may see.</summary>
    public static IReadOnlyList<DeviceArea> Of(Client client, Actor actor)
    {
        var can = DeviceState.CapabilitiesOf(client);
        return All.Where(a => actor.Can(a.Permission) && a.Has(client, can)).ToList();
    }

    public static bool Role(DeviceCapabilities? can, params string[] roles) => can?.Roles?.Any(roles.Contains) == true;
}
