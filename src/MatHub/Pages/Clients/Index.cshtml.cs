using System.Globalization;
using MatHub.Data;
using MatHub.Localization;
using MatHub.Services;
using MatHub.Services.Access;
using MatHub.Services.Clients;
using MatHub.Services.Packages;
using MatHub.Services.Reports;
using MatHub.Services.Security;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Clients;

/// <summary>
/// The clients the person reaches: views (ready ones and saved ones), search, filters, columns to choose, a preview beside the list; several clients at once can be
/// given a job. Everything the list shows stands in its address, so a saved view is that address.
/// </summary>
public sealed class IndexModel(AppDbContext db, InstanceService instance) : AppPageModel
{
    private const int PageSize = 50;
    private const string ListName = "clients";
    private static readonly string[] States = ["online", "offline", "pending", "disabled", "updates", "patches", "findings", "critical", "reboot", "pc", "server", "hint", "docker", "hyperv"];
    private static readonly string[] StateKeys = ["q", "state", "group", "os", "update", "rule", "patch", "sort", "dir"];

    public sealed record ViewLink(string Name, string Url, bool Active, int? Count = null, string? Tone = null);

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public IReadOnlyList<ClientRow> Items { get; private set; } = [];

    public IReadOnlyList<ViewLink> Views { get; private set; } = [];

    public IReadOnlyList<SavedView> OwnViews { get; private set; } = [];

    public IReadOnlyList<string> Columns { get; private set; } = ClientColumns.Default;

    /// <summary>The search, the filters and the sort of the address (the dialog of the columns sends them along).</summary>
    public IReadOnlyList<(string Key, string Value)> State { get; private set; } = [];

    public ClientPreview? Preview { get; private set; }

    [BindProperty] public string ViewName { get; set; } = string.Empty;

    [BindProperty] public string ViewQuery { get; set; } = string.Empty;

    public string Zone => Me.TimeZone;

    public bool CanRun => Me.Can(Permission.ScriptsRun) || Me.Can(Permission.PackagesDeploy);

    public bool CanPower => Me.Can(Permission.DevicesPower);

    public bool CanMessage => Me.Can(Permission.DevicesSessions);

    /// <summary>Whether the rows have a box at all: only when something can be done with several.</summary>
    public bool CanSelect => CanRun || CanPower || CanMessage;

    public bool CanEnroll => Me.Can(Permission.ClientsEnroll);

    /// <summary>What a view keeps: everything of the address but the page and the row that is shown.</summary>
    public string CurrentQuery => string.Join('&', State.Select(s => $"{s.Key}={Uri.EscapeDataString(s.Value)}").Concat(Columns.SequenceEqual(ClientColumns.Default) ? [] : [$"cols={string.Join(',', Columns)}"]));

    public string ExportUrl => "/clients?handler=Export" + (CurrentQuery.Length == 0 ? string.Empty : "&" + CurrentQuery);

    /// <summary>What of the columns stays when the window gets narrow: the first two on a tablet, the numbers always.</summary>
    public string? CellClass(string column)
    {
        if (column is "findings" or "patches" or "updates")
        {
            return "mat-num mat-table__keep-label";
        }

        if (column is "cpu" or "memory")
        {
            return "mh-load-cell mat-hide-md";
        }

        var place = Columns.Where(c => c is not ("findings" or "patches" or "updates" or "cpu" or "memory")).ToList().IndexOf(column);
        return column == "hint" ? null : place == 0 ? "mat-hide-sm" : "mat-hide-md";
    }

    public async Task<IActionResult> OnGetAsync()
    {
        var ct = HttpContext.RequestAborted;
        var c = Criteria(ListQuery.Page(Request), PageSize);
        var list = await ClientService.ListAsync(db, Me.Actor, c, ct);
        if (list is null)
        {
            return NotFound();
        }

        Items = list.Items;
        Columns = ClientColumns.Parse(Request.Query["cols"]);
        State = StateKeys.Select(k => (Key: k, Value: ListQuery.Text(Request, k))).Where(p => !string.IsNullOrEmpty(p.Value)).Select(p => (p.Key, p.Value!)).ToList();
        var groups = await GroupService.ChoicesAsync(db, Me.Actor, ct);
        var systems = await ClientService.SystemsAsync(db, Me.Actor, ct);
        var updates = await UpdateService.ListAsync(db, Me.Actor, null, null, ct);
        var rules = await ComplianceService.RulesAsync(db, Me.Actor, ct) ?? [];
        var patch = c.PatchId is { } p && await PatchService.GetAsync(db, Me.Actor, p, ct) is { } found ? found.Patch : null;
        var filters = new List<FilterField>
        {
            new("state", Text.T("Common.Status"), States.Select(s => new FilterOption(s, Text.T("Clients.State." + Capital(s)))).ToList(), c.State),
            new("group", Text.T("Groups.One"), groups.Select(x => new FilterOption(Id(x.Id), x.Name)).ToList(), c.GroupId is { } g ? Id(g) : null),
            new("os", Text.T("Clients.Col.System"), systems.Select(s => new FilterOption(s, Ui.Os(s))).ToList(), c.System),
            new("update", Text.T("Clients.UpdateFor"), (updates?.Items ?? []).Select(u => new FilterOption(u.WingetId, u.Name)).ToList(), c.Update),
        };
        if (rules.Count > 0)
        {
            filters.Add(new FilterField("rule", Text.T("Clients.BreaksRule"), rules.Select(r => new FilterOption(Id(r.Rule.Id), ComplianceService.NameOf(r.Rule))).ToList(), c.RuleId is { } r0 ? Id(r0) : null));
        }

        if (patch is not null)
        {
            filters.Add(new FilterField("patch", Text.T("Clients.MissesPatch"), [new FilterOption(Id(patch.Id), patch.Kb ?? patch.Title)], Id(patch.Id)));
        }

        Toolbar = new ToolbarModel
        {
            Id = "clients",
            Action = "/clients",
            Label = Text.T("Clients.Title"),
            Search = c.Search,
            SearchField = true,
            SearchPlaceholder = Text.T("Clients.Search"),
            Filters = filters,
            SortOptions =
            [
                new("name", Text.T("Common.Name")), new("seen", Text.T("Clients.Col.LastSeen")), new("findings", Text.T("Clients.Column.findings")), new("patches", Text.T("Clients.Column.patches")),
                new("updates", Text.T("Clients.Col.Updates")), new("cpu", Text.T("Load.cpu")), new("memory", Text.T("Load.memory")), new("os", Text.T("Clients.Col.System")), new("user", Text.T("Clients.Col.User")), new("created", Text.T("Clients.Enrolled")),
            ],
            Sort = c.Sort,
            Descending = c.Descending,
            DefaultSort = "name",
            Total = list.Total,
            Matching = list.Matching,
            Noun = Text.T("Clients.Many"),
            NounOne = Text.T("Clients.One"),
            Keep = new Dictionary<string, string?> { ["cols"] = Columns.SequenceEqual(ClientColumns.Default) ? null : string.Join(',', Columns) },
        };
        Pager = new PagerModel { Page = c.Page, PageSize = PageSize, Total = list.Matching, Url = Toolbar.UrlWithPage };
        await LoadViewsAsync(ct);
        if (Items.Count > 0)
        {
            // the first one of the list when none is chosen: the pane is never empty
            var chosen = long.TryParse(Request.Query["sel"], NumberStyles.None, CultureInfo.InvariantCulture, out var selected) && Items.Any(i => i.Id == selected) ? selected : Items[0].Id;
            Preview = await ClientPreview.LoadAsync(db, Me.Actor, instance, chosen, ct);
        }

        return Page();
    }

    /// <summary>The list as it is filtered, with its columns, as an Excel file.</summary>
    public async Task<IActionResult> OnGetExportAsync()
    {
        var list = await ClientService.ListAsync(db, Me.Actor, Criteria(1, ReportService.MaxRows), HttpContext.RequestAborted);
        if (list is null)
        {
            return NotFound();
        }

        var columns = ClientColumns.Parse(Request.Query["cols"]);
        var heads = new[] { Text.T("Common.Name"), Text.T("Common.Status") }.Concat(columns.Select(c => Text.T("Clients.Column." + c))).ToList();
        var rows = list.Items.Select(IReadOnlyList<object?> (c) => new object?[] { c.Name, StateText(c) }.Concat(columns.Select(k => Cell(c, k))).ToList()).ToList();
        var name = Text.T("Clients.Title");
        return File(ReportService.Excel(new ReportTable(name, columns, heads, rows, false), Zone), TableFile.ExcelType, $"{name} {Today:yyyy-MM-dd}.xlsx");
    }

    public async Task<IActionResult> OnPostSaveViewAsync()
    {
        var outcome = await SavedViews.SaveAsync(db, Me.Actor, ListName, ViewName, ViewQuery, HttpContext.RequestAborted);
        if (outcome.Ok)
        {
            Flash(Text.T("Common.SavedNamed", outcome.Value!.Name));
        }
        else
        {
            FlashError(outcome.Error ?? Text.T("Common.NotAllowed"));
        }

        return LocalRedirect("/clients" + (ViewQuery.Length == 0 ? string.Empty : "?" + ViewQuery.TrimStart('?')));
    }

    public async Task<IActionResult> OnPostDeleteViewAsync(long view)
    {
        await SavedViews.DeleteAsync(db, Me.Actor, view, HttpContext.RequestAborted);
        return LocalRedirect("/clients");
    }

    private ClientCriteria Criteria(int page, int size)
        => new(ListQuery.Text(Request, "q"), ListQuery.Text(Request, "state"), Number("group"), ListQuery.Text(Request, "os"), ListQuery.Text(Request, "sort") ?? "name",
            ListQuery.Descending(Request), page, size, ListQuery.Text(Request, "update"), Number("rule"), Number("patch"));

    private long? Number(string name) => long.TryParse(ListQuery.Text(Request, name), NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : null;

    private async Task LoadViewsAsync(CancellationToken ct)
    {
        var o = await ClientService.OverviewAsync(db, Me.Actor, ct);
        var query = CurrentQuery;
        ViewLink Ready(string key, string? state, int? count, string? tone = null)
        {
            var q = state is null ? string.Empty : "state=" + state;
            return new ViewLink(Text.T(key), "/clients" + (q.Length == 0 ? string.Empty : "?" + q), query == q, count, tone);
        }

        OwnViews = await SavedViews.ListAsync(db, Me.Actor, ListName, ct);
        var views = new List<ViewLink> { Ready("Views.All", null, o?.Total) };
        if (o is not null)
        {
            if (o.Servers > 0)
            {
                views.Add(Ready("Clients.State.Pc", "pc", o.Pcs));
                views.Add(Ready("Clients.State.Server", "server", o.Servers));
            }

            views.Add(Ready("Clients.State.Hint", "hint", o.Hints, "warn"));
            views.Add(Ready("Clients.State.Offline", "offline", o.Offline));
            if (o.Pending > 0)
            {
                views.Add(Ready("Clients.State.Pending", "pending", o.Pending, "warn"));
            }
        }

        views.AddRange(OwnViews.Select(v => new ViewLink(v.Name, "/clients" + (v.Query.Length == 0 ? string.Empty : "?" + v.Query), v.Query == query && query.Length > 0)));
        Views = views;
    }

    private static string StateText(ClientRow c)
        => Text.T("Clients.State." + (c.Status switch { ClientStatus.Pending => "Pending", ClientStatus.Disabled => "Disabled", _ => c.Online ? "Online" : "Offline" }));

    private static object? Cell(ClientRow c, string column) => column switch
    {
        "who" => c.People.Length > 0 ? c.People : c.Roles,
        "cpu" => c.Online ? (long?)c.Cpu : null,
        "memory" => c.Online ? (long?)c.Memory : null,
        "hint" => c.Status == ClientStatus.Active ? Text.T("Device.Hint." + c.Hint) : null,
        "os" => c.OperatingSystem,
        "build" => c.OsBuild,
        "user" => c.LastUser,
        "assigned" => c.AssignedTo,
        "seen" => c.LastSeen,
        "findings" => (long)c.Findings,
        "patches" => c.Scanned ? (long)c.Patches : null,
        "updates" => (long)c.Updates,
        "address" => c.IpAddresses,
        "domain" => c.Domain,
        "model" => c.Model,
        "serial" => c.SerialNumber,
        "inventory" => c.InventoryNumber,
        "location" => c.Location,
        "tags" => c.Tags,
        "agent" => c.AgentVersion,
        _ => null,
    };

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    private static string Capital(string s) => char.ToUpperInvariant(s[0]) + s[1..];
}
