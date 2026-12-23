using MatHub.Data;
using MatHub.Localization;
using MatHub.Services;
using MatHub.Services.Access;
using MatHub.Services.Clients;
using MatHub.Services.Security;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Compliance;

/// <summary>The rules every client has to fulfil, and how many do not.</summary>
public sealed class IndexModel(AppDbContext db) : AppPageModel
{
    private Dictionary<long, string> _groups = [];

    public ToolbarModel Toolbar { get; private set; } = null!;

    public IReadOnlyList<RuleRow> Items { get; private set; } = [];

    public ClientOverview? Overview { get; private set; }

    public bool CanManage => Me.Can(Permission.ComplianceManage) && Me.Actor.ReachesAll;

    public string GroupText(IReadOnlyList<long> ids) => ids.Count == 0 ? Text.T("Rings.Everybody") : string.Join(", ", ids.Select(id => _groups.GetValueOrDefault(id, "?")));

    public async Task<IActionResult> OnGetAsync()
    {
        var ct = HttpContext.RequestAborted;
        if (await ComplianceService.RulesAsync(db, Me.Actor, ct) is not { } rules)
        {
            return NotFound();
        }

        var search = ListQuery.Text(Request, "q");
        var severity = ListQuery.Text(Request, "severity");
        var sort = ListQuery.Text(Request, "sort") ?? "failed";
        var desc = ListQuery.Descending(Request, sort != "name");
        var rows = rules.Where(r => string.IsNullOrWhiteSpace(search) || ComplianceService.NameOf(r.Rule).Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .Where(r => severity is null || r.Rule.Severity.ToString().Equals(severity, StringComparison.OrdinalIgnoreCase));
        rows = sort switch
        {
            "name" => rows.OrderBy(r => ComplianceService.NameOf(r.Rule), StringComparer.CurrentCultureIgnoreCase),
            "severity" => rows.OrderBy(r => r.Rule.Severity).ThenBy(r => r.Failed),
            _ => rows.OrderBy(r => r.Failed).ThenBy(r => r.Rule.Severity),
        };
        Items = desc ? rows.Reverse().ToList() : rows.ToList();
        Overview = await ClientService.OverviewAsync(db, Me.Actor, ct);
        _groups = (await GroupService.ChoicesAsync(db, Me.Actor, ct)).ToDictionary(g => g.Id, g => g.Name);
        Toolbar = new ToolbarModel
        {
            Id = "rules",
            Action = "/compliance",
            Label = Text.T("Compliance.Rules"),
            Search = search,
            SearchField = true,
            SearchPlaceholder = Text.T("Compliance.Search"),
            Filters = [new FilterField("severity", Text.T("Patches.Col.Severity"), new[] { RuleSeverity.Critical, RuleSeverity.Warning, RuleSeverity.Info }.Select(s => new FilterOption(s.ToString().ToLowerInvariant(), Text.T("Compliance.Severity." + s))).ToList(), severity)],
            SortOptions = [new("failed", Text.T("Compliance.Failed")), new("severity", Text.T("Patches.Col.Severity")), new("name", Text.T("Common.Name"))],
            Sort = sort,
            Descending = desc,
            DefaultSort = "failed",
            DefaultDescending = true,
            Total = rules.Count,
            Matching = Items.Count,
            Noun = Text.T("Compliance.Rules"),
            NounOne = Text.T("Compliance.RuleOne"),
        };
        return Page();
    }
}
