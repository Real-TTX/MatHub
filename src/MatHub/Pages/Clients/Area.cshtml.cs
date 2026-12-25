using MatHub.Data;
using MatHub.Protocol;
using MatHub.Services;
using MatHub.Services.Access;
using MatHub.Services.Agent;
using MatHub.Services.Devices;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Clients;

/// <summary>What a piece of a device shows: the answer of the device, or why there is none.</summary>
public sealed record AreaView(Client Client, DeviceArea Area, object? State, string? Error, IReadOnlyDictionary<string, string> Values, string Zone, Actor Actor)
{
    public long Id => Client.Id;

    public T Get<T>() => (T)State!;

    public string? Value(string key) => Values.GetValueOrDefault(key);

    public DeviceCapabilities? Capabilities => DeviceState.CapabilitiesOf(Client);
}

/// <summary>
/// An area of a device (Docker, Hyper-V, features, a role of a server): <c>/clients/{id}/{section}</c>. The page stands at once; the piece with the answer of the device
/// (<c>?handler=Part</c>, <c>Areas/_*.cshtml</c>) is loaded by js/device.js and again after every change.
/// </summary>
public sealed class AreaModel(AppDbContext db) : ClientPageModel(db)
{
    [BindProperty(SupportsGet = true, Name = "section")] public string AreaKey { get; set; } = string.Empty;

    public DeviceArea Area { get; private set; } = null!;

    public bool Connected { get; private set; }

    /// <summary>Changing something here takes a second factor, and this person signed in without one: the page says it before they fill in a form.</summary>
    public bool NeedsFactor => !Me.Actor.SecondFactor && (Area.Key is "features" or "remote" or "directory" || DeviceState.IsProtected(Client));

    /// <summary>The areas beside this one, for a server with several roles.</summary>
    public IReadOnlyList<DeviceArea> Others { get; private set; } = [];

    /// <summary>The search, the zone … as they stand in the address.</summary>
    public IReadOnlyDictionary<string, string> Values { get; private set; } = new Dictionary<string, string>();

    public string PartUrl => $"/clients/{Id}/{Area.Key}?handler=Part" + string.Concat(Values.Select(v => $"&{v.Key}={Uri.EscapeDataString(v.Value)}"));

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadAreaAsync())
        {
            return NotFound();
        }

        Connected = AgentLine.Connected(Id);
        return Page();
    }

    public async Task<IActionResult> OnGetPartAsync()
    {
        if (!await LoadAreaAsync())
        {
            return NotFound();
        }

        return await PartAsync(this, Db, Me.Actor, Client, Area, Values, Zone, HttpContext.RequestAborted);
    }

    /// <summary>The piece itself; <c>/docker</c> and <c>/hyperv</c> show the same one.</summary>
    internal static async Task<IActionResult> PartAsync(Microsoft.AspNetCore.Mvc.RazorPages.PageModel page, AppDbContext db, Actor actor, Client client, DeviceArea area, IReadOnlyDictionary<string, string> values, string zone, CancellationToken ct)
    {
        var answer = await area.Read(db, actor, area, client.Id, values, ct);
        return answer.NotAllowed ? page.NotFound() : page.Partial(answer.Ok ? $"/Pages/Clients/{area.View}.cshtml" : "/Pages/Clients/Areas/_Error.cshtml", new AreaView(client, area, answer.Value, answer.Error, values, zone, actor));
    }

    private async Task<bool> LoadAreaAsync()
    {
        if (!await LoadClientAsync() || Client.Status != ClientStatus.Active)
        {
            return false;
        }

        Others = DeviceAreas.Of(Client, Me.Actor);
        if (Others.FirstOrDefault(a => a.Key == AreaKey) is not { } area)
        {
            return false;
        }

        Area = area;
        Values = area.Values.Select(k => (Key: k, Value: Services.ListQuery.Text(Request, k))).Where(v => !string.IsNullOrEmpty(v.Value)).ToDictionary(v => v.Key, v => v.Value!);
        return true;
    }
}
