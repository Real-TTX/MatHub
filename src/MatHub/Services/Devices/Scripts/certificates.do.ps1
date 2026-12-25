switch ($p.do) {
    'create' {
        $names = @(([string]$p.name) -split '[,;\s]+' | Where-Object { $_ })
        $null = New-SelfSignedCertificate -DnsName $names -CertStoreLocation Cert:\LocalMachine\My -NotAfter (Get-Date).AddDays([int]$p.days) -FriendlyName $names[0]
    }
    'import' {
        $flags = [Security.Cryptography.X509Certificates.X509KeyStorageFlags]'MachineKeySet, PersistKeySet'
        try { $c = New-Object Security.Cryptography.X509Certificates.X509Certificate2 -ArgumentList ([Convert]::FromBase64String([string]$p.file)), ([string]$p.password), $flags } catch { throw 'mathub:certificate-file' }
        if (-not $c.HasPrivateKey) { throw 'mathub:certificate-key' }
        $store = New-Object Security.Cryptography.X509Certificates.X509Store -ArgumentList 'My', 'LocalMachine'
        $store.Open('ReadWrite'); try { $store.Add($c) } finally { $store.Close() }
    }
    'remove' {
        $file = "Cert:\LocalMachine\My\$($p.id)"
        if ([string]$p.id -notmatch '^[0-9A-F]{40}$' -or -not (Test-Path $file)) { throw 'mathub:not-found' }
        Remove-Item $file
    }
    default { throw 'mathub:unknown' }
}
