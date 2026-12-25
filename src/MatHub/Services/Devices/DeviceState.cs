using System.Text.Json;
using MatHub.Data;
using MatHub.Protocol;

namespace MatHub.Services.Devices;

/// <summary>What the agents say about their device: what it can do (with the inventory), who is signed in and how busy it is (with every call).</summary>
public static class DeviceState
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The role of a session host in the names of Windows.</summary>
    public const string SessionHostRole = "RDS-RD-Server";

    public static void Apply(Client client, DeviceCapabilities can)
    {
        client.Kind = can.Kind switch
        {
            DeviceKinds.DomainController => DeviceKind.DomainController,
            DeviceKinds.Server => DeviceKind.Server,
            _ => DeviceKind.Pc,
        };
        client.Capabilities = Write(can);
        client.HasDocker = can.Docker is not null || can.DockerInstalled == true;
        client.Containers = can.Containers ?? 0;
        client.HasHyperV = can.HyperV == true;
        client.VirtualMachines = can.VirtualMachines ?? 0;
        client.IsSessionHost = can.Roles?.Contains(SessionHostRole) == true;
        client.Networks = string.Join(',', (can.Networks ?? []).Where(n => System.Net.IPNetwork.TryParse(n, out _)).Take(20)) is { Length: > 0 } n ? n : null;
        // a PC has services that stop themselves for many reasons; on a server somebody misses them
        client.StoppedServices = client.Kind == DeviceKind.Pc ? 0 : can.StoppedServices?.Count ?? 0;
    }

    public static void Apply(Client client, PollRequest poll)
    {
        if (poll.Load is { } load)
        {
            client.LoadCpu = Math.Clamp(load.Cpu, 0, 100);
            client.LoadMemory = Math.Clamp(load.Memory, 0, 100);
        }

        if (poll.Sessions is { } sessions)
        {
            client.Sessions = sessions.Count == 0 ? null : Write(sessions.Take(500));
            client.SessionCount = sessions.Count;
        }
    }

    public static DeviceCapabilities? CapabilitiesOf(Client client) => Read<DeviceCapabilities>(client.Capabilities);

    public static IReadOnlyList<SessionInfo> SessionsOf(string? json) => Read<List<SessionInfo>>(json) ?? [];

    /// <summary>Protected: by a person, or because it holds the domain.</summary>
    public static bool IsProtected(Client client) => client.Protected || client.Kind == DeviceKind.DomainController;

    private static string Write<T>(T value) => JsonSerializer.Serialize(value, Json).Replace("\\u0000", string.Empty, StringComparison.Ordinal);

    private static T? Read<T>(string? json) where T : class
    {
        try
        {
            return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<T>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
