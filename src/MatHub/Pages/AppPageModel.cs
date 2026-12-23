using MatHub.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatHub.Pages;

/// <summary>What every page behind the sign-in needs: the person, the messages after a redirect.</summary>
public abstract class AppPageModel : PageModel
{
    protected CurrentUser Me => HttpContext.RequestServices.GetRequiredService<CurrentUser>();

    protected long UserId => Me.RequiredId;

    public DateOnly Today => Me.Today;

    /// <summary>The ids a select with several choices sends ("3, 7").</summary>
    protected static List<long> Ids(string? joined)
        => (joined ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(v => long.TryParse(v, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : 0).Where(id => id > 0).Distinct().ToList();

    /// <summary>The value of a select with several choices.</summary>
    protected static string Joined<T>(IEnumerable<T> values) => string.Join(", ", values);

    protected void Flash(string message) => TempData["Flash"] = message;

    protected void FlashError(string message) => TempData["FlashError"] = message;

    /// <summary>Back to where the person came from, only to an address of this app.</summary>
    protected IActionResult Back(string? returnUrl, string fallback)
        => !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : LocalRedirect(fallback);

    /// <summary>The address of this page with its query (the return address of the forms on it).</summary>
    public string Here => Request.Path + Request.QueryString;
}
