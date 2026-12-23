using MatHub.Data;
using MatHub.Localization;
using MatHub.Protocol;
using MatHub.Services;
using MatHub.Services.Access;
using MatHub.Services.Security;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Patches;

/// <summary>The updates of Windows the clients miss or missed: search, state, class; several at once are approved or declined.</summary>
public sealed class IndexModel(AppDbContext db) : AppPageModel
{
    private const int PageSize = 50;

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public IReadOnlyList<PatchRow> Items { get; private set; } = [];

    /// <summary>No ring installs anything yet.</summary>
    public bool NoRing { get; private set; }

    public bool CanManage => Me.Can(Permission.PatchesManage);

    public bool CanDecide => CanManage && Me.Actor.ReachesAll;

    public string DecideUrl(string approval) => $"/patches?handler=Decide&approval={approval}";

    public async Task<IActionResult> OnGetAsync()
    {
        var ct = HttpContext.RequestAborted;
        var search = ListQuery.Text(Request, "q");
        var state = ListQuery.Text(Request, "state");
        var kind = ListQuery.Text(Request, "class");
        var sort = ListQuery.Text(Request, "sort") ?? "missing";
        var desc = ListQuery.Descending(Request, sort != "title");
        var page = ListQuery.Page(Request);
        var list = await PatchService.ListAsync(db, Me.Actor, new PatchCriteria(search, state, kind, null, sort, desc, page, PageSize), ct);
        if (list is null)
        {
            return NotFound();
        }

        Items = list.Items;
        NoRing = CanDecide && (await PatchService.RingsAsync(db, Me.Actor, ct))?.Any(r => r.Ring.IsActive) != true;
        Toolbar = new ToolbarModel
        {
            Id = "patches",
            Action = "/patches",
            Label = Text.T("Patches.Title"),
            Search = search,
            SearchField = true,
            SearchPlaceholder = Text.T("Patches.Search"),
            Filters =
            [
                new FilterField("state", Text.T("Common.State"), new[] { "missing", "open", "approved", "declined", "failed", "installed" }.Select(s => new FilterOption(s, Text.T("Patches.State." + s))).ToList(), state),
                new FilterField("class", Text.T("Patches.Col.Class"), PatchClasses.All.Select(c => new FilterOption(c, Text.T("Patches.Class." + c))).ToList(), kind),
            ],
            SortOptions = [new("missing", Text.T("Patches.Col.Missing")), new("released", Text.T("Patches.Col.Released")), new("title", Text.T("Patches.Col.Title"))],
            Sort = sort,
            Descending = desc,
            DefaultSort = "missing",
            DefaultDescending = true,
            Total = list.Total,
            Matching = list.Matching,
            Noun = Text.T("Patches.Many"),
            NounOne = Text.T("Patches.One"),
        };
        Pager = new PagerModel { Page = page, PageSize = PageSize, Total = list.Matching, Url = Toolbar.UrlWithPage };
        return Page();
    }

    public async Task<IActionResult> OnPostDecideAsync(PatchApproval approval, List<long> ids, string? returnUrl)
    {
        var outcome = await PatchService.DecideAsync(db, Me.Actor, ids, approval, HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        Flash(Text.T("Patches.Decided", outcome.Value));
        return Back(returnUrl, "/patches");
    }

    public async Task<IActionResult> OnPostScanAsync()
    {
        var outcome = await PatchService.RequestScanAsync(db, Me.Actor, null, HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        Flash(Text.T("Patches.ScanRequested"));
        return LocalRedirect("/patches");
    }
}
