using MatHub.Data;
using MatHub.Services;
using MatHub.Services.Access;
using MatHub.Services.Agent;
using MatHub.Services.Devices;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Clients;

/// <summary>The sessions of one device, right from it (tab Sessions).</summary>
public sealed class SessionsModel(AppDbContext db) : ClientPageModel(db)
{
    public bool Connected { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadClientAsync() || Client.Status != ClientStatus.Active || !Me.Can(Permission.DevicesSessions))
        {
            return NotFound();
        }

        Connected = AgentLine.Connected(Id);
        return Page();
    }

    public async Task<IActionResult> OnGetPartAsync()
    {
        var now = await DeviceSessions.NowAsync(Db, Me.Actor, Id, HttpContext.RequestAborted);
        return now.NotAllowed ? NotFound()
            : now.Ok ? Partial("/Pages/Devices/_SessionTable.cshtml", new SessionTable(now.Value!, Me.TimeZone, true))
            : Partial("/Pages/Devices/_PartError.cshtml", now.Error);
    }
}
