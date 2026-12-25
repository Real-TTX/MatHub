using System.Text.Json;
using MatHub.Protocol;

namespace MatHub.Agent;

/// <summary>
/// What this computer can do: a PC, a server or a domain controller, whether it takes a remote desktop, runs containers or virtual machines, which roles it has.
/// Read apart from the inventory, like the protection: a value that cannot be read stays null and never breaks the rest.
/// </summary>
public static class Capabilities
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Services that Windows starts "automatically" and ends again by itself: stopped is their normal state.</summary>
    private const string Quiet = "^(gupdate|gupdatem|GoogleUpdater|edgeupdate|MapsBroker|sppsvc|RemoteRegistry|clr_optimization|ShellHWDetection|WbioSrvc|CDPSvc|TrustedInstaller|BITS|DoSvc|UsoSvc|wuauserv|tiledatamodelsvc|SysMain|WaaSMedicSvc|Intel.*TPM|stisvc|dbupdate|brave|OneSyncSvc|cbdhsvc|WpnUserService|MicrosoftEdgeUpdate|Dell|ClickToRunSvc|GamingServices|CscService|InstallService|InventorySvc|WSearch|NgcCtnrSvc|AppReadiness|Themes)";

    private const string Script = """
        $ErrorActionPreference = 'SilentlyContinue'
        $ProgressPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = [Text.Encoding]::UTF8
        $c = @{}
        $os = Get-CimInstance Win32_OperatingSystem
        $cs = Get-CimInstance Win32_ComputerSystem
        if ($os.ProductType) { $c.kind = switch ([int]$os.ProductType) { 2 { 'dc' } 3 { 'server' } default { 'pc' } } }
        # the home editions (Core, Core N, Core of a country, Core single language) take no remote desktop
        $c.remoteDesktopHost = -not (@(2, 3, 5, 11, 98, 99, 100, 101) -contains [int]$os.OperatingSystemSKU)
        $ts = Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server'
        if ($null -ne $ts.fDenyTSConnections) { $c.remoteDesktopOn = ($ts.fDenyTSConnections -eq 0) }
        $port = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp').PortNumber
        if ($port) { $c.remoteDesktopPort = [int]$port }
        # the parts of the remote desktop services are "role services": which of them is here makes the difference
        if ($c.kind -ne 'pc' -and (Get-Command Get-WindowsFeature)) { $c.roles = @(Get-WindowsFeature | Where-Object { $_.Installed -and ([string]$_.FeatureType -eq 'Role' -or $_.Name -in 'RDS-RD-Server', 'RDS-Connection-Broker', 'RDS-Licensing') } | ForEach-Object { $_.Name }) }

        # only from the places of the installers: SYSTEM starts no program it finds somewhere in the path
        $docker = @("$env:ProgramFiles\Docker\Docker\resources\bin\docker.exe", "$env:ProgramFiles\Docker\docker.exe", "$env:SystemRoot\System32\docker.exe") | Where-Object { (Test-Path -LiteralPath $_) } | Select-Object -First 1
        $c.dockerInstalled = [bool]$docker
        if ($docker -and (@([IO.Directory]::GetFiles('\\.\pipe\')) -contains '\\.\pipe\docker_engine')) {
            $v = & $docker version --format '{{.Server.Version}}|{{.Server.Os}}' 2>$null
            if ($LASTEXITCODE -eq 0 -and $v -match '^(.+)\|(.+)$') { $c.docker = $Matches[1]; $c.dockerPlatform = $Matches[2]; $c.containers = @(& $docker ps -q 2>$null).Count }
        }

        $vmms = Get-Service vmms
        $c.hyperV = [bool]($vmms -and [string]$vmms.Status -eq 'Running')
        if ($c.hyperV) { $c.virtualMachines = @(Get-VM).Count }
        $c.virtual = [bool]("$($cs.Manufacturer) $($cs.Model)" -match 'Virtual Machine|VMware|VirtualBox|KVM|QEMU|Xen|Parallels|Standard PC|Google Compute|Amazon EC2')
        $hostName = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Virtual Machine\Guest\Parameters').PhysicalHostName
        if ($hostName) { $c.virtualHost = [string]$hostName }

        # the networks people are in: those with a way out; without any all of them
        $out = @(Get-NetRoute -DestinationPrefix '0.0.0.0/0' | ForEach-Object { $_.ifIndex })
        $ips = @(Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -notmatch '^(127\.|169\.254\.)' -and $_.PrefixLength -lt 31 })
        $near = @($ips | Where-Object { $out -contains $_.ifIndex }); if ($near.Count -eq 0) { $near = $ips }
        $c.networks = @($near | ForEach-Object {
            $b = [Net.IPAddress]::Parse($_.IPAddress).GetAddressBytes(); $left = [int]$_.PrefixLength
            for ($i = 0; $i -lt 4; $i++) { $bits = [Math]::Max(0, [Math]::Min(8, $left)); $b[$i] = $b[$i] -band ((0xFF -shl (8 - $bits)) -band 0xFF); $left -= 8 }
            "$($b -join '.')/$($_.PrefixLength)" } | Select-Object -Unique)
        $wake = @(Get-NetAdapter -Physical | Where-Object { [string]$_.PhysicalMediaType -eq '802.3' } | Get-NetAdapterPowerManagement | ForEach-Object { [string]$_.WakeOnMagicPacket })
        if ($wake.Count -gt 0) { $c.wakeOnLan = ($wake -contains 'Enabled') }
        $c.shares = @(Get-SmbShare -Special $false | Where-Object { $_.Name -notin 'print$', 'NETLOGON', 'SYSVOL' }).Count
        $c.stoppedServices = @(Get-CimInstance Win32_Service -Filter "StartMode='Auto' AND State='Stopped'" | Where-Object { $_.Name -notmatch 'QUIET' -and -not (Test-Path "HKLM:\SYSTEM\CurrentControlSet\Services\$($_.Name)\TriggerInfo") } | ForEach-Object { [string]$_.DisplayName } | Select-Object -First 20)
        [pscustomobject]$c | ConvertTo-Json -Depth 3 -Compress
        """;

    public static Task<DeviceCapabilities?> ReadAsync(CancellationToken ct)
        => PowerShell.JsonAsync<DeviceCapabilities>(Script.Replace("QUIET", Quiet, StringComparison.Ordinal), TimeSpan.FromMinutes(3), Json, ct);
}
