using System.Globalization;
using MatHub.Controls;
using MatHub.Data;
using MatHub.Localization;
using MatHub.Services;
using MatHub.Services.Access;
using MatHub.Services.Devices;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Devices;

/// <summary>Restart or shut down one or several devices: who is signed in there, and when it happens; or wake up those that are off. In a dialog, or as a page.</summary>
public sealed class PowerModel(AppDbContext db) : AppPageModel
{
    [BindProperty(SupportsGet = true)] public string Action { get; set; } = "restart";

    [BindProperty] public string When { get; set; } = "now";

    public IReadOnlyList<PowerTarget> Targets { get; private set; } = [];

    public List<Choice> Whens { get; private set; } = [];

    public bool Wake => Action == "wake";

    public bool Restart => Action != "shutdown";

    /// <summary>What the page does: Restart, Shutdown or Wake (its texts are Power.*).</summary>
    public string Verb => Wake ? "Wake" : Restart ? "Restart" : "Shutdown";

    public IReadOnlyList<string> People => Targets.SelectMany(t => t.People.Select(p => Targets.Count == 1 ? p : $"{p} ({t.Name})")).ToList();

    public async Task<IActionResult> OnGetAsync() => await LoadAsync(Request.Query["client"]) ? Page() : NotFound();

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await LoadAsync(Request.Form["client"]))
        {
            return NotFound();
        }

        if (Wake)
        {
            return await WakeAsync();
        }

        var job = await PowerService.StopAsync(db, Me.Actor, Targets.Select(t => t.Id).ToList(), Restart, When, tell: true, HttpContext.RequestAborted);
        if (job.NotAllowed)
        {
            return NotFound();
        }

        if (!job.Ok)
        {
            ModelState.AddModelError(string.Empty, job.Error!);
            return Page();
        }

        Flash(Text.T(When is "window" or "idle" ? "Power.Planned" : Restart ? "Power.Restarting" : "Power.ShuttingDown", Names));
        return LocalRedirect(Targets.Count == 1 ? $"/clients/{Targets[0].Id}" : $"/jobs/{job.Value!.Id}");
    }

    private async Task<IActionResult> WakeAsync()
    {
        var failed = new List<string>();
        foreach (var t in Targets.Where(t => !t.Online))
        {
            var woken = await PowerService.WakeAsync(db, Me.Actor, t.Id, HttpContext.RequestAborted);
            if (!woken.Ok)
            {
                failed.Add(woken.Error ?? Text.T("Common.NotAllowed"));
            }
        }

        var off = Targets.Count(t => !t.Online);
        if (off == 0 || failed.Count == off)
        {
            ModelState.AddModelError(string.Empty, off == 0 ? Text.T("Power.AllOn") : failed[0]);
            return Page();
        }

        Flash(Text.T("Power.Woken", Ui.ClientCount(off - failed.Count)));
        if (failed.Count > 0)
        {
            FlashError(string.Join(" ", failed.Take(3)));
        }

        return LocalRedirect("/clients");
    }

    public string Names => Targets.Count == 1 ? Targets[0].Name : Ui.ClientCount(Targets.Count);

    private async Task<bool> LoadAsync(IEnumerable<string?> ids)
    {
        if (!Me.Can(Permission.DevicesPower))
        {
            return false;
        }

        var ct = HttpContext.RequestAborted;
        Targets = await PowerService.TargetsAsync(db, Me.Actor, ids.Select(v => long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0).Where(i => i > 0).Distinct().ToList(), ct);
        if (Targets.Count == 0 || Wake)
        {
            return Targets.Count > 0;
        }

        Whens = [new("now", Text.T("Power.When.now"), Text.T("Power.When.now.Hint")), new("notice", Text.T("Power.When.notice"), Text.T("Power.When.notice.Hint"))];
        // only offered when every device has a window
        DateTime? next = null;
        foreach (var t in Targets)
        {
            next = await PowerService.NextWindowAsync(db, t.Id, ct);
            if (next is null)
            {
                break;
            }
        }

        if (next is { } at)
        {
            Whens.Add(new Choice("window", Text.T("Power.When.window"), Targets.Count == 1 ? Text.T("Power.When.window.Next", Dates.Stamp(at, Me.TimeZone)) : Text.T("Power.When.window.Hint")));
        }

        if (People.Count > 0)
        {
            Whens.Add(new Choice("idle", Text.T("Power.When.idle"), Text.T("Power.When.idle.Hint")));
        }

        if (HttpMethods.IsGet(Request.Method) && People.Count > 0)
        {
            When = "notice";
        }

        return true;
    }
}
