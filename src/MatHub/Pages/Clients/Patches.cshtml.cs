using MatHub.Data;
using MatHub.Localization;
using MatHub.Services.Access;
using MatHub.Services.Security;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Clients;

/// <summary>A client, tab Windows updates: what is missing, what was installed; look again, install now.</summary>
public sealed class PatchesModel(AppDbContext db) : ClientPageModel(db)
{
    public IReadOnlyList<ClientPatchRow> Items { get; private set; } = [];

    public bool CanInstall => Me.Can(Permission.PatchesManage) && Client.Status == ClientStatus.Active;

    public bool CanSeePatches => Me.Can(Permission.PatchesView);

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadClientAsync())
        {
            return NotFound();
        }

        Items = await PatchService.OfClientAsync(Db, Me.Actor, Id, HttpContext.RequestAborted);
        return Page();
    }

    public async Task<IActionResult> OnPostScanAsync()
    {
        var outcome = await PatchService.RequestScanAsync(Db, Me.Actor, Id, HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        Flash(Text.T("Patches.ScanRequested"));
        return LocalRedirect($"/clients/{Id}/patches");
    }

    public async Task<IActionResult> OnPostInstallAsync()
    {
        var outcome = await PatchService.InstallNowAsync(Db, Me.Actor, [Id], null, HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        if (outcome.Ok)
        {
            Flash(Text.T("Patches.InstallStarted"));
            return LocalRedirect($"/clients/{Id}/jobs");
        }

        FlashError(outcome.Error!);
        return LocalRedirect($"/clients/{Id}/patches");
    }
}
