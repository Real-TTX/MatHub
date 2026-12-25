using MatHub.Data;
using MatHub.Services.Devices;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Clients;

/// <summary>What runs in a session, each with a button that ends it (shown in a dialog).</summary>
public sealed class SessionProgramsModel(AppDbContext db) : ClientPageModel(db)
{
    [BindProperty(SupportsGet = true)] public int Session { get; set; }

    public IReadOnlyList<SessionProgram> Programs { get; private set; } = [];

    public string? Error { get; private set; }

    public string Who { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadClientAsync())
        {
            return NotFound();
        }

        var programs = await DeviceSessions.ProgramsAsync(Db, Me.Actor, Id, Session, HttpContext.RequestAborted);
        if (programs.NotAllowed)
        {
            return NotFound();
        }

        (Programs, Error) = (programs.Value ?? [], programs.Error);
        Who = DeviceState.SessionsOf(Client.Sessions).FirstOrDefault(s => s.Id == Session)?.User is { } user ? user[(user.LastIndexOf('\\') + 1)..] : Client.Name;
        return Page();
    }
}
