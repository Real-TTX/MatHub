using MatHub.Data;
using MatHub.Protocol;
using MatHub.Services.Security;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Clients;

/// <summary>A client, tab Security: which rules it breaks and how it is protected.</summary>
public sealed class SecurityModel(AppDbContext db) : ClientPageModel(db)
{
    public IReadOnlyList<FindingRow> Findings { get; private set; } = [];

    public SecurityInfo? State { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadClientAsync())
        {
            return NotFound();
        }

        Findings = await ComplianceService.FindingsAsync(Db, Me.Actor, Id, null, HttpContext.RequestAborted);
        State = ComplianceService.Read<SecurityInfo>(Client.Security);
        return Page();
    }
}
