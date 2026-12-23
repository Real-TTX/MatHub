using MatHub.Data;
using MatHub.Localization;
using MatHub.Services.Access;
using MatHub.Services.Security;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Patches;

/// <summary>An update of Windows: what it is, which clients miss it, the decision about it.</summary>
public sealed class DetailModel(AppDbContext db) : AppPageModel
{
    [BindProperty(SupportsGet = true)] public long Id { get; set; }

    public Patch Patch { get; private set; } = null!;

    public IReadOnlyList<PatchClientRow> Clients { get; private set; } = [];

    public string Zone => Me.TimeZone;

    public bool CanManage => Me.Can(Permission.PatchesManage);

    public bool CanDecide => CanManage && Me.Actor.ReachesAll;

    public async Task<IActionResult> OnGetAsync()
    {
        if (await PatchService.GetAsync(db, Me.Actor, Id, HttpContext.RequestAborted) is not { } found)
        {
            return NotFound();
        }

        (Patch, Clients) = found;
        return Page();
    }

    public async Task<IActionResult> OnPostDecideAsync(PatchApproval approval)
    {
        var outcome = await PatchService.DecideAsync(db, Me.Actor, [Id], approval, HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        Flash(Text.T("Common.Saved"));
        return LocalRedirect($"/patches/{Id}");
    }

    public async Task<IActionResult> OnPostInstallAsync()
    {
        if (await PatchService.GetAsync(db, Me.Actor, Id, HttpContext.RequestAborted) is not { } found)
        {
            return NotFound();
        }

        var outcome = await PatchService.InstallNowAsync(db, Me.Actor, found.Clients.Where(c => c.State != PatchState.Installed).Select(c => c.ClientId).ToList(), Id, HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        if (outcome.Ok)
        {
            Flash(Text.T("Patches.InstallStarted"));
        }
        else
        {
            FlashError(outcome.Error!);
        }

        return LocalRedirect($"/patches/{Id}");
    }
}
