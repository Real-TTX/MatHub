using MatHub.Data;
using MatHub.Services.Access;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Clients;

/// <summary>The screen of a virtual machine as Hyper-V sees it, also without a network or Windows in it: the picture every few seconds, a line of text, Ctrl+Alt+Del.</summary>
public sealed class ScreenModel(AppDbContext db) : ClientPageModel(db)
{
    [BindProperty(SupportsGet = true)] public Guid Machine { get; set; }

    [BindProperty(SupportsGet = true)] public string? Name { get; set; }

    public string Shown => string.IsNullOrWhiteSpace(Name) ? Machine.ToString() : Name;

    public async Task<IActionResult> OnGetAsync() => await LoadClientAsync() && Client.Status == ClientStatus.Active && Me.Can(Permission.DevicesHyperV) ? Page() : NotFound();
}
