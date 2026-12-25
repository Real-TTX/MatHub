$key = 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server'
# the built-in group is called differently in every language; its number is always the same
$group = (New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-555').Translate([Security.Principal.NTAccount]).Value.Split('\')[-1]
function Member([string]$verb) {
    if (([string]$p.account).Trim() -match '^(/|$)') { throw 'mathub:account' }
    # 3783 and 1332: nobody has this name, in every language
    try { $null = Run "$env:SystemRoot\System32\net.exe" @('localgroup', $group, [string]$p.account, $verb) } catch { if ([string]$_ -match '\b(3783|1332)\b') { throw 'mathub:account' }; throw }
}
switch ($p.do) {
    'on' {
        Set-ItemProperty -Path $key -Name fDenyTSConnections -Value 0
        # who connects signs in before the screen of the device appears
        Set-ItemProperty -Path "$key\WinStations\RDP-Tcp" -Name UserAuthentication -Value 1
        Get-NetFirewallRule -Group '@FirewallAPI.dll,-28752' | Set-NetFirewallRule -Enabled True
    }
    'off' {
        Set-ItemProperty -Path $key -Name fDenyTSConnections -Value 1
        Get-NetFirewallRule -Group '@FirewallAPI.dll,-28752' | Set-NetFirewallRule -Enabled False
    }
    'allow' { Member '/add' }
    'deny' { Member '/delete' }
    default { throw 'mathub:unknown' }
}
