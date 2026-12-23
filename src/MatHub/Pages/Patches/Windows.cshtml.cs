using System.Globalization;
using MatHub.Data;
using MatHub.Localization;
using MatHub.Services.Access;
using MatHub.Services.Clients;
using MatHub.Services.Security;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Patches;

/// <summary>The maintenance windows: when MatHub may work by itself on the clients.</summary>
public sealed class WindowsModel(AppDbContext db) : AppPageModel
{
    private Dictionary<long, string> _groups = [];

    public IReadOnlyList<MaintenanceWindow> Items { get; private set; } = [];

    public bool CanManage => Me.Can(Permission.PatchesManage) && Me.Actor.ReachesAll;

    /// <summary>The days of the week, Monday first, with their bit.</summary>
    public static IEnumerable<(int Bit, string Name)> Week(bool full = false)
        => Enumerable.Range(1, 7).Select(i => i % 7).Select(d => (1 << d, full ? CultureInfo.CurrentUICulture.DateTimeFormat.DayNames[d] : CultureInfo.CurrentUICulture.DateTimeFormat.AbbreviatedDayNames[d]));

    public string DayText(int days) => (days & 127) == 127 ? Text.T("Windows.EveryDay") : string.Join(", ", Week().Where(d => (days & d.Bit) != 0).Select(d => d.Name));

    public string TimeText(MaintenanceWindow w)
    {
        var end = (w.StartMinute + w.DurationMinutes) % 1440;
        return w.DurationMinutes >= 1440 ? "24 h" : $"{w.StartMinute / 60:00}:{w.StartMinute % 60:00} – {end / 60:00}:{end % 60:00}";
    }

    public bool Open(MaintenanceWindow w) => MaintenanceWindows.IsOpen(w, DateTime.UtcNow);

    public string GroupText(IReadOnlyList<long> ids) => ids.Count == 0 ? Text.T("Rings.Everybody") : string.Join(", ", ids.Select(id => _groups.GetValueOrDefault(id, "?")));

    public async Task<IActionResult> OnGetAsync()
    {
        if (await MaintenanceWindows.ListAsync(db, Me.Actor, HttpContext.RequestAborted) is not { } windows)
        {
            return NotFound();
        }

        Items = windows;
        _groups = (await GroupService.ChoicesAsync(db, Me.Actor, HttpContext.RequestAborted)).ToDictionary(g => g.Id, g => g.Name);
        return Page();
    }
}
