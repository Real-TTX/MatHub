using MatHub.Data;
using MatHub.Protocol;
using MatHub.Services.Access;

namespace MatHub.Services.Devices;

/// <param name="Permission">What a person needs to see it.</param>
/// <param name="Has">Whether the device has it.</param>
/// <param name="Values">The values of the address the question takes (a search, a zone).</param>
public sealed record DeviceArea(string Key, string Icon, string Permission, Func<Client, DeviceCapabilities?, bool> Has, Type State, bool Tab = false, int Seconds = 60, params string[] Values)
{
    /// <summary>The key of its name.</summary>
    public string Title => "Device.Area." + Key;

    public string View => "Areas/_" + char.ToUpperInvariant(Key[0]) + Key[1..];
}

/// <summary>THE list of the areas of a device: which ones there are, who sees them, when a device has them. Tabs, the card "On this device" and the menu follow it.</summary>
public static class DeviceAreas
{
    public static IReadOnlyList<DeviceArea> All { get; } =
    [
        new("docker", "whale", Permission.DevicesDocker, (c, _) => c.HasDocker, typeof(DockerState), true, 90),
        new("hyperv", "server", Permission.DevicesHyperV, (c, _) => c.HasHyperV, typeof(HyperVState), true, 90),
        new("features", "layers", Permission.DevicesRoles, (_, k) => k is not null, typeof(FeatureState), true, 120),
        new("remote", "monitor", Permission.DevicesRoles, (_, k) => k?.RemoteDesktopHost == true, typeof(RemoteState)),
        new("rds", "users", Permission.DevicesSessions, (_, k) => Role(k, DeviceState.SessionHostRole, "RDS-Connection-Broker", "RDS-Licensing", "Remote-Desktop-Services"), typeof(RdsState), Seconds: 120),
        new("directory", "users", Permission.DevicesDirectory, (_, k) => Role(k, "AD-Domain-Services"), typeof(DirectoryState), false, 120, "search", "view"),
        new("dns", "globe", Permission.DevicesRoles, (_, k) => Role(k, "DNS"), typeof(DnsState), false, 90, "zone", "search"),
        new("dhcp", "network", Permission.DevicesRoles, (_, k) => Role(k, "DHCP"), typeof(DhcpState), false, 90, "scope", "search"),
        new("web", "globe", Permission.DevicesRoles, (_, k) => Role(k, "Web-Server"), typeof(WebState)),
        new("shares", "folder", Permission.DevicesRoles, (c, k) => k is not null && (c.Kind != DeviceKind.Pc || k.Shares > 0), typeof(ShareState)),
        new("certificates", "key", Permission.DevicesRoles, (c, k) => k is not null && c.Kind != DeviceKind.Pc, typeof(CertificateState)),
    ];

    public static DeviceArea? Find(string? key) => All.FirstOrDefault(a => a.Key == key);

    /// <summary>Those the device has and the person may see.</summary>
    public static IReadOnlyList<DeviceArea> Of(Client client, Actor actor)
    {
        var can = DeviceState.CapabilitiesOf(client);
        return All.Where(a => actor.Can(a.Permission) && a.Has(client, can)).ToList();
    }

    public static bool Role(DeviceCapabilities? can, params string[] roles) => can?.Roles?.Any(roles.Contains) == true;
}
