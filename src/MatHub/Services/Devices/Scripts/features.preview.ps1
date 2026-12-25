# what a change brings along (a server says it before; a PC does not)
Need 'ServerManager'
$add = @($p.add | Where-Object { $_ }); $remove = @($p.remove | Where-Object { $_ })
$with = @(); $without = @(); $restart = $false
if ($add.Count -gt 0) {
    $r = Install-WindowsFeature -Name $add -IncludeManagementTools -WhatIf 3>$null 6>$null
    $with = @($r.FeatureResult | Where-Object { $add -notcontains $_.Name } | ForEach-Object { [string]$_.DisplayName })
    if ([string]$r.RestartNeeded -ne 'No') { $restart = $true }
}
if ($remove.Count -gt 0) {
    $r = Uninstall-WindowsFeature -Name $remove -WhatIf 3>$null 6>$null
    $without = @($r.FeatureResult | Where-Object { $remove -notcontains $_.Name } | ForEach-Object { [string]$_.DisplayName })
    if ([string]$r.RestartNeeded -ne 'No') { $restart = $true }
}
$data = @{ with = $with; without = $without; restart = $restart }
