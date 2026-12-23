using MatHub.Data;
using MatHub.Services;
using MatHub.Services.Access;
using MatHub.Services.Clients;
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

    /// <summary>The address of the remote access of the installation for this computer, or null.</summary>
    public string? RemoteUrl { get; private set; }

    protected async Task<bool> LoadClientAsync()
    {
        if (await ClientService.GetAsync(db, Me.Actor, Id, HttpContext.RequestAborted) is not { } detail)
        {
            return false;
        }

        Detail = detail;
        if (CanLive)
        {
            RemoteUrl = ClientPreview.RemoteLink((await HttpContext.RequestServices.GetRequiredService<InstanceService>().HubSettingsAsync()).RemoteUrl, Client);
        }

        return true;
    }
}
