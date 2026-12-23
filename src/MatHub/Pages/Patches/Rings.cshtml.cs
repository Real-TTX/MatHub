using MatHub.Data;
using MatHub.Localization;
using MatHub.Services.Access;
using MatHub.Services.Clients;
using MatHub.Services.Security;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Patches;

/// <summary>The rings: which clients get which updates of Windows by themselves, and when.</summary>
public sealed class RingsModel(AppDbContext db) : AppPageModel
{
    private Dictionary<long, string> _groups = [];

    public IReadOnlyList<RingRow> Items { get; private set; } = [];

    public bool CanManage => Me.Can(Permission.PatchesManage) && Me.Actor.ReachesAll;

    public string GroupText(IReadOnlyList<long> ids) => ids.Count == 0 ? Text.T("Rings.Everybody") : string.Join(", ", ids.Select(id => _groups.GetValueOrDefault(id, "?")));

    public async Task<IActionResult> OnGetAsync()
    {
        if (await PatchService.RingsAsync(db, Me.Actor, HttpContext.RequestAborted) is not { } rings)
        {
            return NotFound();
        }

        Items = rings;
        _groups = (await GroupService.ChoicesAsync(db, Me.Actor, HttpContext.RequestAborted)).ToDictionary(g => g.Id, g => g.Name);
        return Page();
    }

    public async Task<IActionResult> OnPostUsualAsync()
    {
        var outcome = await PatchService.AddUsualRingAsync(db, Me.Actor, HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        Flash(Text.T("Common.CreatedNamed", outcome.Value!.Name));
        return LocalRedirect("/patches/rings");
    }
}
