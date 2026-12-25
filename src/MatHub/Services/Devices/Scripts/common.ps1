$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
# a moment as JSON reads it, null when there is none
function Iso($d) { if ($d -is [datetime] -and $d.Year -gt 1970) { $d.ToUniversalTime().ToString('o') } else { $null } }
# Windows PowerShell hands a quotation mark, and a backslash at the end, to a program as if they were its own: written so that they arrive
function Native([string[]]$arguments) { @($arguments | ForEach-Object { $a = [regex]::Replace($_, '(\\*)"', '$1$1\"'); if ($a -match '\s') { $a = [regex]::Replace($a, '(\\+)$', '$1$1') }; $a }) }
# a line of a program; an empty one of its errors arrives with the name of a class as its text
function Line($l) { if ($l -is [Management.Automation.ErrorRecord]) { [string]$l.Exception.Message } else { [string]$l } }
# a program: its output as lines; an exit code that is not 0 is an error with what it said
function Run([string]$file, [string[]]$arguments) {
    $ErrorActionPreference = 'Continue'
    $arguments = Native $arguments
    $out = & $file @arguments 2>&1 | ForEach-Object { Line $_ }
    if ($LASTEXITCODE -ne 0) { throw ((@($out) | Where-Object { $_ } | Select-Object -Last 6) -join "`n") }
    @($out)
}
# the same for a job: every line goes to the output of the run
function Tell([string]$file, [string[]]$arguments) {
    $ErrorActionPreference = 'Continue'
    $arguments = Native $arguments
    & $file @arguments 2>&1 | ForEach-Object { Write-Output (Line $_) }
    if ($LASTEXITCODE -ne 0) { throw "$([IO.Path]::GetFileName($file)) ended with $LASTEXITCODE" }
}
# an address as a person types it, or none (Windows says it in a way nobody reads)
function Address([string]$text, [switch]$six) {
    $a = $null
    if (-not [Net.IPAddress]::TryParse($text.Trim(), [ref]$a) -or ($six -and [string]$a.AddressFamily -ne 'InterNetworkV6') -or (-not $six -and $text.Trim() -notmatch '^\d+(\.\d+){3}$')) { throw 'mathub:address' }
    [string]$a
}
function Need([string]$module) { if (-not (Get-Module -ListAvailable -Name $module)) { throw 'mathub:module' }; Import-Module $module -DisableNameChecking }
# the stacks MatHub keeps, and which version of its file one has ('' = none)
function StackFile([string]$name) { if ($name -notmatch '^[a-z0-9][a-z0-9_-]{0,62}$') { throw 'mathub:not-found' }; Join-Path $env:ProgramData "MatHub Agent\stacks\$name\compose.yaml" }
function StackVersion([string]$name) { $f = StackFile $name; if (Test-Path -LiteralPath $f) { (Get-FileHash -LiteralPath $f -Algorithm SHA256).Hash.ToLowerInvariant() } else { '' } }
# saved over exactly the version the person had before them: a new stack never takes the place of another, nor an edit that of somebody else's
function StackIs([string]$docker, [string]$name, [string]$version) {
    $now = StackVersion $name
    if ($version) { if ($now -ne $version) { throw 'mathub:changed' } }
    elseif ($now -or @(Run $docker @('ps', '-aq', '--filter', "label=com.docker.compose.project=$name") | Where-Object { $_ }).Count -gt 0) { throw 'mathub:exists' }
}
# only from the places of the installers: SYSTEM starts no program it finds somewhere in the path
function Docker {
    $all = @("$env:ProgramFiles\Docker\Docker\resources\bin\docker.exe", "$env:ProgramFiles\Docker\docker.exe", "$env:SystemRoot\System32\docker.exe")
    $found = $all | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $found) { throw 'mathub:docker-missing' }
    # its helpers for the registries stand beside it
    $env:Path = [IO.Path]::GetDirectoryName($found) + ';' + $env:Path
    if (-not (@([IO.Directory]::GetFiles('\\.\pipe\')) -contains '\\.\pipe\docker_engine')) { throw 'mathub:docker-stopped' }
    $found
}
