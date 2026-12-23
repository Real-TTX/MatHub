using MatHub.Data;
using MatHub.Services.Access;
using MatHub.Services.Agent;
using MatHub.Services.Security;

namespace MatHub.Services.Clients;

/// <summary>What the list shows of a client beside itself: the client, what is wrong with it, and the ways on.</summary>
public sealed record ClientPreview(ClientDetail Detail, IReadOnlyList<FindingRow> Findings, bool Live, string? Remote)
{
    public static async Task<ClientPreview?> LoadAsync(AppDbContext db, Actor actor, InstanceService instance, long id, CancellationToken ct = default)
    {
        if (await ClientService.GetAsync(db, actor, id, ct) is not { } detail)
        {
            return null;
        }

        var findings = await ComplianceService.FindingsAsync(db, actor, id, null, ct);
        return new ClientPreview(detail, findings, AgentLine.Connected(id), actor.Can(Permission.ClientsRemote) ? RemoteLink((await instance.HubSettingsAsync()).RemoteUrl, detail.Client) : null);
    }

    /// <summary>The address of the remote access of the installation for this computer; the placeholders are filled in as parts of an address.</summary>
    public static string? RemoteLink(string? template, Client client)
        => string.IsNullOrWhiteSpace(template)
            ? null
            : template.Replace("{name}", Uri.EscapeDataString(client.Name), StringComparison.Ordinal)
                .Replace("{ip}", Uri.EscapeDataString(client.IpAddresses?.Split(',')[0].Trim() ?? string.Empty), StringComparison.Ordinal)
                .Replace("{serial}", Uri.EscapeDataString(client.SerialNumber ?? string.Empty), StringComparison.Ordinal);
}
