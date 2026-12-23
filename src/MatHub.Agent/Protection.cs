using System.Text;
using System.Text.Json;
using MatHub.Protocol;

namespace MatHub.Agent;

/// <summary>
/// How the computer is protected (antivirus, firewall, BitLocker, TPM, local administrators …), the health of its disks and its battery. Read apart from the
/// inventory: a value that cannot be read stays null and never breaks the rest.
/// </summary>
public static class Protection
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Report(SecurityInfo? Security, IReadOnlyList<PhysicalDiskInfo>? PhysicalDisks, BatteryInfo? Battery);

    private const string Script = """
        $ErrorActionPreference = 'SilentlyContinue'
        $ProgressPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = [Text.Encoding]::UTF8
        function Iso($d) { if ($d -and $d.Year -gt 2000) { $d.ToUniversalTime().ToString('o') } else { $null } }
        $s = @{}
        $mp = $null; try { $mp = Get-MpComputerStatus -ErrorAction Stop } catch { }
        $other = @(Get-CimInstance -Namespace root/SecurityCenter2 -ClassName AntiVirusProduct | Where-Object { $_.displayName -notmatch 'Defender' -and ((($_.productState -shr 12) -band 0xF) -eq 1) }) | Select-Object -First 1
        if ($other) { $s.antivirus = [string]$other.displayName; $s.antivirusOn = $true }
        elseif ($mp) {
            $s.antivirus = 'Microsoft Defender Antivirus'
            $s.antivirusOn = [bool]($mp.AntivirusEnabled -and $mp.RealTimeProtectionEnabled)
            $s.signatureDate = Iso $mp.AntivirusSignatureLastUpdated
            $s.lastScanDate = Iso (@($mp.QuickScanEndTime, $mp.FullScanEndTime) | Where-Object { $_ } | Sort-Object | Select-Object -Last 1)
        }
        foreach ($p in @(Get-NetFirewallProfile -PolicyStore ActiveStore)) { if ($null -ne $p.Enabled) { $s["firewall$($p.Name)"] = ([string]$p.Enabled -eq 'True') } }
        $volume = Get-CimInstance -Namespace root/cimv2/Security/MicrosoftVolumeEncryption -ClassName Win32_EncryptableVolume -Filter "DriveLetter='$env:SystemDrive'"
        if ($volume -and $volume.ProtectionStatus -ne 2) { $s.bitLocker = ($volume.ProtectionStatus -eq 1) }
        else {
            $state = (New-Object -ComObject Shell.Application).NameSpace("$env:SystemDrive\").Self.ExtendedProperty('System.Volume.BitLockerProtection')
            if ($state) { $s.bitLocker = ($state -in 1, 3, 5) }
        }
        $tpm = Get-CimInstance -Namespace root/cimv2/Security/MicrosoftTpm -ClassName Win32_Tpm
        if ($tpm) { $s.tpmVersion = ([string]$tpm.SpecVersion).Split(',')[0].Trim(); $s.tpmReady = [bool]($tpm.IsEnabled_InitialValue -and $tpm.IsActivated_InitialValue) }
        $lua = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System').EnableLUA
        if ($null -ne $lua) { $s.uac = ($lua -eq 1) }
        $deny = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server').fDenyTSConnections
        if ($null -ne $deny) { $s.remoteDesktop = ($deny -eq 0) }
        $smb = $null; try { $smb = Get-SmbServerConfiguration -ErrorAction Stop } catch { }
        if ($smb) { $s.smbV1 = [bool]$smb.EnableSMB1Protocol }
        try {
            $name = (New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-544').Translate([Security.Principal.NTAccount]).Value.Split('\')[-1]
            $s.localAdmins = @(([ADSI]"WinNT://./$name,group").psbase.Invoke('Members') | ForEach-Object { ($_.GetType().InvokeMember('ADsPath', 'GetProperty', $null, $_, $null) -replace '^WinNT://', '' -replace '/', '\') })
        } catch { }
        $s.rebootPending = [bool]((Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending') -or (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired'))
        $disks = @(Get-PhysicalDisk | ForEach-Object { [pscustomobject]@{ name = [string]$_.FriendlyName; media = [string]$_.MediaType; sizeBytes = [int64]$_.Size; health = [string]$_.HealthStatus; serial = ([string]$_.SerialNumber).Trim() } })
        $battery = $null
        $full = (Get-CimInstance -Namespace root/wmi -ClassName BatteryFullChargedCapacity | Select-Object -First 1).FullChargedCapacity
        $design = (Get-CimInstance -Namespace root/wmi -ClassName BatteryStaticData | Select-Object -First 1).DesignedCapacity
        if ($full -and $design) { $battery = [pscustomobject]@{ designCapacity = [int64]$design; fullCapacity = [int64]$full; cycles = (Get-CimInstance -Namespace root/wmi -ClassName BatteryCycleCount | Select-Object -First 1).CycleCount } }
        [pscustomobject]@{ security = [pscustomobject]$s; physicalDisks = $disks; battery = $battery } | ConvertTo-Json -Depth 4 -Compress
        """;

    public static async Task<InventoryReport> AddAsync(InventoryReport report, CancellationToken ct)
        => await PowerShell.JsonAsync<Report>(Script, TimeSpan.FromMinutes(2), Json, ct) is { } r
            ? report with { Security = r.Security, PhysicalDisks = r.PhysicalDisks, Battery = r.Battery }
            : report;

    /// <summary>Whether somebody is signed in (a desktop runs in a session of a person).</summary>
    public static bool SomebodySignedIn()
    {
        var desktops = System.Diagnostics.Process.GetProcessesByName("explorer");
        try
        {
            return desktops.Any(p => p.SessionId != 0);
        }
        finally
        {
            foreach (var p in desktops)
            {
                p.Dispose();
            }
        }
    }
}
