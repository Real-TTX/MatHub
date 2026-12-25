Need 'DnsServer'
$n = [string]$p.name; $z = [string]$p.zone; $v = [string]$p.value
switch ($p.do) {
    'add' {
        $ttl = [TimeSpan]::FromSeconds($(if ($p.ttl) { [int]$p.ttl } else { 3600 }))
        switch ([string]$p.type) {
            'A' { Add-DnsServerResourceRecordA -ZoneName $z -Name $n -IPv4Address (Address $v) -TimeToLive $ttl }
            'AAAA' { Add-DnsServerResourceRecordAAAA -ZoneName $z -Name $n -IPv6Address (Address $v -six) -TimeToLive $ttl }
            'CNAME' { Add-DnsServerResourceRecordCName -ZoneName $z -Name $n -HostNameAlias $v -TimeToLive $ttl }
            'PTR' { Add-DnsServerResourceRecordPtr -ZoneName $z -Name $n -PtrDomainName $v -TimeToLive $ttl }
            'TXT' { Add-DnsServerResourceRecord -ZoneName $z -Name $n -Txt -DescriptiveText $v -TimeToLive $ttl }
            'MX' { $x = $v -split '\s+', 2; if ($x.Count -ne 2) { throw 'mathub:mx' }; Add-DnsServerResourceRecordMX -ZoneName $z -Name $n -Preference ([int]$x[0]) -MailExchange $x[1] -TimeToLive $ttl }
            default { throw 'mathub:unknown' }
        }
    }
    'remove' {
        if ([string]$p.type -notin 'A', 'AAAA', 'CNAME', 'PTR', 'TXT', 'MX') { throw 'mathub:unknown' }
        # exactly the one that was shown: two records may have the same name
        $r = @(Get-DnsServerResourceRecord -ZoneName $z -Name $n -RRType ([string]$p.type) | Where-Object { $d = $_.RecordData; $v -eq $(switch ([string]$p.type) { 'A' { [string]$d.IPv4Address } 'AAAA' { [string]$d.IPv6Address } 'CNAME' { [string]$d.HostNameAlias } 'PTR' { [string]$d.PtrDomainName } 'TXT' { [string]$d.DescriptiveText } 'MX' { "$($d.Preference) $($d.MailExchange)" } }) })
        if ($r.Count -eq 0) { throw 'mathub:not-found' }
        $r[0] | Remove-DnsServerResourceRecord -ZoneName $z -Force
    }
    default { throw 'mathub:unknown' }
}
