using MatHub.Data;
using MatHub.Services;
using MatHub.Services.Access;
using MatHub.Services.Devices;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Clients;

/// <summary>
/// The remote desktop of a device: who is signed in there, whether it is on, and the button that opens it in a new tab (at MatGate) or brings a file for the program of
/// Windows. In a dialog, or as a page.
/// </summary>
public sealed class ConnectModel(AppDbContext db, InstanceService instance, IHttpClientFactory http, IDataProtectionProvider protection) : ClientPageModel(db)
{
    [BindProperty] public bool TurnOn { get; set; }

    public bool Gate { get; private set; }

    public bool Off => DeviceState.CapabilitiesOf(Client)?.RemoteDesktopOn == false;

    public bool MayTurnOn => Me.Can(Permission.DevicesRoles);

    /// <summary>Where it goes on: the page leads there.</summary>
    public string? Go { get; private set; }

    public async Task<IActionResult> OnGetAsync() => await PrepareAsync() ? Page() : NotFound();

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await PrepareAsync())
        {
            return NotFound();
        }

        var ct = HttpContext.RequestAborted;
        if (TurnOn && Off)
        {
            var on = await DeviceService.DoAsync(Db, Me.Actor, Id, "remote/on", new Dictionary<string, string>(), ct);
            if (!on.Ok)
            {
                return Problem(on.Error, on.NotAllowed);
            }
        }

        var open = await ConnectService.RemoteDesktopAsync(Db, http, protection, Me.Actor, Id, await instance.BaseUrlAsync(Request), ct);
        if (!open.Ok)
        {
            return Problem(open.Error, open.NotAllowed);
        }

        if (open.Value!.File is { } file)
        {
            return File(file, "application/x-rdp", open.Value.Name + ".rdp");
        }

        Go = open.Value.Url;
        return Page();
    }

    private IActionResult Problem(string? error, bool notAllowed)
    {
        if (notAllowed)
        {
            return NotFound();
        }

        ModelState.AddModelError(string.Empty, error!);
        return Page();
    }

    private async Task<bool> PrepareAsync()
    {
        if (!await LoadClientAsync() || !CanConnect)
        {
            return false;
        }

        Gate = await ConnectService.HasGateAsync(Db);
        return true;
    }
}
