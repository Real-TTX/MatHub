using MatHub.Data;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Services.Access;

/// <summary>
/// The permissions of MatHub. An administrator has all of them; a user has those of their <see cref="AccessRole"/> (and those MatIdentity added), for the clients the
/// role reaches. The keys are part of the platform definition (<c>o.Permission</c>), so MatIdentity can grant them.
/// </summary>
public static class Permission
{
    public const string ClientsView = "clients-view";
    public const string ClientsManage = "clients-manage";
    public const string ClientsEnroll = "clients-enroll";
    public const string GroupsManage = "groups-manage";
    public const string ScriptsView = "scripts-view";
    public const string ScriptsEdit = "scripts-edit";
    public const string ScriptsRun = "scripts-run";
    public const string SecretsManage = "secrets-manage";
    public const string PackagesView = "packages-view";
    public const string PackagesEdit = "packages-edit";
    public const string PackagesDeploy = "packages-deploy";
    public const string JobsView = "jobs-view";
    public const string JobsManage = "jobs-manage";
    public const string RolloutView = "rollout-view";
    public const string RolloutManage = "rollout-manage";
    public const string KioskManage = "kiosk-manage";

    /// <summary>Live on a computer: its processes, services and events, commands as SYSTEM.</summary>
    public const string ClientsRemote = "clients-remote";

    /// <summary>Restart, shut down, sleep and wake up.</summary>
    public const string DevicesPower = "devices-power";

    /// <summary>The screen of a device: remote desktop, and helping the person at it.</summary>
    public const string DevicesConnect = "devices-connect";

    /// <summary>Who is signed in, and what happens to their session: message, disconnect, sign out.</summary>
    public const string DevicesSessions = "devices-sessions";

    /// <summary>Roles and features of Windows and the services they bring (IIS, shares, DNS, DHCP, remote desktop services, certificates).</summary>
    public const string DevicesRoles = "devices-roles";

    public const string DevicesDocker = "devices-docker";
    public const string DevicesHyperV = "devices-hyperv";

    /// <summary>The people and computers of the domain (Active Directory).</summary>
    public const string DevicesDirectory = "devices-directory";

    /// <summary>Work on protected devices (every domain controller is one).</summary>
    public const string DevicesProtected = "devices-protected";
    public const string PatchesView = "patches-view";
    public const string PatchesManage = "patches-manage";
    public const string ComplianceView = "compliance-view";
    public const string ComplianceManage = "compliance-manage";
    public const string LicensesView = "licenses-view";
    public const string LicensesManage = "licenses-manage";
    public const string ReportsView = "reports-view";
    public const string ReportsManage = "reports-manage";

    /// <summary>Every permission, in the order of the role page (grouped by area).</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        ClientsView, ClientsManage, ClientsEnroll, ClientsRemote, GroupsManage,
        DevicesPower, DevicesConnect, DevicesSessions, DevicesRoles, DevicesDocker, DevicesHyperV, DevicesDirectory, DevicesProtected,
        PatchesView, PatchesManage,
        ComplianceView, ComplianceManage,
        ScriptsView, ScriptsEdit, ScriptsRun, SecretsManage,
        PackagesView, PackagesEdit, PackagesDeploy,
        JobsView, JobsManage,
        RolloutView, RolloutManage,
        KioskManage,
        LicensesView, LicensesManage,
        ReportsView, ReportsManage,
    ];

    /// <summary>The area of a permission (<c>clients</c> of <c>clients-view</c>); the platform allows small letters, digits, - and _ in a key.</summary>
    public static string AreaOf(string permission) => permission[..permission.IndexOf('-')];

    /// <summary>The known permissions of a comma separated text, without duplicates.</summary>
    public static IReadOnlySet<string> Parse(string? text)
        => (text ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => All.Contains(p)).ToHashSet(StringComparer.Ordinal);

    public static string Join(IEnumerable<string> permissions) => string.Join(',', All.Where(permissions.Contains));
}

/// <summary>
/// Who acts: a person with their permissions and the clients they reach, or MatHub itself (<see cref="System"/>: the planner, the agent API). Every function of the
/// business layer takes the actor and checks it: the pages hide what a person may not do, but the business layer is where it is decided.
/// </summary>
/// <param name="GroupIds">The groups whose clients the person reaches, when <paramref name="AllClients"/> is false.</param>
public sealed record Actor(long? UserId, bool IsAdmin, IReadOnlySet<string> Permissions, bool AllClients, IReadOnlyList<long> GroupIds)
{
    /// <summary>MatHub itself: background work and the calls of the agents.</summary>
    public static Actor System { get; } = new(null, true, new HashSet<string>(), true, []) { SecondFactor = true };

    /// <summary>The person signed in with a second factor (their own, or MatIdentity's sign-in): needed for what gives a whole computer into somebody's hands.</summary>
    public bool SecondFactor { get; init; }

    /// <summary>Works on protected devices too (a domain controller always is one).</summary>
    public bool ReachesProtected => IsAdmin || Permissions.Contains(Permission.DevicesProtected);

    public bool Can(string permission) => IsAdmin || Permissions.Contains(permission);

    /// <summary>Reaches every client (an administrator, or a role for all clients).</summary>
    public bool ReachesAll => IsAdmin || AllClients;
}

/// <summary>The checks of the business layer: permissions and the clients an actor reaches.</summary>
public static class AccessRules
{
    /// <summary>The clients the actor reaches (all, or the members of the groups of their role).</summary>
    public static IQueryable<Client> Clients(AppDbContext db, Actor actor)
    {
        if (actor.ReachesAll)
        {
            return db.Clients;
        }

        var groups = actor.GroupIds.ToList();
        return db.Clients.Where(c => db.ClientGroupMembers.Any(m => m.ClientId == c.Id && groups.Contains(m.ClientGroupId)));
    }

    /// <summary>
    /// The clients the actor may change something on: a role for "all clients" does not mean the protected ones. They take the permission for them, or a role
    /// limited to a group they are in on purpose.
    /// </summary>
    public static IQueryable<Client> Workable(AppDbContext db, Actor actor)
    {
        if (actor.ReachesProtected)
        {
            return Clients(db, actor);
        }

        if (!actor.ReachesAll)
        {
            // a group a rule fills is not "on purpose": a new domain controller would join by itself
            var chosen = actor.GroupIds.ToList();
            return Clients(db, actor).Where(c => (!c.Protected && c.Kind != DeviceKind.DomainController)
                || db.ClientGroupMembers.Any(m => m.ClientId == c.Id && chosen.Contains(m.ClientGroupId) && m.ClientGroup!.Kind == GroupKind.Static));
        }

        return Clients(db, actor).Where(c => !c.Protected && c.Kind != DeviceKind.DomainController);
    }

    /// <summary>The groups the actor may choose as targets: all, or those of their role.</summary>
    public static IQueryable<ClientGroup> Groups(AppDbContext db, Actor actor)
    {
        if (actor.ReachesAll)
        {
            return db.ClientGroups;
        }

        var groups = actor.GroupIds.ToList();
        return db.ClientGroups.Where(g => groups.Contains(g.Id));
    }

    /// <summary>Whether the actor reaches the client.</summary>
    public static Task<bool> ReachesAsync(AppDbContext db, Actor actor, long clientId, CancellationToken ct = default)
        => Clients(db, actor).AnyAsync(c => c.Id == clientId, ct);

    /// <summary>The ids of those of <paramref name="clientIds"/> the actor reaches.</summary>
    public static async Task<List<long>> ReachableAsync(AppDbContext db, Actor actor, IEnumerable<long> clientIds, CancellationToken ct = default)
    {
        var ids = clientIds.Distinct().ToList();
        return await Clients(db, actor).Where(c => ids.Contains(c.Id)).Select(c => c.Id).ToListAsync(ct);
    }

    /// <summary>The permissions and the reach of a user, read from their role (the snapshot of the session keeps them for the request).</summary>
    public static async Task<(IReadOnlySet<string> Permissions, bool AllClients, IReadOnlyList<long> GroupIds)> LoadAsync(AppDbContext db, User user, CancellationToken ct = default)
    {
        var permissions = new HashSet<string>(Permission.Parse(user.IdentityPermissions), StringComparer.Ordinal);
        if (user.AccessRoleId is not { } roleId)
        {
            return (permissions, false, []);
        }

        var role = await db.AccessRoles.AsNoTracking().Where(r => r.Id == roleId)
            .Select(r => new { r.Permissions, r.AllClients, Groups = r.Groups.Select(g => g.ClientGroupId).ToList() })
            .FirstOrDefaultAsync(ct);
        if (role is null)
        {
            return (permissions, false, []);
        }

        permissions.UnionWith(Permission.Parse(role.Permissions));
        return (permissions, role.AllClients, role.Groups);
    }
}
