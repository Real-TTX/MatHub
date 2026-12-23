using System.Text;
using MatHub.Data;
using MatHub.Services;
using MatHub.Services.Access;
using MatHub.Services.Reports;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Reports;

/// <summary>A report as it is right now: on the page, as Excel, as CSV. Everybody sees only the clients they reach.</summary>
public sealed class ViewModel(AppDbContext db) : AppPageModel
{
    private const int PageSize = 100;

    [BindProperty(SupportsGet = true)] public long Id { get; set; }

    public Report Report { get; private set; } = null!;

    public ReportTable Table { get; private set; } = null!;

    public IReadOnlyList<IReadOnlyList<object?>> Rows { get; private set; } = [];

    public PagerModel Pager { get; private set; } = null!;

    public string Zone => Me.TimeZone;

    public bool CanManage => Me.Can(Permission.ReportsManage);

    /// <summary>A column of numbers stands at the right.</summary>
    public bool Numeric(int column) => Table.Rows.Take(50).Select(r => r[column]).FirstOrDefault(c => c is not null) is int or long or double or decimal;

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await RunAsync())
        {
            return NotFound();
        }

        var page = ListQuery.Page(Request);
        Rows = Table.Rows.Skip((page - 1) * PageSize).Take(PageSize).ToList();
        Pager = new PagerModel { Page = page, PageSize = PageSize, Total = Table.Rows.Count, Url = p => $"/reports/{Id}" + (p > 1 ? "?page=" + p : string.Empty) };
        return Page();
    }

    public async Task<IActionResult> OnGetExcelAsync() => await RunAsync() ? File(ReportService.Excel(Table, Zone), TableFile.ExcelType, FileName("xlsx")) : NotFound();

    public async Task<IActionResult> OnGetCsvAsync() => await RunAsync() ? File(ReportService.Csv(Table, Zone), "text/csv; charset=utf-8", FileName("csv")) : NotFound();

    private string FileName(string extension)
    {
        var name = new StringBuilder();
        foreach (var c in Table.Name)
        {
            name.Append(char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' ? c : '_');
        }

        return $"{name} {Today:yyyy-MM-dd}.{extension}";
    }

    private async Task<bool> RunAsync()
    {
        if (await ReportService.GetAsync(db, Me.Actor, Id, HttpContext.RequestAborted) is not { } report)
        {
            return false;
        }

        Report = report;
        Table = await ReportService.RunAsync(db, Me.Actor, report, HttpContext.RequestAborted);
        return true;
    }
}
