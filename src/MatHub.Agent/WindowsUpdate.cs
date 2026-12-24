using System.Text.Json;
using MatHub.Protocol;
using Microsoft.Win32;

namespace MatHub.Agent;

/// <summary>
/// The updates of Windows through its own update service (the COM interface Microsoft.Update.Session, so WSUS and Microsoft Update work as Windows is set up):
/// what is missing, the installation of the updates MatHub approved, and the policy that keeps Windows from installing by itself meanwhile.
/// </summary>
public static class WindowsUpdate
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private const string Policy = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU";
    private const string Own = @"SOFTWARE\MatHub Agent";
    private const string Mark = "ManagesWindowsUpdate";

    // the categories by their ids: the names are in the language of Windows
    private const string Scan = """
        $ProgressPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = [Text.Encoding]::UTF8
        $classes = [ordered]@{
            'e0789628-ce08-4437-be74-2495b842f43b' = 'definition'; '0fa1201d-4330-4fa8-8ae9-b877473b6441' = 'security'; 'e6cf1350-c01b-414d-a61f-263d14d133b4' = 'critical'
            'ebfc1fc5-71a4-4f7b-9aca-3b9a503104a0' = 'driver'; '3689bdc8-b205-4af4-8d4a-a63924c5e9d5' = 'feature'; 'b54e7d24-7add-428f-8b75-90a396fa584f' = 'feature'
        }
        try {
            $session = New-Object -ComObject Microsoft.Update.Session
            $session.ClientApplicationID = 'MatHub'
            $searcher = $session.CreateUpdateSearcher()
            $found = $searcher.Search('IsInstalled=0 and IsHidden=0').Updates
            $missing = @(foreach ($u in $found) {
                $ids = @(foreach ($c in $u.Categories) { [string]$c.CategoryID })
                $class = 'quality'
                if ($u.Type -eq 2) { $class = 'driver' } else { foreach ($id in $classes.Keys) { if ($ids -contains $id) { $class = $classes[$id]; break } } }
                # a cumulative update adds up every variant of its files (97 GB): no size is better than that one
                $size = [int64]$u.MaxDownloadSize; if ($size -gt 20GB) { $size = 0 }
                [pscustomobject]@{
                    updateId = [string]$u.Identity.UpdateID; title = [string]$u.Title; kb = $(if ($u.KBArticleIDs.Count) { 'KB' + $u.KBArticleIDs.Item(0) } else { $null })
                    severity = $(if ($u.MsrcSeverity) { ([string]$u.MsrcSeverity).ToLowerInvariant() } else { $null }); class = $class; sizeBytes = $size
                    released = $(if ($u.LastDeploymentChangeTime) { $u.LastDeploymentChangeTime.ToString('yyyy-MM-ddT00:00:00Z') } else { $null })
                    url = $(if ($u.MoreInfoUrls.Count) { [string]$u.MoreInfoUrls.Item(0) } elseif ($u.SupportUrl) { [string]$u.SupportUrl } else { $null })
                }
            })
            $history = @()
            $count = $searcher.GetTotalHistoryCount()
            if ($count -gt 0) {
                $history = @(foreach ($h in $searcher.QueryHistory(0, [Math]::Min($count, 100))) {
                    if ($h.Operation -ne 1 -or $h.ResultCode -lt 2) { continue }
                    [pscustomobject]@{ updateId = [string]$h.UpdateIdentity.UpdateID; title = [string]$h.Title; kb = $(if ($h.Title -match 'KB\d+') { $Matches[0] } else { $null })
                        date = [DateTime]::SpecifyKind($h.Date, 'Utc').ToString('o'); succeeded = ($h.ResultCode -in 2, 3); error = $(if ($h.ResultCode -in 2, 3) { $null } else { '0x{0:X8}' -f $h.HResult }) }
                })
            }
            $r = @{ succeeded = $true; missing = $missing; history = $history }
        } catch { $r = @{ succeeded = $false; error = [string]$_.Exception.Message; missing = @(); history = @() } }
        $r.rebootPending = [bool]((Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending') -or (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired'))
        [pscustomobject]$r | ConvertTo-Json -Depth 4 -Compress
        """;

    // one after the other: an update that fails does not stop the others, and the log says what each one did
    private const string Install = """
        $ProgressPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = [Text.Encoding]::UTF8
        $wanted = '{ids}'.Split(',')
        $failed = 0; $done = 0; $restart = $false
        try {
            $session = New-Object -ComObject Microsoft.Update.Session
            $session.ClientApplicationID = 'MatHub'
            $found = $session.CreateUpdateSearcher().Search('IsInstalled=0 and IsHidden=0').Updates
            foreach ($u in @($found | Where-Object { $wanted -contains $_.Identity.UpdateID })) {
                try {
                    if (-not $u.EulaAccepted) { $u.AcceptEula() }
                    $one = New-Object -ComObject Microsoft.Update.UpdateColl
                    [void]$one.Add($u)
                    if (-not $u.IsDownloaded) { $d = $session.CreateUpdateDownloader(); $d.Updates = $one; [void]$d.Download() }
                    $i = $session.CreateUpdateInstaller(); $i.Updates = $one
                    $r = $i.Install()
                    if ($r.RebootRequired) { $restart = $true }
                    if ($r.ResultCode -in 2, 3) { $done++; "OK      $($u.Title)" } else { $failed++; 'FAILED  {0} (0x{1:X8})' -f $u.Title, $r.GetUpdateResult(0).HResult }
                } catch { $failed++; "FAILED  $($u.Title): $($_.Exception.Message)" }
            }
        } catch { "Windows Update: $($_.Exception.Message)"; exit 1 }
        "$done installed, $failed failed$(if ($restart) { ', restart needed' })"
        if ($failed) { exit 1 }
        if ($restart) { exit 3010 }
        exit 0
        """;

    public static async Task<PatchReport> ScanAsync(CancellationToken ct)
        => await PowerShell.JsonAsync<PatchReport>(Scan, TimeSpan.FromMinutes(20), Json, ct)
           ?? new PatchReport { Succeeded = false, Error = "Windows Update did not answer." };

    public static Task<ProcessResult> InstallAsync(string ids, TimeSpan timeout, CancellationToken ct)
    {
        // only ids get into the script
        var clean = ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(i => Guid.TryParse(i, out _)).ToList();
        return clean.Count == 0
            ? throw new InvalidOperationException("The job names no update.")
            : PowerShell.RunAsync(Install.Replace("{ids}", string.Join(',', clean), StringComparison.Ordinal), timeout, ct);
    }

    /// <summary>
    /// MatHub installs the updates: Windows gets the policy not to do it by itself. Only a policy MatHub set is taken back (its mark), one of the company stays.
    /// </summary>
    public static void Manage(bool manage, ILogger? logger = null)
    {
        try
        {
            using var own = Registry.LocalMachine.OpenSubKey(Own);
            var set = own?.GetValue(Mark) is int and 1;
            if (manage == set)
            {
                return;
            }

            if (manage)
            {
                using var au = Registry.LocalMachine.CreateSubKey(Policy);
                if (au.GetValue("NoAutoUpdate") is int and 1)
                {
                    return;
                }

                using var mark = Registry.LocalMachine.CreateSubKey(Own);
                au.SetValue("NoAutoUpdate", 1, RegistryValueKind.DWord);
                mark.SetValue(Mark, 1, RegistryValueKind.DWord);
            }
            else
            {
                using var au = Registry.LocalMachine.OpenSubKey(Policy, writable: true);
                au?.DeleteValue("NoAutoUpdate", throwOnMissingValue: false);
                using var mark = Registry.LocalMachine.OpenSubKey(Own, writable: true);
                mark?.DeleteValue(Mark, throwOnMissingValue: false);
            }

            logger?.LogInformation("Updates of Windows: installed by {Who}.", manage ? "MatHub" : "Windows itself");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // a test as a normal user
            logger?.LogDebug("The policy of Windows Update stays as it is: {Message}", ex.Message);
        }
    }
}
