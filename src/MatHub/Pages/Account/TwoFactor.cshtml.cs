using MatHub.Localization;
using MatHub.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatHub.Pages.Account;

/// <summary>
/// The second factor of the person: set up (a QR code, a first code), the recovery codes (shown once, in the answer of the request that made them), switch off with a
/// code. An account that signs in through MatIdentity has its second factor there.
/// </summary>
[EnableRateLimiting("signin")]
public sealed class TwoFactorModel(TwoFactorService twoFactor) : AppPageModel
{
    [BindProperty] public string Code { get; set; } = string.Empty;

    /// <summary>The secret of the set-up, sealed: it is in the database only when a first code was right.</summary>
    [BindProperty] public string Ticket { get; set; } = string.Empty;

    public string Secret { get; private set; } = string.Empty;

    public string Picture { get; private set; } = string.Empty;

    public bool On { get; private set; }

    public bool Local { get; private set; }

    public int CodesLeft { get; private set; }

    public IReadOnlyList<string>? Codes { get; private set; }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostOnAsync()
    {
        var (on, _, local) = await twoFactor.StateAsync(UserId, HttpContext.RequestAborted);
        if (on || !local)
        {
            return LocalRedirect("/Account/TwoFactor");
        }

        if (twoFactor.Unseal(Ticket) is not { } secret)
        {
            FlashError(Text.T("TwoFactor.Expired"));
            return LocalRedirect("/Account/TwoFactor");
        }

        Codes = await twoFactor.EnableAsync(Me.Actor, secret, Code, SessionService.CurrentSessionId(HttpContext), HttpContext.RequestAborted);
        if (Codes is null)
        {
            ModelState.AddModelError(nameof(Code), Text.T("TwoFactor.Wrong"));
            await LoadAsync(secret);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostOffAsync()
    {
        if (await twoFactor.DisableAsync(Me.Actor, UserId, Code, HttpContext.RequestAborted))
        {
            Flash(Text.T("TwoFactor.IsOff"));
            return LocalRedirect("/Account/TwoFactor");
        }

        ModelState.AddModelError(nameof(Code), Text.T("TwoFactor.Wrong"));
        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync(string? secret = null)
    {
        Response.Headers.CacheControl = "no-store";
        (On, CodesLeft, Local) = await twoFactor.StateAsync(UserId, HttpContext.RequestAborted);
        if (On || !Local)
        {
            return;
        }

        Secret = secret ?? TwoFactorService.NewSecret();
        Ticket = twoFactor.Seal(Secret);
        Picture = TwoFactorService.Picture(Secret, Me.Snapshot!.Email);
    }
}
