using MatHub.Data;
using MatHub.Services.Access;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Services.Clients;

/// <summary>The views of a list a person saved for themselves.</summary>
public static class SavedViews
{
    public static async Task<IReadOnlyList<SavedView>> ListAsync(AppDbContext db, Actor actor, string list, CancellationToken ct = default)
        => await db.SavedViews.AsNoTracking().Where(v => v.UserId == actor.UserId && v.List == list).OrderBy(v => v.SortOrder).ThenBy(v => v.Id).ToListAsync(ct);

    public static async Task<Outcome<SavedView>> SaveAsync(AppDbContext db, Actor actor, string list, string name, string query, CancellationToken ct = default)
    {
        if (actor.UserId is not { } user)
        {
            return Outcome<SavedView>.Denied();
        }

        name = name.Trim();
        if (name.Length == 0)
        {
            return Outcome<SavedView>.Fail(Localization.Text.T("Common.NameRequired"));
        }

        if (query.Length > 2000 || await db.SavedViews.CountAsync(v => v.UserId == user && v.List == list, ct) >= 30)
        {
            return Outcome<SavedView>.Fail(Localization.Text.T("Views.Error.Limit"));
        }

        name = name.Length > 80 ? name[..80] : name;
        var view = await db.SavedViews.FirstOrDefaultAsync(v => v.UserId == user && v.List == list && v.Name == name, ct);
        if (view is null)
        {
            view = new SavedView { UserId = user, List = list, Name = name, SortOrder = await db.SavedViews.CountAsync(v => v.UserId == user && v.List == list, ct) };
            db.SavedViews.Add(view);
        }

        view.Query = query.TrimStart('?');
        await db.SaveChangesAsync(ct);
        return Outcome<SavedView>.Success(view);
    }

    public static async Task<bool> DeleteAsync(AppDbContext db, Actor actor, long id, CancellationToken ct = default)
        => await db.SavedViews.Where(v => v.Id == id && v.UserId == actor.UserId).ExecuteDeleteAsync(ct) > 0;
}
