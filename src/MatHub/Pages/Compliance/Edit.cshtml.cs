using System.Globalization;
using MatHub.Controls;
using MatHub.Data;
using MatHub.Localization;
using MatHub.Services.Access;
using MatHub.Services.Clients;
using MatHub.Services.Scripts;
using MatHub.Services.Security;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Compliance;

/// <summary>A rule: what it checks, how heavy it is, for whom, and what happens when a client breaks it (a script repairs it, somebody hears of it).</summary>
public sealed class EditModel(AppDbContext db) : AppPageModel
{
    [BindProperty(SupportsGet = true)] public long? Id { get; set; }

    [BindProperty] public string Name { get; set; } = string.Empty;

    [BindProperty] public RuleKind Kind { get; set; } = RuleKind.SoftwareForbidden;

    [BindProperty] public string Number { get; set; } = string.Empty;

    [BindProperty] public string Word { get; set; } = string.Empty;

    [BindProperty] public RuleSeverity Severity { get; set; } = RuleSeverity.Warning;

    [BindProperty] public string Groups { get; set; } = string.Empty;

    [BindProperty] public string ScriptId { get; set; } = string.Empty;

    [BindProperty] public bool Alert { get; set; }

    [BindProperty] public bool IsActive { get; set; } = true;

    /// <summary>The name of the rule as it is saved.</summary>
    public string Title { get; private set; } = string.Empty;

    public IReadOnlyList<FindingRow> Findings { get; private set; } = [];

    public List<Choice> GroupChoices { get; private set; } = [];

    public List<Choice> ScriptChoices { get; private set; } = [];

    public List<Choice> Kinds { get; } = Enum.GetValues<RuleKind>().Select(k => new Choice(k.ToString(), Text.T("Compliance.Kind." + k))).ToList();

    public List<Choice> Severities { get; } = new[] { RuleSeverity.Critical, RuleSeverity.Warning, RuleSeverity.Info }.Select(s => new Choice(s.ToString(), Text.T("Compliance.Severity." + s))).ToList();

    public string NumberKinds { get; } = string.Join(',', Enum.GetValues<RuleKind>().Where(ComplianceService.NeedsNumber));

    public string TextKinds { get; } = string.Join(',', Enum.GetValues<RuleKind>().Where(ComplianceService.NeedsText));

    public string Zone => Me.TimeZone;

    public bool IsNew => Id is null;

    public bool CanManage => Me.Can(Permission.ComplianceManage) && Me.Actor.ReachesAll;

    public bool CanRepair => Me.Can(Permission.ScriptsRun);

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is { } id)
        {
            if (await ComplianceService.GetAsync(db, Me.Actor, id, HttpContext.RequestAborted) is not { } r)
            {
                return NotFound();
            }

            (Name, Kind, Severity, Alert, IsActive) = (r.Name, r.Kind, r.Severity, r.Alert, r.IsActive);
            Groups = Joined(r.GroupIds);
            ScriptId = r.ScriptId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            Number = ComplianceService.NeedsNumber(r.Kind) ? r.Value : string.Empty;
            Word = ComplianceService.NeedsText(r.Kind) ? r.Value : string.Empty;
        }
        else if (!CanManage)
        {
            return NotFound();
        }

        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var script = long.TryParse(ScriptId, NumberStyles.None, CultureInfo.InvariantCulture, out var s) ? s : (long?)null;
        var form = new RuleForm(Name, Kind, ComplianceService.NeedsNumber(Kind) ? Number : Word, Severity, Ids(Groups), script, Alert, IsActive);
        var outcome = await ComplianceService.SaveAsync(db, Me.Actor, Id, form, HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        if (!outcome.Ok)
        {
            ModelState.AddModelError(ComplianceService.NeedsNumber(Kind) ? nameof(Number) : ComplianceService.NeedsText(Kind) && string.IsNullOrWhiteSpace(Word) ? nameof(Word) : nameof(ScriptId), outcome.Error!);
            await LoadAsync();
            return Page();
        }

        Flash(Text.T("Common.SavedNamed", ComplianceService.NameOf(outcome.Value!)));
        return LocalRedirect("/compliance");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        var outcome = await ComplianceService.DeleteAsync(db, Me.Actor, Id ?? 0, HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        Flash(Text.T("Common.DeletedNamed", outcome.Value!));
        return LocalRedirect("/compliance");
    }

    private async Task LoadAsync()
    {
        var ct = HttpContext.RequestAborted;
        GroupChoices = (await GroupService.ChoicesAsync(db, Me.Actor, ct)).Select(g => new Choice(g.Id.ToString(CultureInfo.InvariantCulture), g.Name, null, g.Colour)).ToList();
        ScriptChoices = [new(string.Empty, Text.T("Compliance.NoRepair")), .. (await ScriptService.ChoicesAsync(db, Me.Actor, ct)).Select(x => new Choice(x.Id.ToString(CultureInfo.InvariantCulture), x.Name))];
        if (Id is { } id && await ComplianceService.GetAsync(db, Me.Actor, id, ct) is { } rule)
        {
            Title = ComplianceService.NameOf(rule);
            Findings = await ComplianceService.FindingsAsync(db, Me.Actor, null, id, ct);
        }
    }
}
