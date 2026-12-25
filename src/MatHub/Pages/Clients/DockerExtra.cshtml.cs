using MatHub.Data;
using MatHub.Services.Access;
using MatHub.Services.Devices;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Clients;

/// <summary>What of Docker is asked apart: the log of a container, and which images have a newer version (that asks the registries and may take a while).</summary>
public sealed class DockerExtraModel(AppDbContext db) : ClientPageModel(db)
{
    [BindProperty(SupportsGet = true)] public string What { get; set; } = string.Empty;

    [BindProperty(SupportsGet = true)] public string Container { get; set; } = string.Empty;

    [BindProperty(SupportsGet = true)] public string Name { get; set; } = string.Empty;

    public string? Logs { get; private set; }

    public IReadOnlyList<string> Images { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadClientAsync() || !Me.Can(Permission.DevicesDocker))
        {
            return NotFound();
        }

        var ct = HttpContext.RequestAborted;
        if (What == "logs")
        {
            var logs = await DeviceService.ReadAsync<DeviceText>(Db, Me.Actor, Id, Permission.DevicesDocker, "docker.logs", new { id = Container }, 40, ct);
            Logs = logs.Ok ? logs.Value?.Text : logs.Error;
            return Page();
        }

        var updates = await DeviceService.ReadAsync<DockerUpdates>(Db, Me.Actor, Id, Permission.DevicesDocker, "docker.updates", null, 80, ct);
        Images = updates.Value?.Images ?? [];
        return Page();
    }
}
