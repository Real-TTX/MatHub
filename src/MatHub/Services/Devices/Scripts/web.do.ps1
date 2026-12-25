Need 'WebAdministration'
$name = [string]$p.name
function Site { if (-not (Get-ChildItem IIS:\Sites | Where-Object { $_.name -eq $name })) { throw 'mathub:not-found' } }
switch ($p.do) {
    'site-start' { Site; Start-Website -Name $name }
    'site-stop' { Site; Stop-Website -Name $name }
    'pool-start' { Start-WebAppPool -Name $name }
    'pool-stop' { Stop-WebAppPool -Name $name }
    'pool-recycle' { Restart-WebAppPool -Name $name }
    'site-remove' {
        Site; Remove-Website -Name $name
        # the pool made with the site goes too when nothing else uses it; the files stay
        if ((Test-Path "IIS:\AppPools\$name") -and @(Get-ChildItem IIS:\Sites | Where-Object { $_.applicationPool -eq $name }).Count -eq 0) { Remove-WebAppPool -Name $name }
    }
    'site-create' {
        $path = [string]$p.path
        if ($path -notmatch '^[A-Za-z]:\\') { throw 'mathub:path' }
        if ($name -match '[\\/?;:@&=+$,|"<>*\[\]'']') { throw 'mathub:name' }
        if (Get-ChildItem IIS:\Sites | Where-Object { $_.name -eq $name }) { throw 'mathub:exists' }
        if (-not (Test-Path -LiteralPath $path)) { $null = New-Item -ItemType Directory -Force -Path $path }
        if (-not (Test-Path "IIS:\AppPools\$name")) { $null = New-WebAppPool -Name $name }
        $more = @{}; if ($p.host) { $more.HostHeader = [string]$p.host }
        # the first site of an empty IIS needs its number, else the cmdlet fails
        $id = 1 + [int](Get-ChildItem IIS:\Sites | ForEach-Object { $_.id } | Measure-Object -Maximum).Maximum
        $null = New-Website -Name $name -Id $id -PhysicalPath $path -Port ([int]$p.port) -ApplicationPool $name -Ssl:([bool]$p.certificate) @more
        if ($p.certificate) {
            $binding = Get-WebBinding -Name $name -Protocol https
            if ($p.host) { Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter "system.applicationHost/sites/site[@name='$name']/bindings/binding[@protocol='https']" -Name sslFlags -Value 1; $binding = Get-WebBinding -Name $name -Protocol https }
            $binding.AddSslCertificate([string]$p.certificate, 'My')
        }
        Start-Website -Name $name
    }
    default { throw 'mathub:unknown' }
}
