using System.Linq.Expressions;
using MatHub.Data;
using MatHub.Protocol;
using MatHub.Services.Clients;

namespace MatHub.Services.Devices;

/// <summary>The one thing to know about a device in a list: off, a restart is needed, space is short, a service stopped, updates are missing … or in order.</summary>
public static class DeviceHints
{
    /// <summary>The state of an active device; the texts are <c>Device.Hint.*</c>.</summary>
    public static string Of(Client c) => Of(ClientService.IsOnline(c.LastSeenDate), c.RebootPendingSince is not null, c.DiskTotalBytes, c.DiskFreeBytes, c.StoppedServices, c.WorstFinding, c.PatchesSecurity);

    public static string Of(bool online, bool reboot, long? total, long? free, int stopped, RuleSeverity worst, int security)
        => !online ? "off"
            : total is > 0 && free * 10 < total ? "disk"
            : stopped > 0 ? "service"
            : worst == RuleSeverity.Critical ? "critical"
            : reboot ? "reboot"
            : security > 0 ? "updates"
            : "ok";

    /// <summary>The same as a filter: online, and something is to be done.</summary>
    public static Expression<Func<Client, bool>> Any(DateTime since)
        => c => c.Status == ClientStatus.Active && c.LastSeenDate > since
                && (c.RebootPendingSince != null || (c.DiskTotalBytes > 0 && c.DiskFreeBytes * 10 < c.DiskTotalBytes) || c.StoppedServices > 0 || c.WorstFinding == RuleSeverity.Critical || c.PatchesSecurity > 0);

    public static string Tone(string hint) => hint switch { "ok" => "ok", "off" => "plain", "critical" or "disk" => "error", _ => "warn" };

    /// <summary>Where the hint leads to.</summary>
    public static string? Link(string hint, long id) => hint switch
    {
        "updates" or "reboot" => $"/clients/{id}/patches",
        "critical" => $"/clients/{id}/security",
        "service" or "disk" => $"/clients/{id}",
        _ => null,
    };

    /// <summary>The roles people know, in the order of their weight (<c>Device.Role.*</c>).</summary>
    private static readonly (string Windows, string Key)[] Names =
    [
        (DeviceState.SessionHostRole, "host"), ("RDS-Connection-Broker", "broker"), ("Web-Server", "web"), ("DNS", "dns"), ("DHCP", "dhcp"),
        ("Print-Services", "print"), ("UpdateServices", "wsus"), ("AD-Certificate", "ca"), ("RDS-Licensing", "licensing"),
    ];

    public static IReadOnlyList<string> Roles(Client c)
    {
        var can = DeviceState.CapabilitiesOf(c);
        var list = new List<string>();
        if (c.Kind == DeviceKind.DomainController)
        {
            list.Add("dc");
        }

        list.AddRange(Names.Where(n => can?.Roles?.Contains(n.Windows) == true).Select(n => n.Key));
        if (c.HasHyperV)
        {
            list.Add("hyperv");
        }

        if (c.HasDocker)
        {
            list.Add("docker");
        }

        if (c.Kind != DeviceKind.Pc && can?.Shares > 0)
        {
            list.Add("files");
        }

        return list;
    }

    public static string RoleText(IEnumerable<string> roles) => string.Join(", ", roles.Select(r => Localization.Text.T("Device.Role." + r)));

    /// <summary>The state of an area of the device for the card "On this device"; null: nothing to say.</summary>
    public static string? StateOf(DeviceArea area, Client c, DeviceCapabilities? can) => area.Key switch
    {
        "docker" => can?.Docker is null ? Localization.Text.T("Device.State.Stopped") : Localization.Text.T("Device.State.Containers", c.Containers),
        "hyperv" => Localization.Text.T("Device.State.Machines", c.VirtualMachines),
        "remote" => Localization.Text.T(can?.RemoteDesktopOn == true ? "Device.State.On" : "Device.State.Off"),
        "shares" => can?.Shares is { } n ? Localization.Text.T("Device.State.Shares", n) : null,
        _ => null,
    };
}
