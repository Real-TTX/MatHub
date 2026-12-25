if ((Get-CimInstance Win32_OperatingSystem).ProductType -eq 1) {
    # Win32_OptionalFeature knows the names people read; 1 = on, 2 = off, 3 = not there
    $data = @{ server = $false; restart = $false; items = @(Get-CimInstance Win32_OptionalFeature | Where-Object { $_.InstallState -in 1, 2 } | Sort-Object Caption | ForEach-Object {
        [pscustomobject]@{ name = [string]$_.Name; title = $(if ($_.Caption) { [string]$_.Caption } else { [string]$_.Name }); text = $null; kind = 'feature'; installed = ($_.InstallState -eq 1); parent = $null; parts = 0; on = 0 }
    }) }
}
else {
    Need 'ServerManager'
    $all = @(Get-WindowsFeature)
    $byName = @{}; $all | ForEach-Object { $byName[$_.Name] = $_ }
    function Below($f) { foreach ($s in @($f.SubFeatures)) { if ($s) { $s; Below $byName[$s] } } }
    $data = @{ server = $true; restart = [bool](Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending'); items = @($all | ForEach-Object {
        $below = @(Below $_)
        $kind = switch ([string]$_.FeatureType) { 'Role' { 'role' } 'Role Service' { 'service' } default { 'feature' } }
        [pscustomobject]@{ name = [string]$_.Name; title = [string]$_.DisplayName; text = [string]$_.Description; kind = $kind; installed = [bool]$_.Installed; parent = $(if ($_.Parent) { [string]$_.Parent } else { $null })
            parts = $below.Count; on = @($below | Where-Object { $byName[$_].Installed }).Count }
    }) }
}
