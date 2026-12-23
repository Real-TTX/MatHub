using MatHub.Data;
using MatHub.Localization;
using MatHub.Services;
using MatHub.Services.Access;
using MatHub.Services.Licenses;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Licenses;

/// <summary>The bought licences and how many of them the inventory finds in use.</summary>
public sealed class IndexModel(AppDbContext db) : AppPageModel
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public IReadOnlyList<LicenseRow> Items { get; private set; } = [];

    public bool CanManage => Me.Can(Permission.LicensesManage);

    public async Task<IActionResult> OnGetAsync()
    {
        var ct = HttpContext.RequestAborted;
        var search = ListQuery.Text(Request, "q");
        var state = ListQuery.Text(Request, "state");
        var sort = ListQuery.Text(Request, "sort") ?? "name";
        var desc = ListQuery.Descending(Request);
        if (await LicenseService.ListAsync(db, Me.Actor, null, ct) is not { } all)
        {
            return NotFound();
        }

        var rows = (string.IsNullOrWhiteSpace(search) ? all : await LicenseService.ListAsync(db, Me.Actor, search, ct) ?? []).Where(r => state switch
        {
            "over" => r.Over,
            "expired" => r.Expired,
            "soon" => r.ExpiresSoon,
            _ => true,
        });
        rows = sort switch
        {
            "expires" => rows.OrderBy(r => r.License.ExpiresDate ?? DateOnly.MaxValue),
            "used" => rows.OrderBy(r => r.Used),
            _ => rows.OrderBy(r => r.License.Name, StringComparer.CurrentCultureIgnoreCase),
        };
        Items = desc ? rows.Reverse().ToList() : rows.ToList();
        Toolbar = new ToolbarModel
        {
            Id = "licenses",
            Action = "/licenses",
            Label = Text.T("Licenses.Title"),
            Search = search,
            SearchField = true,
            SearchPlaceholder = Text.T("Licenses.Search"),
            Filters = [new FilterField("state", Text.T("Common.State"), [new("over", Text.T("Licenses.State.Over")), new("expired", Text.T("Licenses.Expired")), new("soon", Text.T("Licenses.ExpiresSoon"))], state)],
            SortOptions = [new("name", Text.T("Common.Name")), new("expires", Text.T("Licenses.Expires")), new("used", Text.T("Licenses.Used"))],
            Sort = sort,
            Descending = desc,
            DefaultSort = "name",
            Total = all.Count,
            Matching = Items.Count,
            Noun = Text.T("Licenses.Title"),
            NounOne = Text.T("Licenses.One"),
        };
        return Page();
    }
}
