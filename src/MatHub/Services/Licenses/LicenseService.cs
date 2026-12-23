using MatHub.Data;
using MatHub.Services.Access;
using MatHub.Services.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Services.Licenses;

public sealed record LicenseForm(string Name, string? Publisher, string SoftwareMatch, int Seats, DateOnly? PurchaseDate, DateOnly? ExpiresDate, decimal? Cost, string? ContractNumber, string? Key, bool ClearKey, string? Notes);

/// <param name="Used">The clients that have one of the programs.</param>
public sealed record LicenseRow(License License, int Used)
{
    public bool Over => License.Seats > 0 && Used > License.Seats;

    public bool Expired => License.ExpiresDate is { } d && d < DateOnly.FromDateTime(DateTime.UtcNow);

    public bool ExpiresSoon => !Expired && License.ExpiresDate is { } d && d <= DateOnly.FromDateTime(DateTime.UtcNow.AddDays(60));
}

public sealed record LicenseUse(long ClientId, string Client, string Program, string? Version, string? User);

/// <summary>Bought licences against what the inventory finds. The numbers are about the whole company, so only somebody who reaches every client sees them.</summary>
public static class LicenseService
{
    private const string Purpose = "MatHub.License";

    public static async Task<IReadOnlyList<LicenseRow>?> ListAsync(AppDbContext db, Actor actor, string? search = null, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.LicensesView) || !actor.ReachesAll)
        {
            return null;
        }

        var licenses = await db.Licenses.AsNoTracking().OrderBy(l => l.Name).ToListAsync(ct);
        var rows = new List<LicenseRow>();
        foreach (var l in licenses.Where(l => string.IsNullOrWhiteSpace(search) || (l.Name + " " + l.Publisher + " " + l.ContractNumber).Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            rows.Add(new LicenseRow(l, await Uses(db, l.SoftwareMatch).Select(s => s.ClientId).Distinct().CountAsync(ct)));
        }

        return rows;
    }

    private static IQueryable<ClientSoftware> Uses(AppDbContext db, string match)
    {
        var pattern = $"%{ComplianceService.Escape(match)}%";
        return db.ClientSoftware.AsNoTracking().Where(s => s.Client!.UpdateState != SoftEntity.Deleted && s.Client.Status != ClientStatus.Disabled && EF.Functions.ILike(s.Name, pattern));
    }

    public static async Task<(License License, IReadOnlyList<LicenseUse> Uses)?> GetAsync(AppDbContext db, Actor actor, long id, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.LicensesView) || !actor.ReachesAll || await db.Licenses.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, ct) is not { } license)
        {
            return null;
        }

        var uses = await Uses(db, license.SoftwareMatch).OrderBy(s => s.Client!.Name).Select(s => new LicenseUse(s.ClientId, s.Client!.Name, s.Name, s.Version, s.Client.AssignedTo ?? s.Client.LastUser)).Take(2000).ToListAsync(ct);
        return (license, uses.DistinctBy(u => (u.ClientId, u.Program)).ToList());
    }

    /// <summary>The licence key in clear text; the look at it is written down.</summary>
    public static async Task<Outcome<string>> RevealAsync(AppDbContext db, Actor actor, IDataProtectionProvider protection, long id, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.LicensesManage) || !actor.ReachesAll || await db.Licenses.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, ct) is not { KeyProtected: { } key } license)
        {
            return Outcome<string>.Denied();
        }

        ActivityLog.Add(db, actor, "license", "reveal", license.Name);
        await db.SaveChangesAsync(ct);
        try
        {
            return Outcome<string>.Success(protection.CreateProtector(Purpose).Unprotect(key));
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return Outcome<string>.Fail(Localization.Text.T("Licenses.Error.Key"));
        }
    }

    public static async Task<Outcome<License>> SaveAsync(AppDbContext db, Actor actor, IDataProtectionProvider protection, long? id, LicenseForm form, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.LicensesManage) || !actor.ReachesAll)
        {
            return Outcome<License>.Denied();
        }

        if (string.IsNullOrWhiteSpace(form.Name))
        {
            return Outcome<License>.Fail(Localization.Text.T("Common.NameRequired"));
        }

        var match = string.IsNullOrWhiteSpace(form.SoftwareMatch) ? form.Name.Trim() : form.SoftwareMatch.Trim();
        var l = id is { } existing ? await db.Licenses.FirstOrDefaultAsync(x => x.Id == existing, ct) : new License();
        if (l is null)
        {
            return Outcome<License>.Denied();
        }

        static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        l.Name = form.Name.Trim();
        l.Publisher = Clean(form.Publisher);
        l.SoftwareMatch = match;
        l.Seats = Math.Clamp(form.Seats, 0, 1_000_000);
        l.PurchaseDate = form.PurchaseDate;
        l.ExpiresDate = form.ExpiresDate;
        l.Cost = form.Cost;
        l.ContractNumber = Clean(form.ContractNumber);
        l.Notes = Clean(form.Notes);
        if (Clean(form.Key) is { } key)
        {
            l.KeyProtected = protection.CreateProtector(Purpose).Protect(key);
        }
        else if (form.ClearKey)
        {
            l.KeyProtected = null;
        }

        if (id is null)
        {
            db.Licenses.Add(l);
        }

        ActivityLog.Add(db, actor, "license", id is null ? "create" : "update", l.Name);
        await db.SaveChangesAsync(ct);
        return Outcome<License>.Success(l);
    }

    public static async Task<Outcome<string>> DeleteAsync(AppDbContext db, Actor actor, long id, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.LicensesManage) || !actor.ReachesAll || await db.Licenses.FirstOrDefaultAsync(x => x.Id == id, ct) is not { } l)
        {
            return Outcome<string>.Denied();
        }

        db.Licenses.Remove(l);
        ActivityLog.Add(db, actor, "license", "delete", l.Name);
        await db.SaveChangesAsync(ct);
        return Outcome<string>.Success(l.Name);
    }
}
