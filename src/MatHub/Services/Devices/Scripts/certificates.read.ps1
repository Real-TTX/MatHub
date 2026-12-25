$data = @{ items = @(Get-ChildItem Cert:\LocalMachine\My | Sort-Object NotAfter | ForEach-Object {
    [pscustomobject]@{ id = [string]$_.Thumbprint; name = $(if ($_.FriendlyName) { [string]$_.FriendlyName } else { [string]$_.GetNameInfo('SimpleName', $false) }); subject = [string]$_.Subject; issuer = [string]$_.GetNameInfo('SimpleName', $true)
        until = Iso $_.NotAfter; names = @($_.DnsNameList | ForEach-Object { [string]$_.Unicode } | Where-Object { $_ }); key = [bool]$_.HasPrivateKey; own = ($_.Subject -eq $_.Issuer) }
}) }
