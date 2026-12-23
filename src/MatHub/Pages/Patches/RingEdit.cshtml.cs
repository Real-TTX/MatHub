using System.Globalization;
using MatHub.Controls;
using MatHub.Data;
using MatHub.Localization;
using MatHub.Protocol;
using MatHub.Services.Access;
using MatHub.Services.Clients;
using MatHub.Services.Security;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Patches;

/// <summary>A ring: its groups, what it installs by itself and after how many days, how it restarts.</summary>
public sealed class RingEditModel(AppDbContext db) : AppPageModel
{
    [BindProperty(SupportsGet = true)] public long? Id { get; set; }

    [BindProperty] public string Name { get; set; } = string.Empty;

    [BindProperty] public string Description { get; set; } = string.Empty;

    [BindProperty] public string Groups { get; set; } = string.Empty;

    [BindProperty] public List<string> AutoClasses { get; set; } = [];

    [BindProperty] public int DelayDays { get; set; } = 3;

    [BindProperty] public RebootBehaviour Reboot { get; set; } = RebootBehaviour.Ask;

    [BindProperty] public int RebootDeadlineHours { get; set; } = 48;

    [BindProperty] public bool ManageWindowsUpdate { get; set; } = true;

    [BindProperty] public bool IsActive { get; set; } = true;

    [BindProperty] public int SortOrder { get; set; } = 10;

    public List<Choice> GroupChoices { get; private set; } = [];

    public List<Choice> Reboots { get; } = Enum.GetValues<RebootBehaviour>().Select(r => new Choice(r.ToString(), Text.T("Rings.Reboot." + r), Text.T($"Rings.Reboot.{r}.Hint"))).ToList();

    public bool IsNew => Id is null;

    public bool CanManage => Me.Can(Permission.PatchesManage) && Me.Actor.ReachesAll;

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is { } id)
        {
            if (await PatchService.RingAsync(db, Me.Actor, id, HttpContext.RequestAborted) is not { } r)
            {
                return NotFound();
            }

            (Name, Description, Groups, DelayDays, Reboot, RebootDeadlineHours) = (r.Name, r.Description ?? string.Empty, Joined(r.GroupIds), r.DelayDays, r.Reboot, r.RebootDeadlineHours);
            (ManageWindowsUpdate, IsActive, SortOrder) = (r.ManageWindowsUpdate, r.IsActive, r.SortOrder);
            AutoClasses = [.. r.AutoClasses.Split(',', StringSplitOptions.RemoveEmptyEntries)];
        }
        else if (!CanManage)
        {
            return NotFound();
        }
        else
        {
            AutoClasses = [PatchClasses.Security, PatchClasses.Critical, PatchClasses.Definition];
        }

        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var outcome = await PatchService.SaveRingAsync(db, Me.Actor, Id, new RingForm(Name, Description, Ids(Groups), AutoClasses, DelayDays, Reboot, RebootDeadlineHours, ManageWindowsUpdate, IsActive, SortOrder), HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        if (!outcome.Ok)
        {
            ModelState.AddModelError(nameof(Name), outcome.Error!);
            await LoadAsync();
            return Page();
        }

        Flash(Text.T("Common.SavedNamed", outcome.Value!.Name));
        return LocalRedirect("/patches/rings");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        var outcome = await PatchService.DeleteRingAsync(db, Me.Actor, Id ?? 0, HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        Flash(Text.T("Common.DeletedNamed", outcome.Value!));
        return LocalRedirect("/patches/rings");
    }

    private async Task LoadAsync()
        => GroupChoices = (await GroupService.ChoicesAsync(db, Me.Actor, HttpContext.RequestAborted)).Select(g => new Choice(g.Id.ToString(CultureInfo.InvariantCulture), g.Name, null, g.Colour)).ToList();
}
