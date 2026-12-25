using MatHub.Controls;
using MatHub.Data;
using MatHub.Localization;
using MatHub.Services;
using MatHub.Services.Devices;
using Microsoft.AspNetCore.Mvc;

namespace MatHub.Pages.Clients;

/// <summary>
/// The form of an action on a device: <c>/clients/{id}/do/{section}/{verb}</c>. Which fields it has stands in <see cref="DeviceForms"/>, what it does in
/// <see cref="DeviceActions"/>. A page of its own; a link with <c>data-modal</c> shows it in a dialog.
/// </summary>
[RequestSizeLimit(4 * 1024 * 1024)]
public sealed class ActModel(AppDbContext db) : ClientPageModel(db)
{
    [BindProperty(SupportsGet = true, Name = "section")] public string AreaKey { get; set; } = string.Empty;

    [BindProperty(SupportsGet = true)] public string Verb { get; set; } = string.Empty;

    public string Key => $"{AreaKey}/{Verb}";

    public string TextKey => $"Device.Form.{AreaKey}.{Verb}";

    public DeviceForm Form { get; private set; } = null!;

    public DeviceAction Action { get; private set; } = null!;

    public IReadOnlyDictionary<string, string> Values { get; private set; } = new Dictionary<string, string>();

    public IReadOnlyDictionary<string, IReadOnlyList<Choice>> Options { get; private set; } = new Dictionary<string, IReadOnlyList<Choice>>();

    /// <summary>A stack that is there already keeps its name.</summary>
    public bool Editing { get; private set; }

    public string BackUrl => $"/clients/{Id}/{AreaKey}";

    /// <summary>What stands beside the title: the thing the address brought along.</summary>
    public string? About => (Form.Fixed ?? []).Where(k => k is not ("id" or "version")).Select(k => Values.GetValueOrDefault(k)).FirstOrDefault(v => !string.IsNullOrEmpty(v));

    public async Task<IActionResult> OnGetAsync() => await PrepareAsync(Request.Query.ToDictionary(q => q.Key, q => q.Value.ToString(), StringComparer.Ordinal)) ? Page() : NotFound();

    public async Task<IActionResult> OnPostAsync()
    {
        var sent = Request.Form.Where(f => !f.Key.StartsWith("__", StringComparison.Ordinal)).ToDictionary(f => f.Key, f => f.Value.ToString().Trim(), StringComparer.Ordinal);
        foreach (var file in Request.Form.Files)
        {
            using var memory = new MemoryStream();
            await file.CopyToAsync(memory, HttpContext.RequestAborted);
            sent[file.Name] = Convert.ToBase64String(memory.ToArray());
            if (string.IsNullOrEmpty(sent.GetValueOrDefault("name")))
            {
                sent["name"] = Path.GetFileNameWithoutExtension(file.FileName);
            }
        }

        if (!await PrepareAsync(sent))
        {
            return NotFound();
        }

        foreach (var field in Form.Fields.Where(f => Action.Required.Contains(f.Name) && string.IsNullOrEmpty(sent.GetValueOrDefault(f.Name))))
        {
            ModelState.AddModelError(field.Name, Text.T("Common.Validation.Required"));
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        // asked before the job: what was typed is still there when the name is taken or somebody saved in between
        if (Key == "docker/stack-save")
        {
            var free = await DeviceService.ReadAsync<object>(Db, Me.Actor, Id, Action.Permission, "docker.before", new { name = sent["name"], version = sent.GetValueOrDefault("version") }, 30, HttpContext.RequestAborted);
            if (!free.Ok)
            {
                ModelState.AddModelError(Editing ? string.Empty : "name", free.Error ?? Text.T("Live.Error.NoAnswer"));
                return Page();
            }
        }

        var done = await DeviceService.DoAsync(Db, Me.Actor, Id, Key, sent, HttpContext.RequestAborted);
        if (done.NotAllowed)
        {
            return NotFound();
        }

        if (!done.Ok)
        {
            ModelState.AddModelError(string.Empty, done.Error!);
            return Page();
        }

        Flash(done.Value!.JobId is null ? done.Value.Message : Text.T("Device.JobStarted", done.Value.Message));
        // back to where the thing stands now: the zone, the scope
        var keep = new[] { "zone", "scope" }.Where(k => !string.IsNullOrEmpty(sent.GetValueOrDefault(k))).Select(k => $"{k}={Uri.EscapeDataString(sent[k])}")
            .Concat(done.Value.JobId is { } job ? [$"job={job}"] : []).ToList();
        return LocalRedirect(BackUrl + (keep.Count == 0 ? string.Empty : "?" + string.Join('&', keep)));
    }

    private async Task<bool> PrepareAsync(Dictionary<string, string> values)
    {
        if (!DeviceForms.All.TryGetValue(Key, out var form) || !DeviceActions.All.TryGetValue(Key, out var action) || !Me.Can(action.Permission) || !await LoadClientAsync() || Client.Status != ClientStatus.Active)
        {
            return false;
        }

        (Form, Action, Values) = (form, action, values);
        Editing = Key == "docker/stack-save" && (Request.Query.ContainsKey("name") || !string.IsNullOrEmpty(values.GetValueOrDefault("version")));
        if (form.Load is not null)
        {
            var post = HttpMethods.IsPost(Request.Method);
            var loaded = post && Key == "docker/stack-save" ? new DeviceFormData() : await form.Load(Db, Me.Actor, Id, values, HttpContext.RequestAborted);
            Options = loaded.Options ?? Options;
            if (loaded.Values is { } known && !post)
            {
                Values = known.Concat(values.Where(v => !known.ContainsKey(v.Key))).ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);
            }

            if (loaded.Error is { } error && !post)
            {
                ModelState.AddModelError(string.Empty, error);
            }
        }

        return true;
    }
}
