$open = @(Get-SmbOpenFile -ErrorAction SilentlyContinue)
$shares = @(Get-SmbShare -Special $false | Where-Object { $_.Name -notin 'print$', 'NETLOGON', 'SYSVOL' } | Sort-Object Name | ForEach-Object {
    $s = $_
    [pscustomobject]@{ name = [string]$s.Name; path = [string]$s.Path; text = [string]$s.Description
        access = @(Get-SmbShareAccess -Name $s.Name | ForEach-Object { [pscustomobject]@{ account = [string]$_.AccountName; right = ([string]$_.AccessRight).ToLowerInvariant(); denied = ([string]$_.AccessControlType -eq 'Deny') } }) }
})
$files = @($open | Select-Object -First 200 | ForEach-Object { [pscustomobject]@{ id = [string]$_.FileId; path = [string]$_.Path; user = [string]$_.ClientUserName; computer = [string]$_.ClientComputerName } })
$data = @{ shares = $shares; files = $files }
