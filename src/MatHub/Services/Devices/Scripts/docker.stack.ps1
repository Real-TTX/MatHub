$file = StackFile ([string]$p.name)
if (-not (Test-Path -LiteralPath $file)) { throw 'mathub:not-found' }
$data = @{ name = [string]$p.name; compose = [IO.File]::ReadAllText($file); version = StackVersion ([string]$p.name) }
