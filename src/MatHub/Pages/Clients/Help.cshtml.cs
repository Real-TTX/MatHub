using MatHub.Data;
using MatHub.Services;
using MatHub.Services.Devices;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Clients;

/// <summary>Help for the person at a device or in a session: QuickDesk starts there, the person agrees, the supporter sees the screen. In a dialog, or as a page.</summary>
public sealed class HelpModel(AppDbContext db, InstanceService instance, IHttpClientFactory http, IDataProtectionProvider protection) : ClientPageModel(db)
{
    [BindProperty(SupportsGet = true)] public int Session { get; set; }

    public bool Gate { get; private set; }

    public string Who { get; private set; } = string.Empty;

    public string? Go { get; private set; }

    public async Task<IActionResult> OnGetAsync() => await PrepareAsync() ? Page() : NotFound();

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await PrepareAsync())
        {
            return NotFound();
        }

        var open = await ConnectService.HelpAsync(Db, http, protection, Me.Actor, Id, Session, await instance.BaseUrlAsync(Request), HttpContext.RequestAborted);
        if (open.NotAllowed)
        {
            return NotFound();
        }

        if (!open.Ok)
        {
            ModelState.AddModelError(string.Empty, open.Error!);
        }

        Go = open.Value?.Url;
        return Page();
    }

    private async Task<bool> PrepareAsync()
    {
        if (!await LoadClientAsync() || !CanConnect || DeviceState.SessionsOf(Client.Sessions).FirstOrDefault(s => s.Id == Session) is not { } session)
        {
            return false;
        }

        (Who, Gate) = (DeviceSessions.ShortName(session.User), await ConnectService.HasGateAsync(Db));
        return true;
    }
}
