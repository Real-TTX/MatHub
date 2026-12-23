using MatHub.Data;
using MatHub.Localization;
using MatHub.Services;
using MatHub.Services.Access;
using MatHub.Services.Reports;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Reports;

/// <summary>The saved reports.</summary>
public sealed class IndexModel(AppDbContext db) : AppPageModel
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public IReadOnlyList<ReportListRow> Items { get; private set; } = [];

    public string Zone => Me.TimeZone;

    public bool CanManage => Me.Can(Permission.ReportsManage);

    public async Task<IActionResult> OnGetAsync()
    {
        if (await ReportService.ListAsync(db, Me.Actor, HttpContext.RequestAborted) is not { } all)
        {
            return NotFound();
        }

        var search = ListQuery.Text(Request, "q");
        var kind = ListQuery.Text(Request, "kind");
        var sort = ListQuery.Text(Request, "sort") ?? "name";
        var desc = ListQuery.Descending(Request);
        var rows = all.Where(r => string.IsNullOrWhiteSpace(search) || (r.Name + " " + r.Description).Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .Where(r => kind is null || r.Kind.ToString().Equals(kind, StringComparison.OrdinalIgnoreCase));
        rows = sort == "kind" ? rows.OrderBy(r => r.Kind).ThenBy(r => r.Name) : rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase);
        Items = desc ? rows.Reverse().ToList() : rows.ToList();
        Toolbar = new ToolbarModel
        {
            Id = "reports",
            Action = "/reports",
            Label = Text.T("Reports.Title"),
            Search = search,
            SearchField = true,
            Filters = [new FilterField("kind", Text.T("Reports.About"), Enum.GetValues<ReportKind>().Select(k => new FilterOption(k.ToString(), Text.T("Reports.Kind." + k))).ToList(), kind)],
            SortOptions = [new("name", Text.T("Common.Name")), new("kind", Text.T("Reports.About"))],
            Sort = sort,
            Descending = desc,
            DefaultSort = "name",
            Total = all.Count,
            Matching = Items.Count,
            Noun = Text.T("Reports.Title"),
            NounOne = Text.T("Reports.One"),
        };
        return Page();
    }

    public async Task<IActionResult> OnPostUsualAsync()
    {
        var outcome = await ReportService.AddUsualAsync(db, Me.Actor, HttpContext.RequestAborted);
        return outcome.NotAllowed ? NotFound() : LocalRedirect("/reports");
    }
}
