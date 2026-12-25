using System.Globalization;
using MatHub.Controls;
using MatHub.Data;
using MatHub.Localization;
using MatHub.Services;
using MatHub.Services.Clients;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Clients;

/// <summary>
/// What a person may change of a device (description, tags, the static groups, what is known about it as a thing somebody bought, whether it is protected), and its removal.
/// </summary>
public sealed class EditModel(AppDbContext db) : ClientPageModel(db)
{
    [BindProperty] public string Description { get; set; } = string.Empty;

    [BindProperty] public string Tags { get; set; } = string.Empty;

    /// <summary>The static groups, joined by ", " (the select with several choices).</summary>
    [BindProperty] public string Groups { get; set; } = string.Empty;

    [BindProperty] public string InventoryNumber { get; set; } = string.Empty;

    [BindProperty] public string AssignedTo { get; set; } = string.Empty;

    [BindProperty] public string Location { get; set; } = string.Empty;

    [BindProperty] public string CostCenter { get; set; } = string.Empty;

    [BindProperty] public string Supplier { get; set; } = string.Empty;

    [BindProperty] public string PurchaseDate { get; set; } = string.Empty;

    [BindProperty] public string WarrantyDate { get; set; } = string.Empty;

    /// <summary>Only people with the right for protected devices work on it.</summary>
    [BindProperty] public bool Protected { get; set; }

    public List<Choice> GroupChoices { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadAsync())
        {
            return NotFound();
        }

        Protected = Client.Protected;
        Description = Client.Description ?? string.Empty;
        Tags = Client.Tags.Replace(",", ", ", StringComparison.Ordinal);
        InventoryNumber = Client.InventoryNumber ?? string.Empty;
        AssignedTo = Client.AssignedTo ?? string.Empty;
        Location = Client.Location ?? string.Empty;
        CostCenter = Client.CostCenter ?? string.Empty;
        Supplier = Client.Supplier ?? string.Empty;
        PurchaseDate = Dates.Iso(Client.PurchaseDate);
        WarrantyDate = Dates.Iso(Client.WarrantyDate);
        Groups = string.Join(", ", Detail.Groups.Where(g => g.Kind == GroupKind.Static).Select(g => g.Id));
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var ids = Groups.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(v => long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : 0).Where(id => id > 0).ToList();
        var form = new ClientForm(Description, Tags, ids)
        {
            InventoryNumber = InventoryNumber, AssignedTo = AssignedTo, Location = Location, CostCenter = CostCenter, Supplier = Supplier,
            PurchaseDate = Dates.ParseIso(PurchaseDate), WarrantyDate = Dates.ParseIso(WarrantyDate), Protected = Me.Can(MatHub.Services.Access.Permission.DevicesProtected) && Request.Form.ContainsKey(nameof(Protected)) ? Protected : null,
        };
        var outcome = await ClientService.SaveAsync(Db, Me.Actor, Id, form, HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        if (!outcome.Ok)
        {
            FlashError(outcome.Error!);
            return LocalRedirect($"/clients/{Id}/edit");
        }

        Flash(Text.T("Common.SavedNamed", outcome.Value!.Name));
        return LocalRedirect($"/clients/{Id}");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        var outcome = await ClientService.DeleteAsync(Db, Me.Actor, Id, HttpContext.RequestAborted);
        if (outcome.NotAllowed)
        {
            return NotFound();
        }

        if (!outcome.Ok)
        {
            FlashError(outcome.Error!);
            return LocalRedirect($"/clients/{Id}/edit");
        }

        Flash(Text.T("Common.DeletedNamed", outcome.Value!));
        return LocalRedirect("/clients");
    }

    private async Task<bool> LoadAsync()
    {
        if (!await LoadClientAsync())
        {
            return false;
        }

        var groups = await GroupService.ChoicesAsync(Db, Me.Actor, HttpContext.RequestAborted);
        GroupChoices = groups.Where(g => g.Kind == GroupKind.Static).Select(g => new Choice(g.Id.ToString(CultureInfo.InvariantCulture), g.Name, null, g.Colour)).ToList();
        return true;
    }
}
