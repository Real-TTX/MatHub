$docker = Docker
$ErrorActionPreference = 'Continue'
$text = (& $docker logs --timestamps --tail 300 ([string]$p.id) 2>&1 | ForEach-Object { [string]$_ }) -join "`n"
$data = @{ text = [string]$text }
