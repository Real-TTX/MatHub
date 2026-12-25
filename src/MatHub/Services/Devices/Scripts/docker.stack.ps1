if ([string]$p.name -notmatch '^[a-z0-9][a-z0-9_-]{0,62}$') { throw 'mathub:not-found' }
$file = Join-Path $env:ProgramData "MatHub Agent\stacks\$($p.name)\compose.yaml"
if (-not (Test-Path -LiteralPath $file)) { throw 'mathub:not-found' }
$data = @{ name = [string]$p.name; compose = [IO.File]::ReadAllText($file) }
