using System.Globalization;
using MatHub.Data;
using MatHub.Localization;
using MatHub.Protocol;
using MatHub.Services;
using MatHub.Services.Access;
using MatHub.Services.Devices;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Devices;

/// <summary>A message to the people signed in on one or several devices, or to one session.</summary>
public sealed class MessageModel(AppDbContext db) : AppPageModel
{
    [BindProperty] public string Message { get; set; } = string.Empty;

    [BindProperty(SupportsGet = true)] public int Session { get; set; }

    [BindProperty(SupportsGet = true)] public string ReturnUrl { get; set; } = string.Empty;

    public IReadOnlyList<PowerTarget> Targets { get; private set; } = [];

    public string To { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync()
    {
        ReturnUrl = Request.Headers.Referer.ToString() is { Length: > 0 } r && Uri.TryCreate(r, UriKind.Absolute, out var u) && u.Host == Request.Host.Host ? u.PathAndQuery : "/clients";
        return await LoadAsync(Request.Query["client"]) ? Page() : NotFound();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await LoadAsync(Request.Form["client"]))
        {
            return NotFound();
        }

        if (string.IsNullOrWhiteSpace(Message))
        {
            ModelState.AddModelError(nameof(Message), Text.T("Common.Validation.Required"));
            return Page();
        }

        var failed = new List<string>();
        foreach (var t in Targets)
        {
            var sent = await DeviceSessions.DoAsync(db, Me.Actor, t.Id, Targets.Count == 1 ? Session : 0, SessionActions.Message, Message, HttpContext.RequestAborted);
            if (!sent.Ok)
            {
                failed.Add($"{t.Name}: {sent.Error}");
            }
        }

        if (failed.Count == Targets.Count)
        {
            ModelState.AddModelError(string.Empty, failed[0]);
            return Page();
        }

        Flash(Text.T("Sessions.Did.message", To));
        if (failed.Count > 0)
        {
            FlashError(string.Join(" · ", failed.Take(3)));
        }

        return Back(ReturnUrl, "/clients");
    }

    private async Task<bool> LoadAsync(IEnumerable<string?> ids)
    {
        if (!Me.Can(Permission.DevicesSessions))
        {
            return false;
        }

        var wanted = ids.Select(v => long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0).Where(i => i > 0).Distinct().ToList();
        Targets = await PowerService.TargetsAsync(db, Me.Actor, wanted, HttpContext.RequestAborted);
        To = Targets.Count == 1 ? Targets[0].People.Count == 1 ? Targets[0].People[0] : Targets[0].Name : Ui.ClientCount(Targets.Count);
        if (Targets.Count == 1 && Session > 0 && (await DeviceSessions.ListAsync(db, Me.Actor, Targets[0].Id, HttpContext.RequestAborted))?.FirstOrDefault(s => s.Session.Id == Session) is { } row)
        {
            To = row.Name;
        }

        return Targets.Count > 0;
    }
}
