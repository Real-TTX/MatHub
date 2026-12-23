using MatHub.Data;
using MatHub.Services;
using MatHub.Services.Clients;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Clients;

/// <summary>The preview of a client beside the list: only the piece, the toolkit puts it into the pane.</summary>
public sealed class PreviewModel(AppDbContext db, InstanceService instance) : AppPageModel
{
    public ClientPreview Preview { get; private set; } = null!;

    public string Zone => Me.TimeZone;

    public async Task<IActionResult> OnGetAsync(long id)
    {
        if (await ClientPreview.LoadAsync(db, Me.Actor, instance, id, HttpContext.RequestAborted) is not { } preview)
        {
            return NotFound();
        }

        Preview = preview;
        return Page();
    }
}
