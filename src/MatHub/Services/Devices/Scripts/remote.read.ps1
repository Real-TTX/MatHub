$ts = Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server'
$name = (New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-555').Translate([Security.Principal.NTAccount]).Value.Split('\')[-1]
$people = @()
try { $people = @(([ADSI]"WinNT://./$name,group").psbase.Invoke('Members') | ForEach-Object { ($_.GetType().InvokeMember('ADsPath', 'GetProperty', $null, $_, $null) -replace '^WinNT://', '' -replace '/', '\') }) } catch { }
$data = @{ on = ($ts.fDenyTSConnections -eq 0); people = $people }
