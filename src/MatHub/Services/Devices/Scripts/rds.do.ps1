# change.exe ends with 1 also when it worked: what counts is what the server does afterwards
function SignIns([string]$how, [bool]$closed) {
    $said = & { $ErrorActionPreference = 'Continue'; & "$env:SystemRoot\System32\change.exe" logon $how 2>&1 | ForEach-Object { Line $_ } }
    $now = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server').TSServerDrainMode
    if ([bool]$now -ne $closed) { throw (@($said | Where-Object { $_ }) -join "`n") }
}
switch ($p.do) {
    'drain' { SignIns '/drainuntilrestart' $true }
    'allow' { SignIns '/enable' $false }
    'collection-create' {
        Import-Module RemoteDesktop -DisableNameChecking
        $hosts = @(([string]$p.hosts) -split '[,;\s]+' | Where-Object { $_ })
        $known = @(Get-RDServer | Where-Object { $_.Roles -contains 'RDS-RD-SERVER' } | ForEach-Object { [string]$_.Server })
        foreach ($h in $hosts) { if ($known -notcontains $h) { Write-Output "+ $h"; Add-RDServer -Server $h -Role 'RDS-RD-SERVER' } }
        $null = New-RDSessionCollection -CollectionName ([string]$p.name) -SessionHost $hosts
        Write-Output "$($p.name): $($hosts -join ', ')"
    }
    default { throw 'mathub:unknown' }
}
