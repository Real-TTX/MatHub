using System.IO.Compression;
using System.Text;
using MatHub.Data;
using MatHub.Protocol;
using MatHub.Services;
using MatHub.Services.Access;
using MatHub.Services.Clients;
using MatHub.Services.Jobs;
using MatHub.Services.Licenses;
using MatHub.Services.Reports;
using MatHub.Services.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace MatHub.Tests;

/// <summary>Compliance, maintenance windows, rings, the second factor, reports, licences: the rules on their own, then the way through a real PostgreSQL.</summary>
public sealed class EnterpriseTests
{
    private static readonly Actor Admin = new(1, true, new HashSet<string>(), true, []);

    private static readonly DateTime Now = new(2026, 12, 23, 20, 0, 0, DateTimeKind.Utc);

    private static ComplianceFacts Facts(
        SecurityInfo? security = null, bool? secureBoot = null, long? total = null, long? free = null, DateTime? reboot = null, DateTime? patch = null, bool patchesKnown = true, string? build = null,
        DateTime? seen = null, (string, string?)[]? software = null, bool inventory = true, PhysicalDiskInfo[]? disks = null)
        => new(security, secureBoot, total, free, reboot, patch, patchesKnown, build, seen, software ?? [], inventory, disks);

    // ---- compliance ------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(RuleKind.Antivirus, "")]
    [InlineData(RuleKind.SignatureAge, "3")]
    [InlineData(RuleKind.Firewall, "")]
    [InlineData(RuleKind.BitLocker, "")]
    [InlineData(RuleKind.SecureBoot, "")]
    [InlineData(RuleKind.Tpm, "")]
    [InlineData(RuleKind.FreeDisk, "10")]
    [InlineData(RuleKind.SecurityPatches, "14")]
    [InlineData(RuleKind.OsBuild, "26100")]
    [InlineData(RuleKind.LastSeen, "30")]
    [InlineData(RuleKind.SoftwareForbidden, "TeamViewer")]
    [InlineData(RuleKind.SoftwareRequired, "7-Zip")]
    [InlineData(RuleKind.DiskHealth, "")]
    [InlineData(RuleKind.LocalAdmins, "2")]
    [InlineData(RuleKind.SmbV1, "")]
    public void What_the_agent_did_not_report_is_no_violation(RuleKind kind, string value)
        => Assert.Null(ComplianceService.Check(kind, value, Facts(patchesKnown: false, inventory: false), Now).Ok);

    [Fact]
    public void A_rule_finds_what_is_wrong_and_says_it()
    {
        Assert.Equal((false, "Public"), ComplianceService.Check(RuleKind.Firewall, "", Facts(new SecurityInfo { FirewallDomain = true, FirewallPrivate = true, FirewallPublic = false }), Now));
        Assert.True(ComplianceService.Check(RuleKind.Firewall, "", Facts(new SecurityInfo { FirewallDomain = true }), Now).Ok);
        Assert.Equal((false, "4 d"), ComplianceService.Check(RuleKind.SignatureAge, "3", Facts(new SecurityInfo { SignatureDate = Now.AddDays(-4.5) }), Now));
        Assert.Equal((false, "9 %"), ComplianceService.Check(RuleKind.FreeDisk, "10", Facts(total: 1000, free: 99), Now));
        Assert.True(ComplianceService.Check(RuleKind.FreeDisk, "10", Facts(total: 1000, free: 100), Now).Ok);
        Assert.Equal((false, "20 d"), ComplianceService.Check(RuleKind.SecurityPatches, "14", Facts(patch: Now.AddDays(-20)), Now));
        Assert.True(ComplianceService.Check(RuleKind.SecurityPatches, "14", Facts(), Now).Ok);
        Assert.Equal((false, "22631"), ComplianceService.Check(RuleKind.OsBuild, "26100", Facts(build: "22631"), Now));
        Assert.Equal((false, "TeamViewer 15.2"), ComplianceService.Check(RuleKind.SoftwareForbidden, "TeamViewer", Facts(software: [("TeamViewer", "15.2")]), Now));
        Assert.False(ComplianceService.Check(RuleKind.SoftwareRequired, "7-Zip", Facts(), Now).Ok);
        Assert.Equal((false, "Disk 1: Warning"), ComplianceService.Check(RuleKind.DiskHealth, "", Facts(disks: [new("Disk 0", "SSD", 1, "Healthy", null), new("Disk 1", "HDD", 1, "Warning", null)]), Now));
        Assert.Equal((false, "a, b, c"), ComplianceService.Check(RuleKind.LocalAdmins, "2", Facts(new SecurityInfo { LocalAdmins = ["a", "b", "c"] }), Now));
        Assert.False(ComplianceService.Check(RuleKind.Tpm, "", Facts(new SecurityInfo { TpmVersion = "1.2" }), Now).Ok);
        Assert.False(ComplianceService.Check(RuleKind.SmbV1, "", Facts(new SecurityInfo { SmbV1 = true }), Now).Ok);
    }

    // ---- maintenance windows ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_window_goes_past_midnight_in_its_own_time_zone()
    {
        // Wednesday 22:00 to Thursday 04:00 in Berlin (UTC+1 in December)
        var w = new MaintenanceWindow { Days = 1 << (int)DayOfWeek.Wednesday, StartMinute = 22 * 60, DurationMinutes = 360, TimeZone = "Europe/Berlin" };
        Assert.False(MaintenanceWindows.IsOpen(w, new DateTime(2026, 12, 23, 20, 59, 0, DateTimeKind.Utc)));
        Assert.True(MaintenanceWindows.IsOpen(w, new DateTime(2026, 12, 23, 21, 0, 0, DateTimeKind.Utc)));
        Assert.True(MaintenanceWindows.IsOpen(w, new DateTime(2026, 12, 24, 2, 59, 0, DateTimeKind.Utc)));
        Assert.False(MaintenanceWindows.IsOpen(w, new DateTime(2026, 12, 24, 3, 0, 0, DateTimeKind.Utc)));
        Assert.False(MaintenanceWindows.IsOpen(w, new DateTime(2026, 12, 24, 22, 0, 0, DateTimeKind.Utc)));
    }

    // ---- rings -----------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_ring_lets_through_its_classes_after_its_days_and_what_was_approved_but_never_what_was_declined()
    {
        var ring = new PatchRing { AutoClasses = PatchClasses.Security, DelayDays = 3 };
        Patch Of(string kind, int days, PatchApproval approval = PatchApproval.Open) => new() { Class = kind, CreateDate = Now.AddDays(-days), Approval = approval };
        Assert.True(PatchService.Allows(ring, Of(PatchClasses.Security, 4), Now));
        Assert.False(PatchService.Allows(ring, Of(PatchClasses.Security, 1), Now));
        Assert.False(PatchService.Allows(ring, Of(PatchClasses.Driver, 40), Now));
        Assert.True(PatchService.Allows(ring, Of(PatchClasses.Driver, 40, PatchApproval.Approved), Now));
        Assert.False(PatchService.Allows(ring, Of(PatchClasses.Security, 40, PatchApproval.Declined), Now));
    }

    // ---- the second factor -----------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_codes_are_those_of_the_standard()
    {
        // RFC 6238, appendix B (SHA-1), the last six digits of its eight
        const string Secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        Assert.Equal("287082", TwoFactorService.Code(Secret, 59 / 30));
        Assert.Equal("081804", TwoFactorService.Code(Secret, 1111111109 / 30));
        Assert.Equal("005924", TwoFactorService.Code(Secret, 1234567890 / 30));
        Assert.Equal("279037", TwoFactorService.Code(Secret, 2000000000 / 30));
    }

    [Fact]
    public void A_code_is_good_once_and_only_around_its_time()
    {
        var secret = TwoFactorService.NewSecret();
        var step = TwoFactorService.StepOf(Now);
        Assert.Equal(step, TwoFactorService.Verify(secret, TwoFactorService.Code(secret, step), 0, Now));
        Assert.NotNull(TwoFactorService.Verify(secret, TwoFactorService.Code(secret, step - 1), 0, Now));
        Assert.Null(TwoFactorService.Verify(secret, TwoFactorService.Code(secret, step), step, Now));
        Assert.Null(TwoFactorService.Verify(secret, TwoFactorService.Code(secret, step - 10), 0, Now));
        Assert.Null(TwoFactorService.Verify(secret, "", 0, Now));
    }

    // ---- reports ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Conditions_compare_numbers_days_and_versions()
    {
        Assert.True(ReportService.Fulfils(9.0, ReportOperator.Less, "10"));
        Assert.True(ReportService.Fulfils(100, ReportOperator.Greater, "20"));
        Assert.True(ReportService.Fulfils("10.0.2", ReportOperator.Greater, "9.8"));
        Assert.True(ReportService.Fulfils(new DateOnly(2026, 1, 1), ReportOperator.Less, "1.2.2026"));
        Assert.True(ReportService.Fulfils(DateTime.UtcNow.AddDays(-40), ReportOperator.Less, "-30"));
        Assert.False(ReportService.Fulfils(null, ReportOperator.Less, "10"));
        Assert.True(ReportService.Fulfils(null, ReportOperator.Empty, ""));
        Assert.True(ReportService.Fulfils("Mozilla Firefox", ReportOperator.Contains, "firefox"));
    }

    [Fact]
    public void A_schedule_is_due_at_six_in_the_morning()
    {
        var wednesday = new DateTime(2026, 12, 23, 5, 59, 0);
        Assert.Equal(new DateTime(2026, 12, 22, 6, 0, 0), ReportService.LastDue(ReportSchedule.Daily, wednesday));
        Assert.Equal(new DateTime(2026, 12, 23, 6, 0, 0), ReportService.LastDue(ReportSchedule.Daily, wednesday.AddMinutes(1)));
        Assert.Equal(new DateTime(2026, 12, 21, 6, 0, 0), ReportService.LastDue(ReportSchedule.Weekly, wednesday));
        Assert.Equal(new DateTime(2026, 12, 1, 6, 0, 0), ReportService.LastDue(ReportSchedule.Monthly, wednesday));
    }

    [Theory]
    [InlineData("=cmd|'/c calc'!A1", "'=cmd|'/c calc'!A1")]
    [InlineData("-5", "-5")]
    [InlineData("a;b", "\"a;b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    public void A_cell_cannot_become_a_formula(string text, string cell) => Assert.Equal(cell, TableFile.Cell(text));

    [Fact]
    public void The_excel_file_opens_as_a_workbook()
    {
        var bytes = TableFile.Excel("A/B: [Test] with a name that is far too long", ["Name", "Day", "Number"], [["Müller & <Söhne>", Now, 4.5], [null, new DateOnly(2026, 1, 2), 7]], d => d, c => c?.ToString() ?? "");
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Contains(zip.Entries, e => e.FullName == "[Content_Types].xml");
        foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.Ordinal) || e.FullName.EndsWith(".rels", StringComparison.Ordinal)))
        {
            using var stream = entry.Open();
            System.Xml.Linq.XDocument.Load(stream);
        }

        using var book = new StreamReader(zip.GetEntry("xl/workbook.xml")!.Open(), Encoding.UTF8);
        var name = System.Text.RegularExpressions.Regex.Match(book.ReadToEnd(), "<sheet name=\"([^\"]*)\"").Groups[1].Value;
        Assert.InRange(name.Length, 1, 31);
        Assert.DoesNotContain(name, c => "[]:*?/\\".Contains(c));
    }

    // ---- small things ----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_columns_of_the_list_are_known_ones()
    {
        Assert.Equal(["user", "os"], ClientColumns.Parse(["user,os", "user", "evil"]));
        Assert.Equal(ClientColumns.Default, ClientColumns.Parse([null, "nothing"]));
    }

    [Fact]
    public void The_remote_address_is_filled_in_as_part_of_an_address()
        => Assert.Equal("https://desk.example.com/?n=PC%201&i=10.0.0.5&s=", ClientPreview.RemoteLink("https://desk.example.com/?n={name}&i={ip}&s={serial}", new Client { Name = "PC 1", IpAddresses = "10.0.0.5, fe80::1" }));

    // ---- through the database --------------------------------------------------------------------------------------------------------

    private static async Task<Client> ClientAsync(TestDatabase t, string name)
    {
        var client = new Client { Name = name, Token = Guid.NewGuid(), SecretHash = "x", Status = ClientStatus.Active, LastSeenDate = DateTime.UtcNow };
        t.Db.Clients.Add(client);
        await t.Db.SaveChangesAsync();
        return client;
    }

    private static PatchReport Report(params PatchInfo[] missing) => new() { Succeeded = true, Missing = missing };

    /// <summary>The id of an update is a GUID, like that of Windows; the tests number them.</summary>
    private static string Guid1(string id) => $"0000000{id}-aaaa-4aaa-8aaa-000000000000";

    private static PatchInfo Info(string id, string kind) => new() { UpdateId = Guid1(id), Title = "Update " + id, Kb = "KB" + id, Class = kind, Severity = kind == PatchClasses.Security ? "critical" : null };

    [Fact]
    public void An_approval_waits_for_the_ring_but_never_makes_an_update_later()
    {
        var now = DateTime.UtcNow;
        var ring = new PatchRing { AutoClasses = PatchClasses.Security, DelayDays = 3 };
        Patch Of(string kind, PatchApproval approval, int seen, int? decided) => new() { Class = kind, Approval = approval, CreateDate = now.AddDays(-seen), DecidedDate = decided is { } d ? now.AddDays(-d) : null };

        Assert.False(PatchService.Allows(ring, Of(PatchClasses.Security, PatchApproval.Open, 2, null), now));
        Assert.True(PatchService.Allows(ring, Of(PatchClasses.Security, PatchApproval.Open, 4, null), now));
        Assert.True(PatchService.Allows(ring, Of(PatchClasses.Security, PatchApproval.Approved, 4, 0), now));
        Assert.False(PatchService.Allows(ring, Of(PatchClasses.Driver, PatchApproval.Open, 40, null), now));
        Assert.False(PatchService.Allows(ring, Of(PatchClasses.Driver, PatchApproval.Approved, 40, 1), now));
        Assert.True(PatchService.Allows(ring, Of(PatchClasses.Driver, PatchApproval.Approved, 40, 4), now));
        Assert.False(PatchService.Allows(ring, Of(PatchClasses.Security, PatchApproval.Declined, 40, 40), now));
    }

    [DbFact]
    public async Task An_update_goes_from_the_report_over_the_ring_to_a_job()
    {
        await using var t = await TestDatabase.CreateAsync();
        var client = await ClientAsync(t, "PC-1");
        await PatchService.ApplyAsync(t.Db, client, Report(Info("1", PatchClasses.Security), Info("2", PatchClasses.Driver), Info("3", PatchClasses.Security)));
        t.Db.ChangeTracker.Clear();
        client = await t.Db.Clients.SingleAsync();
        Assert.Equal((3, 2), (client.PatchesMissing, client.PatchesSecurity));

        // nothing happens without a ring, and a ring that waits three days does nothing on the first
        Assert.Equal(0, await PatchService.PlanAsync(t.Db));
        Assert.True((await PatchService.AddUsualRingAsync(t.Db, Admin)).Ok);
        Assert.Equal(0, await PatchService.PlanAsync(t.Db));

        // the first one is declined, the driver approved; days pass: what is left goes out in one job, and only once
        var patches = await t.Db.Patches.AsNoTracking().ToDictionaryAsync(p => p.UpdateId, p => p.Id);
        Assert.Equal(1, (await PatchService.DecideAsync(t.Db, Admin, [patches[Guid1("1")]], PatchApproval.Declined)).Value);
        Assert.Equal(1, (await PatchService.DecideAsync(t.Db, Admin, [patches[Guid1("2")]], PatchApproval.Approved)).Value);
        await t.Db.Patches.ExecuteUpdateAsync(s => s.SetProperty(p => p.CreateDate, DateTime.UtcNow.AddDays(-5)));
        await t.Db.Patches.Where(p => p.DecidedDate != null).ExecuteUpdateAsync(s => s.SetProperty(p => p.DecidedDate, DateTime.UtcNow.AddDays(-4)));
        t.Db.ChangeTracker.Clear();
        Assert.True(await PatchService.PlanAsync(t.Db) > 0);
        Assert.Equal(0, await PatchService.PlanAsync(t.Db));
        var job = Assert.Single(await JobService.TakeAsync(t.Db, client.Id, 5));
        Assert.Equal(JobKinds.PatchInstall, job.Kind);
        Assert.Equal([Guid1("2"), Guid1("3")], job.Arguments!.Split(',').Order());

        // the next report: one is in the history of Windows, the driver is gone without a trace (withdrawn, replaced)
        await JobService.CompleteAsync(t.Db, client.Id, job.RunId, new RunResult { Succeeded = true, ExitCode = 0 });
        t.Db.ChangeTracker.Clear();
        await PatchService.ApplyAsync(t.Db, await t.Db.Clients.SingleAsync(), Report(Info("1", PatchClasses.Security)) with { History = [new PatchHistory(Guid1("3"), "Update 3", "KB3", DateTime.UtcNow, true, null)] });
        t.Db.ChangeTracker.Clear();
        Assert.Equal(PatchState.Installed, (await t.Db.ClientPatches.Include(x => x.Patch).SingleAsync(x => x.Patch!.UpdateId == Guid1("3"))).State);
        Assert.Equal(2, await t.Db.ClientPatches.CountAsync());

        // a scan that failed changes nothing
        await PatchService.ApplyAsync(t.Db, await t.Db.Clients.SingleAsync(), new PatchReport { Succeeded = false, Error = "0x8024402C" });
        t.Db.ChangeTracker.Clear();
        Assert.Equal(1, await t.Db.ClientPatches.CountAsync(x => x.State != PatchState.Installed));
    }

    [DbFact]
    public async Task A_window_holds_back_the_work_of_MatHub_but_not_that_of_a_person()
    {
        await using var t = await TestDatabase.CreateAsync();
        var client = await ClientAsync(t, "PC-1");
        await t.Db.Clients.ExecuteUpdateAsync(s => s.SetProperty(c => c.CreateDate, DateTime.UtcNow.AddDays(-9)));
        await PatchService.ApplyAsync(t.Db, client, Report(Info("1", PatchClasses.Security)));

        // a window on the day after tomorrow: closed now
        var day = 1 << (int)DateTime.UtcNow.AddDays(2).DayOfWeek;
        Assert.True((await MaintenanceWindows.SaveAsync(t.Db, Admin, null, new WindowForm("Night", [], day, 60, 60, "UTC", true))).Ok);
        Assert.True(await MaintenanceWindows.ClosedAsync(t.Db, client.Id, DateTime.UtcNow));

        await PatchService.AddUsualRingAsync(t.Db, Admin);
        await t.Db.Patches.ExecuteUpdateAsync(s => s.SetProperty(p => p.CreateDate, DateTime.UtcNow.AddDays(-5)));
        t.Db.ChangeTracker.Clear();
        await PatchService.PlanAsync(t.Db);
        Assert.Empty(await JobService.TakeAsync(t.Db, client.Id, 5));
        Assert.True((await JobService.CreateAsync(t.Db, Admin, new JobRequest(JobKind.Inventory, null, null, null, [client.Id], []))).Ok);
        Assert.Equal(JobKinds.Inventory, Assert.Single(await JobService.TakeAsync(t.Db, client.Id, 5)).Kind);
    }

    private static string Disk(int free) => $$"""{"disks":[{"name":"D:","totalBytes":1000,"freeBytes":1},{"name":"C:","totalBytes":1000,"freeBytes":{{free}}}]}""";

    [DbFact]
    public async Task A_finding_appears_keeps_its_date_and_goes()
    {
        await using var t = await TestDatabase.CreateAsync();
        var client = await ClientAsync(t, "PC-1");
        await t.Db.ComplianceRules.ExecuteDeleteAsync();
        Assert.False((await ComplianceService.SaveAsync(t.Db, Admin, null, new RuleForm("", RuleKind.FreeDisk, "much", RuleSeverity.Warning, [], null, false, true))).Ok);
        Assert.True((await ComplianceService.SaveAsync(t.Db, Admin, null, new RuleForm("", RuleKind.FreeDisk, "10", RuleSeverity.Critical, [], null, false, true))).Ok);
        await t.Db.Clients.ExecuteUpdateAsync(s => s.SetProperty(c => c.Inventory, Disk(20)));
        t.Db.ChangeTracker.Clear();
        await ComplianceService.EvaluateAsync(t.Db);
        var first = Assert.Single(await ComplianceService.FindingsAsync(t.Db, Admin, client.Id, null));
        Assert.Equal("2 %", first.Detail);
        await ComplianceService.EvaluateAsync(t.Db, client.Id);
        Assert.Equal(first.Id, Assert.Single(await ComplianceService.FindingsAsync(t.Db, Admin, client.Id, null)).Id);
        Assert.Equal(1, (await t.Db.Clients.AsNoTracking().SingleAsync()).Findings);

        await t.Db.Clients.ExecuteUpdateAsync(s => s.SetProperty(c => c.Inventory, Disk(500)));
        t.Db.ChangeTracker.Clear();
        await ComplianceService.EvaluateAsync(t.Db);
        Assert.Empty(await ComplianceService.FindingsAsync(t.Db, Admin, client.Id, null));
        Assert.Equal(0, (await t.Db.Clients.AsNoTracking().SingleAsync()).Findings);
    }

    [DbFact]
    public async Task A_licence_counts_computers_not_programs_and_its_key_is_shown_only_to_those_who_manage()
    {
        await using var t = await TestDatabase.CreateAsync();
        var (a, b) = (await ClientAsync(t, "PC-1"), await ClientAsync(t, "PC-2"));
        t.Db.ClientSoftware.AddRange(
            new ClientSoftware { ClientId = a.Id, Name = "Contoso CAD 2026", Version = "1" }, new ClientSoftware { ClientId = a.Id, Name = "Contoso CAD 2026 Help", Version = "1" },
            new ClientSoftware { ClientId = b.Id, Name = "Contoso CAD 2026", Version = "1" });
        await t.Db.SaveChangesAsync();
        var protection = new EphemeralDataProtectionProvider();
        var saved = await LicenseService.SaveAsync(t.Db, Admin, protection, null, new LicenseForm("Contoso CAD", null, "Contoso CAD", 1, null, null, 99.5m, null, "KEY-1234-5678", false, null));
        Assert.True(saved.Ok, saved.Error);
        Assert.DoesNotContain("KEY-1234", saved.Value!.KeyProtected, StringComparison.Ordinal);
        var row = Assert.Single((await LicenseService.ListAsync(t.Db, Admin))!);
        Assert.Equal((2, true), (row.Used, row.Over));
        Assert.Equal("KEY-1234-5678", (await LicenseService.RevealAsync(t.Db, Admin, protection, saved.Value.Id)).Value);

        var viewer = new Actor(2, false, new HashSet<string> { Permission.LicensesView }, true, []);
        Assert.NotNull(await LicenseService.ListAsync(t.Db, viewer));
        Assert.True((await LicenseService.RevealAsync(t.Db, viewer, protection, saved.Value.Id)).NotAllowed);
    }

    [DbFact]
    public async Task A_report_shows_only_what_the_role_reaches()
    {
        await using var t = await TestDatabase.CreateAsync();
        var (a, _) = (await ClientAsync(t, "PC-1"), await ClientAsync(t, "PC-2"));
        var group = (await GroupService.SaveAsync(t.Db, Admin, null, new GroupForm("Lab", null, null, GroupKind.Static, GroupRuleField.Name, GroupRuleOperator.Contains, null))).Value!;
        t.Db.ClientGroupMembers.Add(new ClientGroupMember { ClientId = a.Id, ClientGroupId = group.Id });
        await t.Db.SaveChangesAsync();
        Assert.Equal(6, (await ReportService.AddUsualAsync(t.Db, Admin)).Value);
        Assert.Equal(0, (await ReportService.AddUsualAsync(t.Db, Admin)).Value);
        foreach (var r in await t.Db.Reports.AsNoTracking().ToListAsync())
        {
            var table = await ReportService.RunAsync(t.Db, Admin, r);
            Assert.Equal(table.Columns.Count, table.Heads.Count);
            Assert.NotEmpty(ReportService.Excel(table, "Europe/Berlin"));
        }

        var clients = (await t.Db.Reports.AsNoTracking().Where(r => r.Kind == ReportKind.Clients).OrderBy(r => r.Id).ToListAsync())[0];
        Assert.Equal(2, (await ReportService.RunAsync(t.Db, Admin, clients)).Rows.Count);
        var limited = new Actor(2, false, new HashSet<string> { Permission.ReportsView, Permission.ClientsView }, false, [group.Id]);
        Assert.Equal("PC-1", Assert.Single((await ReportService.RunAsync(t.Db, limited, clients)).Rows)[0]);
    }

    [DbFact]
    public async Task The_second_factor_has_codes_that_work_once()
    {
        await using var t = await TestDatabase.CreateAsync();
        var user = new User { Email = "admin@example.com", DisplayName = "Admin", PasswordHash = "x", Role = UserRole.Admin, IsActive = true };
        t.Db.Users.Add(user);
        await t.Db.SaveChangesAsync();
        var me = new Actor(user.Id, true, new HashSet<string>(), true, []);
        var service = new TwoFactorService(t.Db, new EphemeralDataProtectionProvider());
        var secret = TwoFactorService.NewSecret();
        Assert.Null(await service.EnableAsync(me, secret, "000"));
        var here = new UserSession { UserId = user.Id };
        var elsewhere = new UserSession { UserId = user.Id };
        t.Db.Sessions.AddRange(here, elsewhere);
        await t.Db.SaveChangesAsync();
        var codes = await service.EnableAsync(me, secret, TwoFactorService.Code(secret, TwoFactorService.StepOf(DateTime.UtcNow)), here.Id);
        Assert.Equal(10, codes!.Count);
        // a session that started with the password alone does not become one with two factors
        Assert.Equal([elsewhere.Id], await t.Db.Sessions.AsNoTracking().Where(s => s.IsRevoked).Select(s => s.Id).ToListAsync());

        // the code that switched it on is used up; a recovery code signs in once, however it is typed
        Assert.Null((await service.FinishStepAsync(service.BeginStep(user), TwoFactorService.Code(secret, TwoFactorService.StepOf(DateTime.UtcNow) - 1))).User);
        Assert.NotNull((await service.FinishStepAsync(service.BeginStep(user), codes[0].ToLowerInvariant().Replace("-", " ", StringComparison.Ordinal))).User);
        Assert.Null((await service.FinishStepAsync(service.BeginStep(user), codes[0])).User);
        Assert.Null((await service.FinishStepAsync("nonsense", codes[1])).User);
        Assert.False(await service.DisableAsync(new Actor(99, false, new HashSet<string>(), true, []), user.Id, null));
        Assert.True(await service.DisableAsync(me, user.Id, codes[1]));
    }

    [DbFact]
    public async Task Everything_new_is_closed_without_its_permission()
    {
        await using var t = await TestDatabase.CreateAsync();
        var nobody = new Actor(2, false, new HashSet<string>(), true, []);
        Assert.Null(await ComplianceService.RulesAsync(t.Db, nobody));
        Assert.Null(await MaintenanceWindows.ListAsync(t.Db, nobody));
        Assert.Null(await PatchService.RingsAsync(t.Db, nobody));
        Assert.Null(await PatchService.ListAsync(t.Db, nobody, new PatchCriteria(null, null, null, null, "missing", true, 1, 50)));
        Assert.Null(await LicenseService.ListAsync(t.Db, nobody));
        Assert.Null(await ReportService.ListAsync(t.Db, nobody));
        Assert.True((await PatchService.InstallNowAsync(t.Db, nobody, [1], null)).NotAllowed);
        Assert.True((await PatchService.AddUsualRingAsync(t.Db, nobody)).NotAllowed);
        Assert.True((await ComplianceService.SaveAsync(t.Db, nobody, null, new RuleForm("", RuleKind.Antivirus, "", RuleSeverity.Info, [], null, false, true))).NotAllowed);
    }
}
