using MatHub.Localization;
using MatHub.Controls;
using MatHub.Data;
using MatHub.Services;
using Microsoft.AspNetCore.Mvc;
using MatHub.Services.Accounts;

namespace MatHub.Pages.Admin.Users;

/// <summary>An account: name, address, role, locked or not, a new password. The last active administrator cannot lose the role, be locked or be deleted.</summary>
public sealed class EditModel(
    AppDbContext db, AccountService accounts, PasswordService passwords, SessionService sessions, MatHub.Services.Auth.AccountDataService accountData, TwoFactorService twoFactor) : AppPageModel
{
    [BindProperty(SupportsGet = true)] public long? Id { get; set; }

    [BindProperty] public string DisplayName { get; set; } = string.Empty;

    [BindProperty] public string Email { get; set; } = string.Empty;

    [BindProperty] public UserRole Role { get; set; } = UserRole.User;

    [BindProperty] public bool IsActive { get; set; } = true;

    [BindProperty] public string Password { get; set; } = string.Empty;

    /// <summary>The role of a user (the permissions and the clients); an administrator may do everything.</summary>
    [BindProperty] public long? AccessRoleId { get; set; }

    /// <summary>The permissions MatIdentity added at the last sign-in (shown, not changed here).</summary>
    public IReadOnlyList<string> IdentityPermissions { get; private set; } = [];

    public List<Choice> AccessRoles { get; private set; } = [];

    /// <summary>The account has a second factor.</summary>
    public bool TwoFactorOn { get; private set; }

    public bool IsNew => Id is null;

    public bool IsSelf => Id == UserId;

    public List<Choice> Roles { get; } = [new("User", Text.T("Common.Role.User")), new("Admin", Text.T("Common.Role.Admin"))];

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadChoicesAsync();
        if (Id is { } id)
        {
            if (await UserAdmin.GetAsync(db, UserId, id, HttpContext.RequestAborted) is not { } user)
            {
                return NotFound();
            }

            DisplayName = user.DisplayName;
            Email = user.Email;
            Role = user.Role;
            IsActive = user.IsActive;
            AccessRoleId = user.AccessRoleId;
            TwoFactorOn = user.TwoFactor;
            IdentityPermissions = MatHub.Services.Access.Permission.Parse(user.IdentityPermissions).ToList();
        }

        return Page();
    }

    private async Task LoadChoicesAsync()
    {
        AccessRoles = [new(string.Empty, Text.T("Users.NoRole")), .. (await MatHub.Services.Access.RoleService.ChoicesAsync(db, HttpContext.RequestAborted)).Select(r => new Choice(r.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), r.Name))];
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadChoicesAsync();
        var input = new UserInput(DisplayName, Email, Role, IsActive, Password, AccessRoleId);
        if (Id is not { } id)
        {
            var (created, errors) = await UserAdmin.CreateAsync(db, accounts, UserId, input, Me.TimeZone, Languages.Current, HttpContext.RequestAborted);
            if (created is null)
            {
                errors.ForEach(e => ModelState.AddModelError(e.Field, e.Message));
                return Page();
            }

            Flash(Text.T("Users.Created", created.Email));
            return LocalRedirect("/Admin/Users");
        }

        var saved = await UserAdmin.UpdateAsync(db, passwords, UserId, id, input, HttpContext.RequestAborted);
        if (!saved.Found || saved.Denied)
        {
            return NotFound();
        }

        if (saved.Errors.Count > 0)
        {
            saved.Errors.ForEach(e => ModelState.AddModelError(e.Field, e.Message));
            return Page();
        }

        if (saved.EndSessions)
        {
            await sessions.RevokeAllAsync(id, IsSelf ? SessionService.CurrentSessionId(HttpContext) : null);
        }

        SessionService.Invalidate();
        Flash(Text.T("Common.Saved"));
        return LocalRedirect("/Admin/Users");
    }

    /// <summary>For somebody who lost the phone: the next sign-in asks for the password only.</summary>
    public async Task<IActionResult> OnPostTwoFactorOffAsync()
    {
        if (!await twoFactor.DisableAsync(Me.Actor, Id ?? 0, null, HttpContext.RequestAborted))
        {
            return NotFound();
        }

        Flash(Text.T("TwoFactor.IsOff"));
        return LocalRedirect($"/Admin/Users/Edit?id={Id}");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        switch (await UserAdmin.DeleteAsync(db, sessions, accountData, UserId, Id ?? 0, HttpContext.RequestAborted))
        {
            case UserDeleted.Done:
                Flash(Text.T("Users.Deleted", DisplayName));
                return LocalRedirect("/Admin/Users");
            case UserDeleted.CannotDelete:
                FlashError(Text.T("Users.CannotDelete"));
                return LocalRedirect($"/Admin/Users/Edit?id={Id}");
            default:
                return NotFound();
        }
    }
}
