using System.Globalization;
using MatHub.Controls;
using MatHub.Data;
using MatHub.Localization;
using MatHub.Services.Access;
using MatHub.Services.Clients;
using MatHub.Services.Mail;
using MatHub.Services.Reports;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Reports;

/// <summary>A report: its columns in their order, its conditions, and the mail that brings it. What it is about is chosen when it is made and stays.</summary>
public sealed class EditModel(AppDbContext db, MailService mail) : AppPageModel
{
    public sealed class ConditionInput
    {
        public string Field { get; set; } = string.Empty;

        public ReportOperator Operator { get; set; } = ReportOperator.Contains;

        public string Value { get; set; } = string.Empty;
    }

    [BindProperty(SupportsGet = true)] public long? Id { get; set; }

    [BindProperty(SupportsGet = true)] public ReportKind Kind { get; set; } = ReportKind.Clients;

    [BindProperty] public string Name { get; set; } = string.Empty;

    [BindProperty] public string Description { get; set; } = string.Empty;

    [BindProperty] public List<string> Columns { get; set; } = [];

    [BindProperty] public List<ConditionInput> Conditions { get; set; } = [];

    [BindProperty] public string GroupId { get; set; } = string.Empty;

    [BindProperty] public ReportSchedule Schedule { get; set; } = ReportSchedule.None;

    [BindProperty] public string Recipients { get; set; } = string.Empty;

    public IReadOnlyList<string> Known => ReportService.Columns[Kind];

    public List<Choice> Fields => Known.Select(c => new Choice(c, Text.T("Reports.Column." + c))).ToList();

    public List<Choice> Operators { get; } = Enum.GetValues<ReportOperator>().Select(o => new Choice(o.ToString(), Text.T("Reports.Operator." + o))).ToList();

    public List<Choice> Schedules { get; } = Enum.GetValues<ReportSchedule>().Select(s => new Choice(s.ToString(), Text.T("Reports.Schedule." + s))).ToList();

    public List<Choice> GroupChoices { get; private set; } = [];

    public bool MailOn => mail.Describe(Languages.Current) is not null;

    public bool IsNew => Id is null;

    public async Task<IActionResult> OnGetAsync()
    {
        if (!Me.Can(Permission.ReportsManage) || !Enum.IsDefined(Kind))
        {
            return NotFound();
        }

        if (Id is { } id)
        {
            if (await ReportService.GetAsync(db, Me.Actor, id, HttpContext.RequestAborted) is not { } r)
            {
                return NotFound();
            }

            (Kind, Name, Description, Schedule, Recipients) = (r.Kind, r.Name, r.Description ?? string.Empty, r.Schedule, r.Recipients ?? string.Empty);
            GroupId = r.ClientGroupId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            Columns = r.Columns.Split(',').Where(Known.Contains).ToList();
            Conditions = ReportService.ConditionsOf(r).Select(c => new ConditionInput { Field = c.Column, Operator = c.Operator, Value = c.Value }).ToList();
        }
        else
        {
            Columns = Known.Take(8).ToList();
        }

        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!Enum.IsDefined(Kind))
        {
            return NotFound();
        }

        var group = long.TryParse(GroupId, NumberStyles.None, CultureInfo.InvariantCulture, out var g) ? g : (long?)null;
        var form = new ReportForm(Name, Description, Kind, Columns, Conditions.Select(c => new ReportCondition(c.Field, c.Operator, c.Value)).ToList(), group, Schedule, Recipients);
        var outcome = await ReportService.SaveAsync(db, Me.Actor, Id, form, HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        if (!outcome.Ok)
        {
            ModelState.AddModelError(string.IsNullOrWhiteSpace(Name) ? nameof(Name) : !Columns.Any(Known.Contains) ? nameof(Columns) : nameof(Recipients), outcome.Error!);
            await LoadAsync();
            return Page();
        }

        Flash(Text.T("Common.SavedNamed", outcome.Value!.Name));
        return LocalRedirect($"/reports/{outcome.Value.Id}");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        var outcome = await ReportService.DeleteAsync(db, Me.Actor, Id ?? 0, HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        Flash(Text.T("Common.DeletedNamed", outcome.Value!));
        return LocalRedirect("/reports");
    }

    private async Task LoadAsync()
    {
        if (Conditions.Count == 0)
        {
            Conditions = [new()];
        }

        GroupChoices = [new(string.Empty, Text.T("Rings.Everybody")), .. (await GroupService.ChoicesAsync(db, Me.Actor, HttpContext.RequestAborted)).Select(x => new Choice(x.Id.ToString(CultureInfo.InvariantCulture), x.Name, null, x.Colour))];
    }
}
