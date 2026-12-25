using MatHub.Data;
using MatHub.Protocol;
using MatHub.Services.Access;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Services.Agent;

/// <summary>What a person sees and does live on a computer. It runs as SYSTEM there: a permission of its own (<c>clients-remote</c>), and everything that changes something is written down.</summary>
public static class LiveService
{
    public const int MaxArgument = 4000;

    private static readonly HashSet<string> Reads = [LiveKinds.Processes, LiveKinds.Services, LiveKinds.Events];

    public static async Task<Outcome<LiveAnswer>> AskAsync(AppDbContext db, Actor actor, long clientId, string kind, string? argument, CancellationToken ct = default)
    {
        if (!actor.Can(Permission.ClientsRemote) || !LiveKinds.All.Contains(kind))
        {
            return Outcome<LiveAnswer>.Denied();
        }

        var client = await AccessRules.Clients(db, actor).AsNoTracking().Where(c => c.Id == clientId && c.Status == ClientStatus.Active).Select(c => new { c.Name }).FirstOrDefaultAsync(ct);
        if (client is null)
        {
            return Outcome<LiveAnswer>.Denied();
        }

        argument = argument?.Trim();
        if (!Reads.Contains(kind) && (string.IsNullOrEmpty(argument) || argument.Length > MaxArgument))
        {
            return Outcome<LiveAnswer>.Fail(Localization.Text.T("Live.Error.Argument"));
        }

        // a change on a protected device: only who may, and only with a second factor; a message changes nothing
        if (!Reads.Contains(kind) && kind != LiveKinds.Message)
        {
            var open = await Devices.DeviceService.OpenAsync(db, actor, clientId, Permission.ClientsRemote, change: true, ct: ct);
            if (!open.Ok)
            {
                return new Outcome<LiveAnswer>(null, open.Error, open.NotAllowed);
            }
        }

        if (!Reads.Contains(kind))
        {
            // written down before it happens: also when the computer does not answer any more afterwards
            ActivityLog.Add(db, actor, "client", "live-" + kind, client.Name, argument, clientId);
            await db.SaveChangesAsync(ct);
        }

        var answer = await AgentLine.AskAsync(clientId, kind, argument, TimeSpan.FromSeconds(kind == LiveKinds.Console ? 70 : 60), ct);
        return answer is null ? Outcome<LiveAnswer>.Fail(Localization.Text.T("Live.Error.NoAnswer")) : Outcome<LiveAnswer>.Success(answer);
    }

    public static void MapLive(this WebApplication app)
        => app.MapPost("/live/clients/{id:long}/{kind}", async (long id, string kind, HttpContext http, AppDbContext db, CurrentUser me, IAntiforgery anti, CancellationToken ct) =>
        {
            if (!await anti.IsRequestValidAsync(http))
            {
                return Results.BadRequest();
            }

            var form = await http.Request.ReadFormAsync(ct);
            var outcome = await AskAsync(db, me.Actor, id, kind, form["argument"], ct);
            return outcome.NotAllowed ? Results.NotFound()
                : !outcome.Ok ? Results.Json(new { ok = false, error = outcome.Error })
                : Results.Json(new { ok = outcome.Value!.Ok, data = outcome.Value.Data, error = outcome.Value.Ok ? null : outcome.Value.Data == "nobody" ? Localization.Text.T("Live.Error.Nobody") : outcome.Value.Data });
        });
}
