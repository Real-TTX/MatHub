using System.Diagnostics;
using MatHub.Data;
using MatHub.Localization;
using MatHub.Protocol;
using MatHub.Services.Devices;

namespace MatHub.Tests;

/// <summary>The devices without a device: every action has its script, its words and its form; the values of a person never become code; hints and states.</summary>
public sealed class DeviceTests
{
    private static bool Has(string key) => TextCatalog.Entries.ContainsKey(key);

    [Fact]
    public void Every_action_has_a_script_that_knows_it_and_a_sentence()
    {
        foreach (var (key, action) in DeviceActions.All)
        {
            var verb = key[(key.IndexOf('/') + 1)..];
            Assert.Contains(action.Script, DeviceScripts.Names);
            Assert.Contains($"'{verb}'", DeviceScripts.Source(action.Script), StringComparison.Ordinal);
            Assert.True(Has(DeviceActions.Did(key)), DeviceActions.Did(key));
            Assert.All(action.Optional ?? [], o => Assert.Contains(o, action.Fields));
            Assert.Contains(action.Permission, MatHub.Services.Access.Permission.All);
        }
    }

    [Fact]
    public void Every_form_belongs_to_an_action_and_has_its_words()
    {
        foreach (var (key, form) in DeviceForms.All)
        {
            var action = DeviceActions.All[key];
            Assert.True(Has("Device.Form." + key.Replace('/', '.')), key);
            Assert.Equal(action.Fields.Order(), form.Fields.Select(f => f.Name).Concat(form.Fixed ?? []).Order());
            Assert.All(form.Fields, f => Assert.True(Has("Device.Field." + f.Name), f.Name));
        }
    }

    [Fact]
    public void Every_reason_role_hint_and_area_has_its_words()
    {
        foreach (System.Text.RegularExpressions.Match m in DeviceScripts.Names.SelectMany(n => System.Text.RegularExpressions.Regex.Matches(DeviceScripts.Source(n), "mathub:([a-z-]+)")))
        {
            Assert.True(Has("Device.Reason." + m.Groups[1].Value), m.Value);
        }

        Assert.All(new[] { "ok", "off", "disk", "service", "critical", "reboot", "updates" }, h => Assert.True(Has("Device.Hint." + h), h));
        Assert.All(new[] { "dc", "host", "broker", "web", "dns", "dhcp", "print", "wsus", "ca", "licensing", "hyperv", "docker", "files" }, r => Assert.True(Has("Device.Role." + r), r));
        Assert.All(new[] { "docker", "hyperv", "features", "remote", "rds", "directory", "dns", "dhcp", "web", "shares", "certificates" }, a => Assert.True(Has(DeviceAreas.Find(a)!.Title), a));
        Assert.All(new[] { "message", "lock", "disconnect", "signout", "end" }, a => Assert.True(Has("Sessions.Did." + a) && Has("Activity.Action.session-" + a), a));
        Assert.All(new[] { "running", "exited", "created", "paused", "restarting", "removing", "dead" }, s => Assert.True(Has("Docker.State." + s), s));
        Assert.All(Enum.GetNames<JobKind>(), k => Assert.True(Has("Jobs.Kind." + k), k));
    }

    [Theory]
    [InlineData("off", false, false, 100L, 50L, 0, RuleSeverity.Info, 0)]
    [InlineData("disk", true, true, 100L, 5L, 1, RuleSeverity.Critical, 3)]
    [InlineData("service", true, false, 100L, 50L, 1, RuleSeverity.Info, 0)]
    [InlineData("reboot", true, true, 100L, 50L, 0, RuleSeverity.Info, 3)]
    [InlineData("updates", true, false, 100L, 50L, 0, RuleSeverity.Info, 3)]
    [InlineData("ok", true, false, null, null, 0, RuleSeverity.Info, 0)]
    public void The_most_important_hint_comes_first(string expected, bool online, bool reboot, long? total, long? free, int stopped, RuleSeverity worst, int security)
        => Assert.Equal(expected, DeviceHints.Of(online, reboot, total, free, stopped, worst, security));

    [Fact]
    public void What_a_person_typed_is_data_not_code()
    {
        var script = DeviceScripts.Query("docker.do", new Dictionary<string, string> { ["do"] = "start", ["id"] = "'; Remove-Item C:\\ -Recurse #" });
        Assert.DoesNotContain("Remove-Item C:", script, StringComparison.Ordinal);
    }

    /// <summary>Windows PowerShell reads every script (only its parser: nothing runs).</summary>
    [Fact]
    public void Every_script_is_valid_powershell()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var folder = Directory.CreateTempSubdirectory("mathub-device-scripts");
        try
        {
            foreach (var name in DeviceScripts.Names.Where(n => n != "common"))
            {
                File.WriteAllText(Path.Combine(folder.FullName, name + ".query.ps1"), DeviceScripts.Query(name, new { a = 1 }), new System.Text.UTF8Encoding(true));
                File.WriteAllText(Path.Combine(folder.FullName, name + ".job.ps1"), DeviceScripts.Job(name, new { a = 1 }), new System.Text.UTF8Encoding(true));
            }

            const string Check = "Get-ChildItem $env:SCRIPTS -Filter *.ps1 | ForEach-Object { $e = $null; [void][Management.Automation.Language.Parser]::ParseFile($_.FullName, [ref]$null, [ref]$e); foreach ($x in $e) { $_.Exception; Write-Output ($x.Extent.File + ':' + $x.Extent.StartLineNumber + ' ' + $x.Message) } }";
            var start = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, UseShellExecute = false };
            foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", Check })
            {
                start.ArgumentList.Add(a);
            }

            start.Environment["SCRIPTS"] = folder.FullName;
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            Assert.Equal(string.Empty, output.Trim());
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void An_older_agent_tells_nothing_and_that_is_fine()
    {
        var client = new Client { Name = "ALT-1" };
        Assert.Null(DeviceState.CapabilitiesOf(client));
        Assert.Empty(DeviceState.SessionsOf(client.Sessions));
        Assert.False(DeviceState.IsProtected(client));
        client.Kind = DeviceKind.DomainController;
        Assert.True(DeviceState.IsProtected(client));
    }
}
