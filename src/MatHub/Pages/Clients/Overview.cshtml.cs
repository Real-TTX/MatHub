using System.Text.Json;
using MatHub.Data;
using MatHub.Localization;
using MatHub.Protocol;
using MatHub.Services;
using MatHub.Services.Access;
using MatHub.Services.Clients;
using MatHub.Services.Devices;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Clients;

/// <summary>A device, tab General: how busy it is, who is signed in, a restart that waits, what is on it, its disks and its facts; and what can be done with it as a client (approve, inventory, switch off).</summary>
public sealed class OverviewModel(AppDbContext db) : ClientPageModel(db)
{
    private sealed record Stored(List<DiskInfo>? Disks);

    public IReadOnlyList<DiskInfo> Disks { get; private set; } = [];

    public DeviceCapabilities? Can { get; private set; }

    /// <summary>The device that would wake it up, else null.</summary>
    public string? Waker { get; private set; }

    public DateTime? NextWindow { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadClientAsync())
        {
            return NotFound();
        }

        Can = DeviceState.CapabilitiesOf(Client);
        Waker = (await PowerService.WakerAsync(Db, Client, HttpContext.RequestAborted))?.Name;
        if (Client.RebootPendingSince is not null)
        {
            NextWindow = await PowerService.NextWindowAsync(Db, Id, HttpContext.RequestAborted);
        }

        try
        {
            Disks = string.IsNullOrEmpty(Client.Inventory) ? [] : JsonSerializer.Deserialize<Stored>(Client.Inventory, DeviceState.Json)?.Disks ?? [];
        }
        catch (JsonException)
        {
            // an inventory MatHub cannot read is shown as none
        }

        return Page();
    }

    public async Task<IActionResult> OnPostApproveAsync() => await StatusAsync(ClientStatus.Active, "Clients.Approved");

    public async Task<IActionResult> OnPostDisableAsync() => await StatusAsync(ClientStatus.Disabled, "Clients.Disabled");

    public async Task<IActionResult> OnPostInventoryAsync()
    {
        if (!await ClientService.RequestInventoryAsync(Db, Me.Actor, Id, HttpContext.RequestAborted))
        {
            return NotFound();
        }

        Flash(Text.T("Clients.InventoryRequested"));
        return LocalRedirect($"/clients/{Id}");
    }

    private async Task<IActionResult> StatusAsync(ClientStatus status, string message)
    {
        var outcome = await ClientService.SetStatusAsync(Db, Me.Actor, Id, status, HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        if (!outcome.Ok)
        {
            FlashError(outcome.Error!);
            return LocalRedirect($"/clients/{Id}");
        }

        Flash(Text.T(message, outcome.Value!.Name));
        return LocalRedirect($"/clients/{Id}");
    }
}
