using MatHub.Data;
using MatHub.Services.Agent;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Clients;

/// <summary>
/// A client, tab Live: its processes, services and events right now, a PowerShell, a message to the person there. The page asks <c>/live/clients/{id}/{kind}</c>
/// (<see cref="LiveService"/>, js/client-live.js); the agent answers over its open line.
/// </summary>
public sealed class LiveModel(AppDbContext db) : ClientPageModel(db)
{
    public bool Connected { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadClientAsync() || !CanLive)
        {
            return NotFound();
        }

        Connected = AgentLine.Connected(Id);
        return Page();
    }
}
