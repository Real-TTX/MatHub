using System.Globalization;
using MatHub.Controls;
using MatHub.Data;
using MatHub.Localization;
using MatHub.Services;
using MatHub.Services.Access;
using MatHub.Services.Clients;
using MatHub.Services.Security;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Patches;

/// <summary>A maintenance window: its groups, its days, when it starts and how long it is open.</summary>
public sealed class WindowEditModel(AppDbContext db) : AppPageModel
{
    [BindProperty(SupportsGet = true)] public long? Id { get; set; }

    [BindProperty] public string Name { get; set; } = string.Empty;

    [BindProperty] public string Groups { get; set; } = string.Empty;

    /// <summary>The bits of the chosen days.</summary>
    [BindProperty] public List<int> DayList { get; set; } = [];

    [BindProperty] public string Start { get; set; } = "22:00";

    /// <summary>As text: a number field sends a point whatever the language of the page is.</summary>
    [BindProperty] public string Hours { get; set; } = "4";

    [BindProperty] public string TimeZone { get; set; } = string.Empty;

    [BindProperty] public bool IsActive { get; set; } = true;

    public List<Choice> GroupChoices { get; private set; } = [];

    public List<Choice> Zones { get; } = Dates.ZoneIds.Select(z => new Choice(z, z.Replace('_', ' '))).ToList();

    public bool IsNew => Id is null;

    public bool CanManage => Me.Can(Permission.PatchesManage) && Me.Actor.ReachesAll;

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is { } id)
        {
            if (await MaintenanceWindows.GetAsync(db, Me.Actor, id, HttpContext.RequestAborted) is not { } w)
            {
                return NotFound();
            }

            (Name, Groups, TimeZone, IsActive) = (w.Name, Joined(w.GroupIds), w.TimeZone, w.IsActive);
            Start = $"{w.StartMinute / 60:00}:{w.StartMinute % 60:00}";
            Hours = (w.DurationMinutes / 60.0).ToString("0.##", CultureInfo.InvariantCulture);
            DayList = Enumerable.Range(0, 7).Select(d => 1 << d).Where(b => (w.Days & b) != 0).ToList();
        }
        else if (!CanManage)
        {
            return NotFound();
        }
        else
        {
            TimeZone = Me.TimeZone;
            DayList = Enumerable.Range(0, 7).Select(d => 1 << d).ToList();
        }

        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var start = TimeOnly.TryParseExact(Start, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? (t.Hour * 60) + t.Minute : 22 * 60;
        var minutes = double.TryParse(Hours, NumberStyles.Float, CultureInfo.InvariantCulture, out var h) && h is > 0 and <= 24 ? (int)Math.Round(h * 60) : 240;
        var outcome = await MaintenanceWindows.SaveAsync(db, Me.Actor, Id, new WindowForm(Name, Ids(Groups), DayList.Aggregate(0, (a, b) => a | b), start, minutes, TimeZone, IsActive), HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        if (!outcome.Ok)
        {
            ModelState.AddModelError(string.IsNullOrWhiteSpace(Name) ? nameof(Name) : nameof(DayList), outcome.Error!);
            await LoadAsync();
            return Page();
        }

        Flash(Text.T("Common.SavedNamed", outcome.Value!.Name));
        return LocalRedirect("/patches/windows");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        var outcome = await MaintenanceWindows.DeleteAsync(db, Me.Actor, Id ?? 0, HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        Flash(Text.T("Common.DeletedNamed", outcome.Value!));
        return LocalRedirect("/patches/windows");
    }

    private async Task LoadAsync()
        => GroupChoices = (await GroupService.ChoicesAsync(db, Me.Actor, HttpContext.RequestAborted)).Select(g => new Choice(g.Id.ToString(CultureInfo.InvariantCulture), g.Name, null, g.Colour)).ToList();
}
