using MatHub.Data;
using MatHub.Services;
using MatHub.Services.Access;
using MatHub.Services.Agent;
using MatHub.Services.Clients;
using MatHub.Services.Devices;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Pages.Devices;

/// <summary><c>/docker</c> and <c>/hyperv</c>: every device that has it, one shown at a time with the same piece as its tab.</summary>
public sealed class AreaModel(AppDbContext db) : AppPageModel
{
    public sealed record Device(long Id, string Name, bool Online, int Count);

    [BindProperty(SupportsGet = true)] public string Key { get; set; } = string.Empty;

    public DeviceArea Area { get; private set; } = null!;

    public IReadOnlyList<Device> Devices { get; private set; } = [];

    public Device? Shown { get; private set; }

    public bool Connected { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (DeviceAreas.Find(Key) is not { } area || !Me.Can(area.Permission))
        {
            return NotFound();
        }

        Area = area;
        var q = AccessRules.Clients(db, Me.Actor).AsNoTracking().Where(c => c.Status == ClientStatus.Active);
        q = Key == "docker" ? q.Where(c => c.HasDocker) : q.Where(c => c.HasHyperV);
        var rows = await q.OrderBy(c => c.Name).Select(c => new { c.Id, c.Name, c.LastSeenDate, c.Containers, c.VirtualMachines }).ToListAsync(HttpContext.RequestAborted);
        Devices = rows.Select(r => new Device(r.Id, r.Name, ClientService.IsOnline(r.LastSeenDate), Key == "docker" ? r.Containers : r.VirtualMachines)).ToList();
        Shown = (long.TryParse(Request.Query["device"], out var id) ? Devices.FirstOrDefault(d => d.Id == id) : null) ?? Devices.FirstOrDefault(d => d.Online) ?? Devices.FirstOrDefault();
        Connected = Shown is not null && AgentLine.Connected(Shown.Id);
        return Page();
    }
}
