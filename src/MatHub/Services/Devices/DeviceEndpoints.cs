using MatHub.Data;
using MatHub.Protocol;
using MatHub.Services.Access;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Services.Devices;

/// <summary>What the pages of the devices ask and do in the background (js/device.js): <c>/live/devices/…</c>. Every change carries the anti-forgery token.</summary>
public static class DeviceEndpoints
{
    public sealed record FeatureBody(IReadOnlyList<string>? Add, IReadOnlyList<string>? Remove, string? When, bool Point, bool Restart, IReadOnlyList<long>? Others);

    public sealed record HelpBody(string? Program);

    public sealed record MachineScreen(string Image, int Width, int Height);

    public static void MapDevices(this WebApplication app)
    {
        var g = app.MapGroup("/live/devices").RequireAuthorization();

        g.MapGet("/{id:long}/load", async (long id, AppDbContext db, CurrentUser me, CancellationToken ct) =>
        {
            var open = await DeviceService.OpenAsync(db, me.Actor, id, Permission.ClientsView, change: false, ct: ct);
            return open.Ok ? Answer(await DeviceService.NativeAsync<LoadHistory>(id, LiveKinds.Load, null, 15, ct)) : Results.NotFound();
        });

        // the screen of a virtual machine as Hyper-V sees it
        g.MapGet("/{id:long}/hyperv/{machine:guid}/screen", async (long id, Guid machine, AppDbContext db, CurrentUser me, CancellationToken ct) =>
            Answer(await DeviceService.ReadAsync<MachineScreen>(db, me.Actor, id, Permission.DevicesHyperV, "hyperv.screen", new { id = machine }, 30, ct)));

        // MatGate made the invitation of a help and says where its program is
        app.MapPost("/api/help/{token}", async (string token, HelpBody body, AppDbContext db, IHttpClientFactory http, IConfiguration configuration, CancellationToken ct) =>
        {
            var started = await ConnectService.StartHelpAsync(db, http, configuration["DataDirectory"] ?? "/data", token, body.Program, ct);
            return started.NotAllowed ? Results.NotFound() : Results.Json(new { ok = started.Ok, error = started.Error });
        }).AllowAnonymous().DisableAntiforgery();

        // a job this person started from a page of a device: how it went
        g.MapGet("/jobs/{id:long}", async (long id, AppDbContext db, CurrentUser me, CancellationToken ct) =>
        {
            var userId = me.Actor.UserId;
            var runs = await db.JobRuns.AsNoTracking().Where(r => r.JobId == id && r.Job!.CreateUserId == userId).Select(r => new { r.Status, r.Output }).ToListAsync(ct);
            if (runs.Count == 0)
            {
                return Results.NotFound();
            }

            var failed = runs.FirstOrDefault(r => r.Status is RunStatus.Failed or RunStatus.Cancelled);
            return Results.Json(new { done = runs.All(r => r.Status is not (RunStatus.Queued or RunStatus.Running)), ok = failed is null, error = LastLine(failed?.Output) });
        });

        Post(g, "/{id:long}/do/{section}/{verb}", async (http, db, me, ct) =>
        {
            var form = await http.Request.ReadFormAsync(ct);
            var values = form.Where(f => !f.Key.StartsWith("__", StringComparison.Ordinal)).ToDictionary(f => f.Key, f => f.Value.ToString(), StringComparer.Ordinal);
            var done = await DeviceService.DoAsync(db, me.Actor, Id(http), $"{http.Request.RouteValues["section"]}/{http.Request.RouteValues["verb"]}", values, ct);
            return Answer(done, d => new { ok = true, message = d.Message, job = d.JobId });
        });

        Post(g, "/{id:long}/session/{session:int}/{verb}", async (http, db, me, ct) =>
        {
            var form = await http.Request.ReadFormAsync(ct);
            var session = int.Parse((string)http.Request.RouteValues["session"]!, System.Globalization.CultureInfo.InvariantCulture);
            return Answer(await DeviceSessions.DoAsync(db, me.Actor, Id(http), session, (string)http.Request.RouteValues["verb"]!, form["text"], ct), m => new { ok = true, message = m });
        });

        Post(g, "/{id:long}/power/{verb}", async (http, db, me, ct) => (string)http.Request.RouteValues["verb"]! switch
        {
            "sleep" => Answer(await PowerService.SleepAsync(db, me.Actor, Id(http), ct), m => new { ok = true, message = m }),
            "wake" => Answer(await PowerService.WakeAsync(db, me.Actor, Id(http), ct), m => new { ok = true, message = m }),
            _ => Results.NotFound(),
        });

        Post(g, "/{id:long}/features/{verb}", async (http, db, me, ct) =>
        {
            if (await http.Request.ReadFromJsonAsync<FeatureBody>(ct) is not { } body)
            {
                return Results.BadRequest();
            }

            if ((string)http.Request.RouteValues["verb"]! == "preview")
            {
                return Answer(await FeatureService.PreviewAsync(db, me.Actor, Id(http), body.Add ?? [], body.Remove ?? [], ct), p => new { ok = true, data = p });
            }

            var job = await FeatureService.ApplyAsync(db, me.Actor, [Id(http), .. body.Others ?? []], new FeatureChange(body.Add ?? [], body.Remove ?? [], body.When == "window" ? "window" : "now", body.Point, body.Restart), ct);
            return Answer(job, j => new { ok = true, message = j.Name, job = j.Start == JobStart.Now ? j.Id : (long?)null, waits = j.Start != JobStart.Now });
        });
    }

    private static long Id(HttpContext http) => long.Parse((string)http.Request.RouteValues["id"]!, System.Globalization.CultureInfo.InvariantCulture);

    private static void Post(RouteGroupBuilder g, string pattern, Func<HttpContext, AppDbContext, CurrentUser, CancellationToken, Task<IResult>> run)
        => g.MapPost(pattern, async (HttpContext http, AppDbContext db, CurrentUser me, IAntiforgery anti, CancellationToken ct) => await anti.IsRequestValidAsync(http) ? await run(http, db, me, ct) : Results.BadRequest());

    private static IResult Answer<T>(Outcome<T> outcome, Func<T, object>? shape = null)
        => outcome.NotAllowed ? Results.NotFound() : !outcome.Ok ? Results.Json(new { ok = false, error = outcome.Error }) : Results.Json(shape is null ? new { ok = true, data = (object?)outcome.Value } : shape(outcome.Value!));

    private static string? LastLine(string? output)
        => output?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() is { } l ? l.StartsWith("ERROR: ", StringComparison.Ordinal) ? l[7..] : l : null;
}
