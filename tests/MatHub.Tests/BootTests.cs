using System.Xml.Linq;
using MatHub.Data;
using MatHub.Services.Rollout;
using Microsoft.AspNetCore.DataProtection;

namespace MatHub.Tests;

/// <summary>The network boot: the first script, the answer file MatHub writes and the files Windows PE gets.</summary>
public sealed class BootTests
{
    private static readonly IDataProtectionProvider Protection = new EphemeralDataProtectionProvider();

    private static (RolloutTask Task, RolloutProfile Profile) Sample(string adminPassword = "S3cret&<>\"")
    {
        var protector = Protection.CreateProtector(RolloutService.ProtectorPurpose);
        var profile = new RolloutProfile
        {
            Id = 3, Name = "Windows 11 Pro", Kind = ProfileKind.Windows, SourcePath = @"\\files\deploy\win11", SourceUser = @"LAB\deploy",
            SourcePasswordProtected = protector.Protect("share-pass"), AdminPasswordProtected = protector.Protect(adminPassword), ImageIndex = 6, Locale = "de-DE",
            TimeZone = "W. Europe Standard Time", InstallAgent = true,
        };
        var task = new RolloutTask { Token = Guid.Parse("8f14e45f-ceea-467a-9a07-1a3c1f5e2b11"), MacAddress = "00:1a:2b:3c:4d:5e", HostName = "PC-0042", Profile = profile };
        return (task, profile);
    }

    [Fact]
    public void The_first_script_asks_MatHub_at_the_tftp_server_or_at_the_boot_address()
    {
        var script = BootService.EntryScript(null, 4910);
        Assert.StartsWith("#!ipxe", script);
        Assert.Contains("set mathub http://${next-server}:4910", script);
        Assert.Contains("/boot/ipxe?mac=${netX/mac:hexhyp}", script);
        Assert.Contains("set mathub http://10.0.0.5:8080", BootService.EntryScript("http://10.0.0.5:8080", 4910));
    }

    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 2)]
    public void The_answer_file_is_valid_xml_with_the_values_of_the_profile(bool uefi, int partition)
    {
        var (task, profile) = Sample();
        var xml = BootService.Unattend(task, profile, uefi, "http://hub:4910", Protection);
        var doc = XDocument.Parse(xml);
        XNamespace u = "urn:schemas-microsoft-com:unattend";
        Assert.Equal("PC-0042", doc.Descendants(u + "ComputerName").Single().Value);
        Assert.Equal("6", doc.Descendants(u + "Value").First().Value);
        Assert.Equal(partition.ToString(System.Globalization.CultureInfo.InvariantCulture), doc.Descendants(u + "InstallTo").Single().Element(u + "PartitionID")!.Value);
        Assert.Equal("S3cret&<>\"", doc.Descendants(u + "AdministratorPassword").Single().Element(u + "Value")!.Value);
        var commands = doc.Descendants(u + "RunSynchronousCommand").Select(c => (c.Element(u + "Order")!.Value, c.Element(u + "Path")!.Value)).ToList();
        Assert.Equal(["1", "2"], commands.Select(c => c.Item1));
        // the administrator of the profile can sign in, and Windows 11 asks nobody for a name
        Assert.Equal(BootService.AdministratorCommand, commands[0].Item2);
        Assert.Contains("'S-1-5-*-500'}|Enable-LocalUser", commands[0].Item2);
        Assert.True(commands[0].Item2.Length <= 259);
        Assert.Equal("true", doc.Descendants(u + "SkipMachineOOBE").Single().Value);
        Assert.Equal("true", doc.Descendants(u + "SkipUserOOBE").Single().Value);
        Assert.Contains("/boot/task/8f14e45f-ceea-467a-9a07-1a3c1f5e2b11/agent.ps1", commands[1].Item2);
    }

    [Fact]
    public void Without_the_agent_the_computer_says_itself_that_it_is_done()
    {
        var (task, profile) = Sample();
        profile.InstallAgent = false;
        XNamespace u = "urn:schemas-microsoft-com:unattend";
        var command = XDocument.Parse(BootService.Unattend(task, profile, true, "http://hub:4910", Protection)).Descendants(u + "RunSynchronousCommand").Last().Element(u + "Path")!.Value;
        Assert.Contains("http://hub:4910/boot/task/8f14e45f-ceea-467a-9a07-1a3c1f5e2b11/done", command);
        Assert.True(BootService.DoneCommand(task, "https://mathub.example-company.com:4910").Length <= 259);
        Assert.EndsWith("/boot/task/8f14e45f-ceea-467a-9a07-1a3c1f5e2b11/done", BootService.Fill("{done}", task, profile, "http://hub", Protection));
    }

    [Fact]
    public void The_agent_command_of_the_specialize_pass_fits_into_259_characters()
    {
        var (task, _) = Sample();
        Assert.True(BootService.AgentCommand(task, "https://mathub.example-company.com:4910").Length <= 259);
    }

    [Fact]
    public void Windows_PE_runs_the_setup_from_the_share_of_the_profile()
    {
        var (task, profile) = Sample();
        Assert.Contains("mathub-setup.cmd", BootService.WinPeShell());
        var cmd = BootService.SetupCommand(task, profile, Protection);
        Assert.Contains(@"net use Z: ""\\files\deploy\win11"" /user:""LAB\deploy"" ""share-pass""", cmd);
        Assert.Contains(@"set setup=Z:\sources\setup.exe", cmd);
        Assert.Contains(@"%setup% /unattend:X:\Windows\System32\autounattend.xml", cmd);
        Assert.Contains("read and execute", cmd);
        // a setup that ends without an installation is said on the screen, no silent restart into an empty disk
        Assert.True(cmd.IndexOf("goto stopped", StringComparison.Ordinal) < cmd.IndexOf(":stopped", StringComparison.Ordinal));
        Assert.All(cmd.Split("\r\n").Where(l => l.StartsWith("goto ", StringComparison.Ordinal)), l => Assert.Contains($"\r\n:{l[5..]}\r\n", cmd));
        Assert.Contains("\r\n", cmd);
    }

    [Fact]
    public void The_placeholders_of_an_answer_file_are_filled_and_unknown_ones_stay()
    {
        var (task, profile) = Sample();
        var text = BootService.Fill("host={hostname} answer={answer} other={unknown} key={productkey}", task, profile, "http://hub", Protection);
        Assert.Equal("host=PC-0042 answer=http://hub/boot/task/8f14e45f-ceea-467a-9a07-1a3c1f5e2b11/answer other={unknown} key=", text);
    }

    [Fact]
    public void A_Linux_gets_its_initrd_as_its_root_and_not_as_a_file_inside_of_it()
    {
        var lines = BootService.LinuxScript("installing", "http://mathub/boot/images/3", "auto=true").Split('\n').Select(l => l.Trim()).ToList();
        Assert.Equal("#!ipxe", lines[0]);
        Assert.Contains("kernel http://mathub/boot/images/3/kernel initrd=initrd auto=true", lines);
        // nothing behind the address: iPXE takes that as the path of a plain file, and the kernel panics without a root
        Assert.Contains("initrd --name initrd http://mathub/boot/images/3/initrd", lines);
    }

    [Fact]
    public void A_computer_without_a_task_boots_from_its_disk()
    {
        // an error for the firmware: after a success a UEFI computer stays in its menu, with Windows on the disk
        foreach (var script in new[] { BootService.LocalScript("no task"), BootService.EntryScript(null, 4910) })
        {
            Assert.EndsWith("exit 1", script.TrimEnd());
            Assert.DoesNotMatch(@"(?m)\bexit\s*$", script);
        }

        Assert.Contains("set mathub-disk 1", BootService.LocalScript("no task"));
        Assert.Contains("isset ${mathub-disk} && exit 1 ||", BootService.EntryScript(null, 4910));
    }
}
