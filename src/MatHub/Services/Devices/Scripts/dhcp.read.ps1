Need 'DhcpServer'
$scopes = @(Get-DhcpServerv4Scope -ErrorAction SilentlyContinue | ForEach-Object {
    $s = $_; $x = Get-DhcpServerv4ScopeStatistics -ScopeId $s.ScopeId
    [pscustomobject]@{ id = [string]$s.ScopeId; name = [string]$s.Name; start = [string]$s.StartRange; end = [string]$s.EndRange; mask = [string]$s.SubnetMask; on = ([string]$s.State -eq 'Active'); used = [int]$x.InUse; free = [int]$x.Free }
})
$scope = [string]$p.scope; if (-not $scope -and $scopes.Count -gt 0) { $scope = $scopes[0].id }
$leases = @()
if ($scope) {
    $search = [string]$p.search
    $leases = @(Get-DhcpServerv4Lease -ScopeId $scope -AllLeases -ErrorAction SilentlyContinue | ForEach-Object { [pscustomobject]@{ address = [string]$_.IPAddress; name = [string]$_.HostName; mac = [string]$_.ClientId; reserved = ([string]$_.AddressState -like '*Reservation*'); active = ([string]$_.AddressState -like 'Active*'); until = Iso $_.LeaseExpiryTime } } | Where-Object { -not $search -or "$($_.address) $($_.name) $($_.mac)" -like "*$search*" } | Select-Object -First 500)
}
$data = @{ scopes = $scopes; scope = $scope; leases = $leases }
