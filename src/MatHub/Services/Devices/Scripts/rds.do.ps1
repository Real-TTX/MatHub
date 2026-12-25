switch ($p.do) {
    'drain' { $null = Run "$env:SystemRoot\System32\change.exe" @('logon', '/drainuntilrestart') }
    'allow' { $null = Run "$env:SystemRoot\System32\change.exe" @('logon', '/enable') }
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
