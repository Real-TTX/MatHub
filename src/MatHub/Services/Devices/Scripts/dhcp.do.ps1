Need 'DhcpServer'
switch ($p.do) {
    'scope-create' {
        $id = ([Net.IPAddress]([Net.IPAddress]::Parse([string]$p.start).Address -band [Net.IPAddress]::Parse([string]$p.mask).Address)).IPAddressToString
        Add-DhcpServerv4Scope -Name ([string]$p.name) -StartRange ([string]$p.start) -EndRange ([string]$p.end) -SubnetMask ([string]$p.mask) -State Active
        if ($p.router) { Set-DhcpServerv4OptionValue -ScopeId $id -Router ([string]$p.router) }
        if ($p.dns) { Set-DhcpServerv4OptionValue -ScopeId $id -DnsServer @(([string]$p.dns) -split '[,;\s]+' | Where-Object { $_ }) -Force }
    }
    'scope-on' { Set-DhcpServerv4Scope -ScopeId ([string]$p.id) -State Active }
    'scope-off' { Set-DhcpServerv4Scope -ScopeId ([string]$p.id) -State InActive }
    'reserve' { Add-DhcpServerv4Reservation -ScopeId ([string]$p.scope) -IPAddress ([string]$p.address) -ClientId ((([string]$p.mac) -replace '[^0-9A-Fa-f]', '') -replace '(..)(?=.)', '$1-') -Name ([string]$p.name) }
    'release' {
        $a = [string]$p.address
        if (Get-DhcpServerv4Reservation -ScopeId ([string]$p.scope) | Where-Object { [string]$_.IPAddress -eq $a }) { Remove-DhcpServerv4Reservation -IPAddress $a }
        else { Remove-DhcpServerv4Lease -IPAddress $a }
    }
    default { throw 'mathub:unknown' }
}
