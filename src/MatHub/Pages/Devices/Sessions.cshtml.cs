using System.Globalization;
using MatHub.Data;
using MatHub.Services;
using MatHub.Services.Devices;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Devices;

/// <summary>Who is signed in where, on all devices the person reaches; the session hosts with their load above.</summary>
public sealed class SessionsModel(AppDbContext db) : AppPageModel
{
    public IReadOnlyList<SessionHost> Hosts { get; private set; } = [];

    public SessionTable Table { get; private set; } = null!;

    public int All { get; private set; }

    public string Host { get; private set; } = string.Empty;

    public string Search { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync()
    {
        var ct = HttpContext.RequestAborted;
        if (await DeviceSessions.ListAsync(db, Me.Actor, null, ct) is not { } rows)
        {
            return NotFound();
        }

        Hosts = await DeviceSessions.HostsAsync(db, Me.Actor, ct);
        All = rows.Count;
        (Host, Search) = (ListQuery.Text(Request, "host") ?? string.Empty, ListQuery.Text(Request, "q") ?? string.Empty);
        var shown = rows.Where(r => Host switch { "" => true, "pc" => r.Kind == DeviceKind.Pc, _ => r.ClientId.ToString(CultureInfo.InvariantCulture) == Host })
            .Where(r => Search.Length == 0 || r.Session.User.Contains(Search, StringComparison.OrdinalIgnoreCase) || r.ClientName.Contains(Search, StringComparison.OrdinalIgnoreCase)).ToList();
        Table = new SessionTable(shown, Me.TimeZone, false);
        return Page();
    }
}
