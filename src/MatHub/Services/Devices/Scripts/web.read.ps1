Need 'WebAdministration'
$sites = @(Get-ChildItem IIS:\Sites | Sort-Object name | ForEach-Object {
    $s = $_
    $bindings = @($s.bindings.Collection | ForEach-Object { $x = ([string]$_.bindingInformation) -split ':'; [pscustomobject]@{ protocol = [string]$_.protocol; port = $(if ($x.Count -ge 2) { [string]$x[-2] } else { '' }); host = $(if ($x.Count -ge 1) { [string]$x[-1] } else { '' }) } })
    [pscustomobject]@{ name = [string]$s.name; state = [string]$s.state; path = [Environment]::ExpandEnvironmentVariables([string]$s.physicalPath); pool = [string]$s.applicationPool; bindings = $bindings }
})
$pools = @(Get-ChildItem IIS:\AppPools | Sort-Object Name | ForEach-Object { [pscustomobject]@{ name = [string]$_.Name; state = [string]$_.state; runtime = [string]$_.managedRuntimeVersion } })
$data = @{ sites = $sites; pools = $pools }
