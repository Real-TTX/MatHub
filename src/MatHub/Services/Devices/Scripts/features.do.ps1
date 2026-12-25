$add = @($p.add | Where-Object { $_ }); $remove = @($p.remove | Where-Object { $_ })
$restart = $false
$pc = (Get-CimInstance Win32_OperatingSystem).ProductType -eq 1
if ($p.point -and $pc) {
    # Windows makes at most one restore point a day unless it is told otherwise
    $key = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore'
    Enable-ComputerRestore -Drive "$env:SystemDrive\"
    $null = New-ItemProperty -Path $key -Name SystemRestorePointCreationFrequency -Value 0 -PropertyType DWord -Force
    Checkpoint-Computer -Description 'MatHub' -RestorePointType MODIFY_SETTINGS
    Write-Output 'Restore point made'
}
if ($pc) {
    foreach ($f in $add) { Write-Output "+ $f"; if ((Enable-WindowsOptionalFeature -Online -FeatureName $f -All -NoRestart -WarningAction SilentlyContinue).RestartNeeded) { $restart = $true } }
    foreach ($f in $remove) { Write-Output "- $f"; if ((Disable-WindowsOptionalFeature -Online -FeatureName $f -NoRestart -WarningAction SilentlyContinue).RestartNeeded) { $restart = $true } }
}
else {
    Need 'ServerManager'
    if ($add.Count -gt 0) {
        $r = Install-WindowsFeature -Name $add -IncludeManagementTools -WarningAction SilentlyContinue
        $r.FeatureResult | ForEach-Object { Write-Output "+ $($_.DisplayName)" }
        if (-not $r.Success) { throw "The installation ended with $($r.ExitCode)." }
        if ([string]$r.RestartNeeded -eq 'Yes') { $restart = $true }
    }
    if ($remove.Count -gt 0) {
        $r = Uninstall-WindowsFeature -Name $remove -WarningAction SilentlyContinue
        $r.FeatureResult | ForEach-Object { Write-Output "- $($_.DisplayName)" }
        if (-not $r.Success) { throw "The removal ended with $($r.ExitCode)." }
        if ([string]$r.RestartNeeded -eq 'Yes') { $restart = $true }
    }
}
if ($restart -and $p.restart) {
    Write-Output 'Restarting'
    Tell "$env:SystemRoot\System32\shutdown.exe" @('/r', '/t', '120', '/d', 'p:2:4', '/c', [string]$p.text)
}
elseif ($restart) { Write-Output 'A restart is needed.' }
