using MatHub.Data;
using MatHub.Services;
using MatHub.Services.Access;
using MatHub.Services.Clients;
using MatHub.Services.Devices;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Clients;

/// <summary>What every tab of a client needs: the client (only one the person reaches: else 404) and what the person may do with it.</summary>
public abstract class ClientPageModel(AppDbContext db) : AppPageModel
{
    protected AppDbContext Db => db;

    [BindProperty(SupportsGet = true)] public long Id { get; set; }

    public ClientDetail Detail { get; private set; } = null!;

    public Client Client => Detail.Client;

    public string Zone => Me.TimeZone;

    public bool CanManage => Me.Can(Permission.ClientsManage);

    public bool CanRun => Client.Status == ClientStatus.Active && (Me.Can(Permission.ScriptsRun) || Me.Can(Permission.PackagesDeploy));

    public bool CanSeeJobs => Me.Can(Permission.JobsView);

    /// <summary>The live tab: a permission of its own.</summary>
    public bool CanLive => Me.Can(Permission.ClientsRemote) && Client.Status == ClientStatus.Active;

    /// <summary>What the device has and the person may see (Docker, Hyper-V, roles …).</summary>
    public IReadOnlyList<DeviceArea> Areas { get; private set; } = [];

    /// <summary>Who is signed in there right now, without the domain.</summary>
    public IReadOnlyList<string> People { get; private set; } = [];

    /// <summary>The session at the computer itself, else null: then nobody would be disturbed by a remote desktop.</summary>
    public MatHub.Protocol.SessionInfo? AtComputer { get; private set; }

    public bool CanConnect => Me.Can(Permission.DevicesConnect) && Client.Status == ClientStatus.Active && Detail.Online;

    public bool CanRemoteDesktop => CanConnect && DeviceState.CapabilitiesOf(Client) is { RemoteDesktopHost: true };

    /// <summary>"3 d 4 h", "5 h 12 min" since the last start.</summary>
    public string? Uptime
    {
        get
        {
            if (Client.BootDate is not { } boot || !Detail.Online)
            {
                return null;
            }

            var span = DateTime.UtcNow - DateTime.SpecifyKind(boot, DateTimeKind.Utc);
            return span < TimeSpan.Zero ? null : span.TotalDays >= 1 ? $"{(int)span.TotalDays} d {span.Hours} h" : $"{span.Hours} h {span.Minutes} min";
        }
    }

    /// <summary>The address of the remote access of the installation for this computer, or null.</summary>
    public string? RemoteUrl { get; private set; }

    protected async Task<bool> LoadClientAsync()
    {
        if (await ClientService.GetAsync(db, Me.Actor, Id, HttpContext.RequestAborted) is not { } detail)
        {
            return false;
        }

        Detail = detail;
        Areas = DeviceAreas.Of(Client, Me.Actor);
        People = PowerService.People(Client);
        AtComputer = Detail.Online ? DeviceState.SessionsOf(Client.Sessions).FirstOrDefault(s => s.Console && s.State == MatHub.Protocol.SessionStates.Active) : null;
        if (CanLive)
        {
            RemoteUrl = ClientPreview.RemoteLink((await HttpContext.RequestServices.GetRequiredService<InstanceService>().HubSettingsAsync()).RemoteUrl, Client);
        }

        return true;
    }
}
