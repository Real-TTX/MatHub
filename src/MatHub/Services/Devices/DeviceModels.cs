namespace MatHub.Services.Devices;

// What the scripts of Services/Devices/Scripts answer (camelCase JSON). A list is never null for the pages: an empty one stands for "nothing there".

public sealed record DockerContainer(string Id, string Name, string Image, string State, string Status, string? Stack, string? Service, IReadOnlyList<int>? Ports, string? Cpu, string? Memory)
{
    public bool Running => State == "running";
}

public sealed record DockerImage(string Id, string Name, string Size, string? Created, bool Used);

public sealed record DockerState(string Version, string Platform, string? System, IReadOnlyList<DockerContainer>? Containers, IReadOnlyList<DockerImage>? Images, int Volumes, IReadOnlyList<string>? Own)
{
    /// <summary>The stacks by name; containers without one come last (the empty name).</summary>
    public IEnumerable<IGrouping<string, DockerContainer>> Stacks
        => (Containers ?? []).OrderBy(c => c.Service ?? c.Name, StringComparer.OrdinalIgnoreCase).GroupBy(c => c.Stack ?? string.Empty).OrderBy(g => g.Key.Length == 0).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);
}

public sealed record DockerUpdates(IReadOnlyList<string>? Images);

public sealed record DeviceText(string? Text);

public sealed record DockerStack(string Name, string Compose, string? Version);

public sealed record VirtualMachine(string Id, string Name, string State, int Cpu, int Processors, long Memory, long Disk, int Generation, string? System, int Checkpoints, int Uptime)
{
    public bool Running => State == "Running";

    public bool Off => State == "Off";
}

public sealed record VmCheckpoint(string Id, string Name, string Machine, string MachineId, DateTime? Created);

public sealed record VmSwitch(string Name, string Type, int Machines);

public sealed record HyperVState(int Processors, long Memory, long MemoryFree, string? Drive, long DiskTotal, long DiskFree, IReadOnlyList<VirtualMachine>? Machines, IReadOnlyList<VmCheckpoint>? Checkpoints, IReadOnlyList<VmSwitch>? Switches);

/// <param name="Kind">role, service (a part of a role) or feature.</param>
/// <param name="Parts">How many parts it has, <paramref name="On"/> of them installed.</param>
public sealed record WindowsFeature(string Name, string Title, string? Text, string Kind, bool Installed, string? Parent, int Parts, int On);

public sealed record FeatureState(bool Server, bool Restart, IReadOnlyList<WindowsFeature>? Items);

public sealed record FeaturePreview(IReadOnlyList<string>? With, IReadOnlyList<string>? Without, bool Restart);

public sealed record RemoteState(bool On, IReadOnlyList<string>? People);

public sealed record ShareAccess(string Account, string Right, bool Denied);

public sealed record DeviceShare(string Name, string Path, string? Text, IReadOnlyList<ShareAccess>? Access);

public sealed record OpenFile(string Id, string Path, string? User, string? Computer);

public sealed record ShareState(IReadOnlyList<DeviceShare>? Shares, IReadOnlyList<OpenFile>? Files);

public sealed record WebBinding(string Protocol, string Port, string? Host)
{
    public string Show => $"{Protocol}://{(string.IsNullOrEmpty(Host) ? "*" : Host)}:{Port}";
}

public sealed record WebSite(string Name, string State, string? Path, string? Pool, IReadOnlyList<WebBinding>? Bindings);

public sealed record WebPool(string Name, string State, string? Runtime);

public sealed record WebState(IReadOnlyList<WebSite>? Sites, IReadOnlyList<WebPool>? Pools);

public sealed record DnsZone(string Name, string Type, bool Reverse, bool Domain);

public sealed record DnsRecord(string Name, string Type, string Value, int Ttl, bool Fixed)
{
    /// <summary>The kinds MatHub adds and removes; the others hold a zone together.</summary>
    public static readonly string[] Types = ["A", "AAAA", "CNAME", "MX", "TXT", "PTR"];
}

public sealed record DnsState(IReadOnlyList<DnsZone>? Zones, string? Zone, IReadOnlyList<DnsRecord>? Records, bool More);

public sealed record DhcpScope(string Id, string Name, string Start, string End, string Mask, bool On, int Used, int Free);

public sealed record DhcpLease(string Address, string? Name, string? Mac, bool Reserved, bool Active, DateTime? Until);

public sealed record DhcpState(IReadOnlyList<DhcpScope>? Scopes, string? Scope, IReadOnlyList<DhcpLease>? Leases);

public sealed record RdsCollection(string Name, string? Text, IReadOnlyList<string>? Hosts, IReadOnlyList<string>? Apps);

public sealed record RdsLicence(string Name, bool PerUser, int Total, int Used);

/// <param name="Mode">2 = per device, 4 = per user, 5 = not chosen.</param>
/// <param name="DaysLeft">Days of the time without a licence server; null: not known.</param>
public sealed record RdsState(bool Host, bool Broker, bool Licensing, bool Allowed, IReadOnlyList<RdsCollection>? Collections, IReadOnlyList<RdsLicence>? Licences, int? Mode, int? DaysLeft);

public sealed record DeviceCertificate(string Id, string Name, string Subject, string Issuer, DateTime? Until, IReadOnlyList<string>? Names, bool Key, bool Own)
{
    public int? DaysLeft => Until is { } u ? (int)Math.Floor((u - DateTime.UtcNow).TotalDays) : null;
}

public sealed record CertificateState(IReadOnlyList<DeviceCertificate>? Items);

public sealed record DomainUser(string Name, string Title, string? Mail, bool On, bool Locked, bool Expired, DateTime? Last, IReadOnlyList<string>? Groups);

public sealed record DirectoryState(string Domain, int Computers, int Locked, IReadOnlyList<string>? Groups, IReadOnlyList<DomainUser>? Users);
