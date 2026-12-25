Need 'DnsServer'
$zones = @(Get-DnsServerZone | Where-Object { -not $_.IsAutoCreated -and $_.ZoneName -ne 'TrustAnchors' } | Sort-Object IsReverseLookupZone, ZoneName | ForEach-Object { [pscustomobject]@{ name = [string]$_.ZoneName; type = [string]$_.ZoneType; reverse = [bool]$_.IsReverseLookupZone; domain = [bool]$_.IsDsIntegrated } })
$zone = [string]$p.zone; if (-not $zone -and $zones.Count -gt 0) { $zone = $zones[0].name }
$records = @(); $more = $false
if ($zone) {
    function Value($r) { $d = $r.RecordData; switch ([string]$r.RecordType) { 'A' { [string]$d.IPv4Address } 'AAAA' { [string]$d.IPv6Address } 'CNAME' { [string]$d.HostNameAlias } 'PTR' { [string]$d.PtrDomainName } 'NS' { [string]$d.NameServer } 'TXT' { [string]$d.DescriptiveText } 'MX' { "$($d.Preference) $($d.MailExchange)" } 'SRV' { "$($d.Priority) $($d.Weight) $($d.Port) $($d.DomainName)" } 'SOA' { [string]$d.PrimaryServer } default { '' } } }
    $search = [string]$p.search
    $all = @(Get-DnsServerResourceRecord -ZoneName $zone | ForEach-Object { [pscustomobject]@{ name = [string]$_.HostName; type = [string]$_.RecordType; value = Value $_; ttl = [int]$_.TimeToLive.TotalSeconds; fixed = -not $_.Timestamp } } | Where-Object { -not $search -or $_.name -like "*$search*" -or $_.value -like "*$search*" })
    $more = $all.Count -gt 300; $records = @($all | Select-Object -First 300)
}
$data = @{ zones = $zones; zone = $zone; records = $records; more = $more }
