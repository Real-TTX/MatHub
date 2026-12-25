using MatHub.Data;
using MatHub.Localization;
using MatHub.Protocol;
using MatHub.Services.Access;
using MatHub.Services.Agent;
using MatHub.Services.Clients;
using MatHub.Services.Devices;
using MatHub.Services.Jobs;
using MatHub.Services.Rollout;
using MatHub.Services.Scripts;
using MatHub.Services.Security;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Tests;

/// <summary>What a person may do on a device, through a real PostgreSQL: permission, reach, protected devices, on and off, jobs of the device.</summary>
public sealed class DeviceWorkTests
{
    private static readonly Actor Admin = new(1, true, new HashSet<string>(), true, []) { SecondFactor = true };

    private static Actor Person(bool secondFactor, params string[] permissions) => new(2, false, new HashSet<string>(permissions) { Permission.ClientsView }, true, []) { SecondFactor = secondFactor };

    private static readonly Dictionary<string, string> Nothing = [];

    private static async Task<Client> DeviceAsync(TestDatabase t, string name, DeviceKind kind = DeviceKind.Pc, Action<Client>? more = null)
    {
        var client = new Client { Name = name, Kind = kind, Status = ClientStatus.Active, LastSeenDate = DateTime.UtcNow, SecretHash = "x", MacAddresses = "00:1A:2B:3C:4D:5E" };
        more?.Invoke(client);
        t.Db.Clients.Add(client);
        await t.Db.SaveChangesAsync();
        return client;
    }

    [DbFact]
    public async Task An_action_needs_its_permission_and_a_protected_device_more()
    {
        await using var t = await TestDatabase.CreateAsync();
        var pc = await DeviceAsync(t, "PC-1");
        var dc = await DeviceAsync(t, "DC-1", DeviceKind.DomainController);
        var form = new Dictionary<string, string> { ["name"] = "nginx" };

        Assert.True((await DeviceService.DoAsync(t.Db, Person(true), pc.Id, "docker/pull", form)).NotAllowed);
        Assert.True((await DeviceService.DoAsync(t.Db, Person(true, Permission.DevicesDocker), pc.Id, "docker/nonsense", form)).NotAllowed);
        Assert.True((await DeviceService.DoAsync(t.Db, Person(false, Permission.DevicesDocker), pc.Id, "docker/pull", form)).Ok);

        // a domain controller: the permission for protected devices, and the second factor
        var without = await DeviceService.DoAsync(t.Db, Person(true, Permission.DevicesDocker), dc.Id, "docker/pull", form);
        Assert.Equal(Text.T("Device.Error.Protected"), without.Error);
        var oneFactor = await DeviceService.DoAsync(t.Db, Person(false, Permission.DevicesDocker, Permission.DevicesProtected), dc.Id, "docker/pull", form);
        Assert.Equal(Text.T("Device.Error.SecondFactor"), oneFactor.Error);
        Assert.True((await DeviceService.DoAsync(t.Db, Person(true, Permission.DevicesDocker, Permission.DevicesProtected), dc.Id, "docker/pull", form)).Ok);

        // remote desktop asks for the second factor everywhere
        Assert.Equal(Text.T("Device.Error.SecondFactor"), (await DeviceService.DoAsync(t.Db, Person(false, Permission.DevicesRoles), pc.Id, "remote/on", Nothing)).Error);
    }

    [DbFact]
    public async Task Values_an_action_does_not_know_and_wrong_ones_go_nowhere()
    {
        await using var t = await TestDatabase.CreateAsync();
        var pc = await DeviceAsync(t, "PC-1");
        Assert.Equal(Text.T("Device.Error.StackName"), (await DeviceService.DoAsync(t.Db, Admin, pc.Id, "docker/stack-save", new Dictionary<string, string> { ["name"] = "..\\x", ["compose"] = "services: {}" })).Error);
        Assert.Equal(Text.T("Live.Error.Argument"), (await DeviceService.DoAsync(t.Db, Admin, pc.Id, "docker/stack-save", new Dictionary<string, string> { ["name"] = "web" })).Error);
        var done = await DeviceService.DoAsync(t.Db, Admin, pc.Id, "docker/stack-save", new Dictionary<string, string> { ["name"] = "web", ["compose"] = "services: {}", ["evil"] = "zzz-evil" });
        Assert.True(done.Ok, done.Error);
        var taken = Assert.Single(await JobService.TakeAsync(t.Db, pc.Id, 5));
        Assert.DoesNotContain("zzz-evil", taken.Script, StringComparison.Ordinal);
        Assert.True((await t.Db.Jobs.AsNoTracking().SingleAsync()).Kind == JobKind.Docker);
    }

    [DbFact]
    public async Task A_shutdown_is_a_job_and_waits_for_people_when_it_should()
    {
        await using var t = await TestDatabase.CreateAsync();
        var pc = await DeviceAsync(t, "PC-1", more: c =>
        {
            c.SessionCount = 1;
            c.Sessions = System.Text.Json.JsonSerializer.Serialize(new[] { new SessionInfo { Id = 1, User = @"FIRMA\anna", Console = true, State = SessionStates.Active } }, DeviceState.Json);
        });
        Assert.True((await PowerService.StopAsync(t.Db, Person(false), [pc.Id], restart: false, "now", tell: true)).NotAllowed);
        var idle = await PowerService.StopAsync(t.Db, Person(false, Permission.DevicesPower), [pc.Id], restart: false, "idle", tell: true);
        Assert.True(idle.Ok, idle.Error);
        Assert.Empty(await JobService.TakeAsync(t.Db, pc.Id, 5));

        // nobody is signed in any more
        await t.Db.Clients.ExecuteUpdateAsync(s => s.SetProperty(c => c.SessionCount, 0).SetProperty(c => c.Sessions, (string?)null));
        t.Db.ChangeTracker.Clear();
        var taken = Assert.Single(await JobService.TakeAsync(t.Db, pc.Id, 5));
        Assert.Equal(JobKinds.Script, taken.Kind);
    }

    [DbFact]
    public async Task A_device_that_is_off_needs_a_neighbour_to_wake_it()
    {
        await using var t = await TestDatabase.CreateAsync();
        var off = await DeviceAsync(t, "PC-1", more: c => c.LastSeenDate = DateTime.UtcNow.AddHours(-3));
        var woken = await PowerService.WakeAsync(t.Db, Person(false, Permission.DevicesPower), off.Id);
        Assert.Equal(Text.T("Power.Error.NoWaker", "PC-1"), woken.Error);
    }

    [DbFact]
    public async Task Sessions_are_seen_by_those_who_may()
    {
        await using var t = await TestDatabase.CreateAsync();
        await DeviceAsync(t, "RDS-1", DeviceKind.Server, c =>
        {
            c.SessionCount = 2;
            c.IsSessionHost = true;
            c.Sessions = System.Text.Json.JsonSerializer.Serialize(new[] { new SessionInfo { Id = 2, User = @"FIRMA\ben", State = SessionStates.Active }, new SessionInfo { Id = 3, User = @"FIRMA\anna", State = SessionStates.Disconnected } }, DeviceState.Json);
        });
        Assert.Null(await DeviceSessions.ListAsync(t.Db, Person(true)));
        Assert.Equal(["anna", "ben"], (await DeviceSessions.ListAsync(t.Db, Person(true, Permission.DevicesSessions)))!.Select(s => s.Name));
        Assert.Equal(2, Assert.Single(await DeviceSessions.HostsAsync(t.Db, Person(true, Permission.DevicesSessions))).Sessions);
    }

    [DbFact]
    public async Task A_command_on_a_protected_device_needs_what_a_change_needs()
    {
        await using var t = await TestDatabase.CreateAsync();
        var dc = await DeviceAsync(t, "DC-1", DeviceKind.DomainController);
        Assert.Equal(Text.T("Device.Error.Protected"), (await LiveService.AskAsync(t.Db, Person(true, Permission.ClientsRemote), dc.Id, LiveKinds.Console, "whoami")).Error);
        // looking is no change: only the agent is not there
        Assert.Equal(Text.T("Live.Error.NoAnswer"), (await LiveService.AskAsync(t.Db, Person(true, Permission.ClientsRemote), dc.Id, LiveKinds.Processes, null)).Error);
    }

    [DbFact]
    public async Task What_a_domain_controller_runs_on_is_protected_with_it()
    {
        await using var t = await TestDatabase.CreateAsync();
        var host = await DeviceAsync(t, "HV-1", DeviceKind.Server, c => c.Capabilities = "{}");
        var dc = await DeviceAsync(t, "DC-1", DeviceKind.Server);
        // a server nobody knows yet may be a domain controller
        Assert.True(DeviceState.IsProtected(dc));
        Assert.False(DeviceState.IsProtected(host));

        DeviceState.Apply(dc, new DeviceCapabilities { Kind = DeviceKinds.DomainController, VirtualHost = "hv-1" });
        await t.Db.SaveChangesAsync();
        await DeviceState.MarkHostsAsync(t.Db);
        await t.Db.Entry(host).ReloadAsync();
        Assert.True(host.HoldsProtected);
        var off = new Dictionary<string, string> { ["name"] = "DC-1", ["id"] = Guid.NewGuid().ToString() };
        Assert.Equal(Text.T("Device.Error.Protected"), (await DeviceService.DoAsync(t.Db, Person(true, Permission.DevicesHyperV), host.Id, "hyperv/off", off)).Error);

        // a question that failed takes nothing away
        DeviceState.Apply(dc, new DeviceCapabilities { VirtualHost = "hv-1" });
        Assert.Equal(DeviceKind.DomainController, dc.Kind);

        // it moved: the old host is free again
        DeviceState.Apply(dc, new DeviceCapabilities { Kind = DeviceKinds.DomainController, VirtualHost = "HV-2" });
        await t.Db.SaveChangesAsync();
        await DeviceState.MarkHostsAsync(t.Db);
        await t.Db.Entry(host).ReloadAsync();
        Assert.False(host.HoldsProtected);
    }

    [DbFact]
    public async Task No_way_around_the_protection()
    {
        await using var t = await TestDatabase.CreateAsync();
        var dc = await DeviceAsync(t, "DC-1", DeviceKind.DomainController);
        var pc = await DeviceAsync(t, "PC-1", more: c => c.MacAddresses = "00:1a:2b:3c:4d:5f");
        var technician = Person(true, Permission.ScriptsView, Permission.ScriptsEdit, Permission.ScriptsRun, Permission.ClientsManage, Permission.ClientsEnroll, Permission.RolloutManage, Permission.PatchesManage);
        var script = new Script { Name = "S", Content = "whoami" };
        var profile = new RolloutProfile { Name = "P" };
        var group = new ClientGroup { Name = "G", Kind = GroupKind.Static };
        var rule = new ComplianceRule { Kind = RuleKind.RebootPending, Script = script, IsActive = true };
        t.Db.AddRange(script, profile, group, rule);
        await t.Db.SaveChangesAsync();
        var no = Text.T("Device.Error.Protected");

        // the test of the script editor
        Assert.Equal(no, (await ScriptTester.StartAsync(t.Db, technician, script.Id, new ScriptTest(dc.Id, false, "evil", null))).Error);
        Assert.True((await ScriptTester.StartAsync(t.Db, technician, script.Id, new ScriptTest(pc.Id, false, "fine", null))).Ok);
        Assert.Equal([pc.Id], (await ClientService.ChoicesAsync(t.Db, technician)).Select(c => c.Id));

        // its groups, its entry, its status, its disk
        Assert.Equal(no, (await ClientService.SaveAsync(t.Db, technician, dc.Id, new ClientForm(null, null, [group.Id]))).Error);
        Assert.Equal(no, (await ClientService.DeleteAsync(t.Db, technician, dc.Id)).Error);
        Assert.Equal(no, (await ClientService.SetStatusAsync(t.Db, technician, dc.Id, ClientStatus.Disabled)).Error);
        dc.MacAddresses = "00:1a:2b:3c:4d:5e";
        await t.Db.SaveChangesAsync();
        Assert.Equal(no, (await RolloutService.SaveTaskAsync(t.Db, technician, null, new TaskForm("00:1a:2b:3c:4d:5e", "DC-1", profile.Id))).Error);
        Assert.True((await RolloutService.SaveTaskAsync(t.Db, technician, null, new TaskForm("00:1a:2b:3c:4d:5f", "PC-1", profile.Id))).Ok);

        // a repair is arranged once and runs by itself: not there, whoever arranged it
        t.Db.Findings.AddRange(new Finding { ClientId = dc.Id, ComplianceRuleId = rule.Id }, new Finding { ClientId = pc.Id, ComplianceRuleId = rule.Id });
        await t.Db.SaveChangesAsync();
        Assert.Equal(1, await ComplianceService.RepairAsync(t.Db));
        Assert.DoesNotContain(await t.Db.JobRuns.AsNoTracking().ToListAsync(), r => r.ClientId == dc.Id);

        // the updates of a protected device at once: with the second factor only
        Assert.Equal(Text.T("Device.Error.SecondFactor"), (await PatchService.InstallNowAsync(t.Db, Person(false, Permission.PatchesManage, Permission.DevicesProtected), [dc.Id], null)).Error);
    }

    [DbFact]
    public async Task Run_again_keeps_the_window_and_the_second_factor()
    {
        await using var t = await TestDatabase.CreateAsync();
        var pc = await DeviceAsync(t, "PC-1");
        var work = new JobRequest(JobKind.Docker, null, null, null, [pc.Id], []) { Work = new DeviceWork("Docker", "x", 60, SecondFactor: true), Start = JobStart.Window };
        var job = (await JobService.CreateAsync(t.Db, Admin, work)).Value!;
        await t.Db.JobRuns.ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, RunStatus.Cancelled));
        Assert.Equal(Text.T("Device.Error.SecondFactor"), (await JobService.RetryAsync(t.Db, Person(false, Permission.DevicesDocker), job.Id)).Error);
        Assert.Equal(JobStart.Window, (await JobService.RetryAsync(t.Db, Person(true, Permission.DevicesDocker), job.Id)).Value!.Start);
    }

    [DbFact]
    public async Task A_tunnel_lasts_as_long_as_the_right_to_connect()
    {
        await using var t = await TestDatabase.CreateAsync();
        var pc = await DeviceAsync(t, "PC-1");
        var role = new AccessRole { Name = "Help", Permissions = Permission.Join([Permission.ClientsView, Permission.DevicesConnect]), AllClients = true };
        t.Db.Add(role);
        await t.Db.SaveChangesAsync();
        var user = new User { Email = "h@example.com", DisplayName = "H", PasswordHash = "x", Role = UserRole.User, IsActive = true, AccessRoleId = role.Id };
        t.Db.Users.Add(user);
        await t.Db.SaveChangesAsync();
        Assert.True(await TunnelRelay.StillAllowedAsync(t.Db, user.Id, pc.Id));

        pc.Protected = true;
        await t.Db.SaveChangesAsync();
        Assert.False(await TunnelRelay.StillAllowedAsync(t.Db, user.Id, pc.Id));

        pc.Protected = false;
        role.Permissions = Permission.ClientsView;
        await t.Db.SaveChangesAsync();
        Assert.False(await TunnelRelay.StillAllowedAsync(t.Db, user.Id, pc.Id));
        Assert.False(await TunnelRelay.StillAllowedAsync(t.Db, null, pc.Id));
    }

    [Fact]
    public void A_job_says_its_reasons_in_words()
    {
        var script = DeviceScripts.Job("docker.do", new { });
        Assert.Contains("'mathub:stack-foreign' = '" + Text.T("Device.Reason.stack-foreign").Replace("'", "''", StringComparison.Ordinal), script, StringComparison.Ordinal);
    }
}
