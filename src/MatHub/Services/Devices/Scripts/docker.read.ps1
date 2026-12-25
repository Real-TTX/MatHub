$docker = Docker
$info = (Run $docker @('info', '--format', '{{json .}}') | Where-Object { $_.StartsWith('{') } | Select-Object -Last 1) | ConvertFrom-Json
$labels = '{{.ID}}|{{.Names}}|{{.Image}}|{{.State}}|{{.Status}}|{{.Label "com.docker.compose.project"}}|{{.Label "com.docker.compose.service"}}|{{.Ports}}'
$load = @{}
try { Run $docker @('stats', '--no-stream', '--format', '{{.ID}}|{{.CPUPerc}}|{{.MemUsage}}') | ForEach-Object { $x = $_.Split('|'); if ($x.Count -eq 3) { $load[$x[0]] = $x } } } catch { }
$containers = @(Run $docker @('ps', '-a', '--format', $labels) | Where-Object { $_.Contains('|') } | ForEach-Object {
    $x = $_.Split('|'); $l = $load[$x[0]]
    $ports = @([regex]::Matches($x[7], ':(\d+)->') | ForEach-Object { [int]$_.Groups[1].Value } | Sort-Object -Unique)
    [pscustomobject]@{ id = $x[0]; name = $x[1]; image = $x[2]; state = $x[3]; status = $x[4]; stack = $x[5]; service = $x[6]; ports = $ports
        cpu = $(if ($l) { $l[1] } else { $null }); memory = $(if ($l) { $l[2].Split('/')[0].Trim() } else { $null }) }
})
$used = @{}
$containers | ForEach-Object { $used[$_.image] = $true }
$images = @(Run $docker @('images', '--format', '{{.ID}}|{{.Repository}}|{{.Tag}}|{{.Size}}|{{.CreatedSince}}') | Where-Object { $_.Contains('|') } | ForEach-Object {
    $x = $_.Split('|'); $name = if ($x[2] -eq '<none>') { $x[1] } else { "$($x[1]):$($x[2])" }
    [pscustomobject]@{ id = $x[0]; name = $name; size = $x[3]; created = $x[4]; used = [bool]($used[$name] -or $used[$x[1]] -or $used[$x[0]]) }
})
$volumes = @(Run $docker @('volume', 'ls', '-q') | Where-Object { $_ })
$own = Join-Path $env:ProgramData 'MatHub Agent\stacks'
$kept = @(if (Test-Path -LiteralPath $own) { Get-ChildItem -LiteralPath $own -Directory | ForEach-Object { $_.Name } })
$data = @{ version = [string]$info.ServerVersion; platform = [string]$info.OSType; system = [string]$info.OperatingSystem; containers = $containers; images = $images; volumes = $volumes.Count; own = $kept }
