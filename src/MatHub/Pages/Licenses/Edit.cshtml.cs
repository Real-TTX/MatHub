using System.Globalization;
using MatHub.Data;
using MatHub.Localization;
using MatHub.Services;
using MatHub.Services.Access;
using MatHub.Services.Licenses;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Licenses;

/// <summary>A licence: what it covers, how many seats, until when; beside it the computers the program is on. The key is shown on request only, and the look is written down.</summary>
public sealed class EditModel(AppDbContext db, IDataProtectionProvider protection) : AppPageModel
{
    [BindProperty(SupportsGet = true)] public long? Id { get; set; }

    [BindProperty] public string Name { get; set; } = string.Empty;

    [BindProperty] public string Publisher { get; set; } = string.Empty;

    [BindProperty] public string SoftwareMatch { get; set; } = string.Empty;

    [BindProperty] public int Seats { get; set; }

    [BindProperty] public string PurchaseDate { get; set; } = string.Empty;

    [BindProperty] public string ExpiresDate { get; set; } = string.Empty;

    /// <summary>As text: a number field sends a point whatever the language of the page is.</summary>
    [BindProperty] public string Cost { get; set; } = string.Empty;

    [BindProperty] public string ContractNumber { get; set; } = string.Empty;

    [BindProperty] public string Key { get; set; } = string.Empty;

    [BindProperty] public bool ClearKey { get; set; }

    [BindProperty] public string Notes { get; set; } = string.Empty;

    public bool HasKey { get; private set; }

    public string? Revealed { get; private set; }

    public IReadOnlyList<LicenseUse> Uses { get; private set; } = [];

    public int Devices => Uses.Select(u => u.ClientId).Distinct().Count();

    public bool IsNew => Id is null;

    public bool CanManage => Me.Can(Permission.LicensesManage) && Me.Actor.ReachesAll;

    public async Task<IActionResult> OnGetAsync() => IsNew ? CanManage ? Page() : NotFound() : await FillAsync() ? Page() : NotFound();

    public async Task<IActionResult> OnPostAsync()
    {
        var form = new LicenseForm(Name, Publisher, SoftwareMatch, Seats, Dates.ParseIso(PurchaseDate), Dates.ParseIso(ExpiresDate),
            decimal.TryParse(Cost, NumberStyles.Number, CultureInfo.InvariantCulture, out var cost) && cost >= 0 ? cost : null, ContractNumber, Key, ClearKey, Notes);
        var outcome = await LicenseService.SaveAsync(db, Me.Actor, protection, Id, form, HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        if (!outcome.Ok)
        {
            ModelState.AddModelError(nameof(Name), outcome.Error!);
            if (Id is { } id && await LicenseService.GetAsync(db, Me.Actor, id, HttpContext.RequestAborted) is { } found)
            {
                (HasKey, Uses) = (found.License.KeyProtected is not null, found.Uses);
            }

            return Page();
        }

        Flash(Text.T("Common.SavedNamed", outcome.Value!.Name));
        return LocalRedirect("/licenses");
    }

    public async Task<IActionResult> OnPostRevealAsync()
    {
        var outcome = await LicenseService.RevealAsync(db, Me.Actor, protection, Id ?? 0, HttpContext.RequestAborted);
        if (outcome.NotAllowed || !await FillAsync())
        {
            return NotFound();
        }

        // the answer of this request only: no key in a cookie or an address, and no copy in a cache
        ModelState.Clear();
        Response.Headers.CacheControl = "no-store";
        Revealed = outcome.Ok ? outcome.Value : outcome.Error;
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        var outcome = await LicenseService.DeleteAsync(db, Me.Actor, Id ?? 0, HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        Flash(Text.T("Common.DeletedNamed", outcome.Value!));
        return LocalRedirect("/licenses");
    }

    private async Task<bool> FillAsync()
    {
        if (await LicenseService.GetAsync(db, Me.Actor, Id ?? 0, HttpContext.RequestAborted) is not { } found)
        {
            return false;
        }

        var l = found.License;
        (Name, Publisher, SoftwareMatch, Seats) = (l.Name, l.Publisher ?? string.Empty, l.SoftwareMatch, l.Seats);
        (PurchaseDate, ExpiresDate) = (Dates.Iso(l.PurchaseDate), Dates.Iso(l.ExpiresDate));
        (Cost, ContractNumber, Notes) = (l.Cost?.ToString(CultureInfo.InvariantCulture) ?? string.Empty, l.ContractNumber ?? string.Empty, l.Notes ?? string.Empty);
        (HasKey, Uses) = (l.KeyProtected is not null, found.Uses);
        return true;
    }
}
