$key = 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server'
# the built-in group is called differently in every language; its number is always the same
$group = (New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-555').Translate([Security.Principal.NTAccount]).Value.Split('\')[-1]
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
    'allow' { $null = Run "$env:SystemRoot\System32\net.exe" @('localgroup', $group, [string]$p.account, '/add') }
    'deny' { $null = Run "$env:SystemRoot\System32\net.exe" @('localgroup', $group, [string]$p.account, '/delete') }
    default { throw 'mathub:unknown' }
}
