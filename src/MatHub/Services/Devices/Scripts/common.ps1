$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
# a moment as JSON reads it, null when there is none
function Iso($d) { if ($d -is [datetime] -and $d.Year -gt 1970) { $d.ToUniversalTime().ToString('o') } else { $null } }
# Windows PowerShell hands a quotation mark, and a backslash at the end, to a program as if they were its own: written so that they arrive
function Native([string[]]$arguments) { @($arguments | ForEach-Object { $a = [regex]::Replace($_, '(\\*)"', '$1$1\"'); if ($a -match '\s') { $a = [regex]::Replace($a, '(\\+)$', '$1$1') }; $a }) }
# a program: its output as lines; an exit code that is not 0 is an error with what it said
function Run([string]$file, [string[]]$arguments) {
    $ErrorActionPreference = 'Continue'
    $arguments = Native $arguments
    $out = & $file @arguments 2>&1 | ForEach-Object { [string]$_ }
    if ($LASTEXITCODE -ne 0) { throw ((@($out) | Select-Object -Last 6) -join "`n") }
    @($out)
}
# the same for a job: every line goes to the output of the run
function Tell([string]$file, [string[]]$arguments) {
    $ErrorActionPreference = 'Continue'
    $arguments = Native $arguments
    & $file @arguments 2>&1 | ForEach-Object { Write-Output ([string]$_) }
    if ($LASTEXITCODE -ne 0) { throw "$([IO.Path]::GetFileName($file)) ended with $LASTEXITCODE" }
}
# an address as a person types it, or none (Windows says it in a way nobody reads)
function Address([string]$text, [switch]$six) {
    $a = $null
    if (-not [Net.IPAddress]::TryParse($text.Trim(), [ref]$a) -or ($six -and [string]$a.AddressFamily -ne 'InterNetworkV6') -or (-not $six -and $text.Trim() -notmatch '^\d+(\.\d+){3}$')) { throw 'mathub:address' }
    [string]$a
}
function Need([string]$module) { if (-not (Get-Module -ListAvailable -Name $module)) { throw 'mathub:module' }; Import-Module $module -DisableNameChecking }
function Docker {
    $all = @("$env:ProgramFiles\Docker\Docker\resources\bin\docker.exe", "$env:ProgramFiles\Docker\docker.exe", "$env:SystemRoot\System32\docker.exe")
    $found = $all | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $found) { $found = (Get-Command docker.exe -ErrorAction SilentlyContinue).Source }
    if (-not $found) { throw 'mathub:docker-missing' }
    # its helpers for the registries stand beside it
    $env:Path = [IO.Path]::GetDirectoryName($found) + ';' + $env:Path
    if (-not (@([IO.Directory]::GetFiles('\\.\pipe\')) -contains '\\.\pipe\docker_engine')) { throw 'mathub:docker-stopped' }
    $found
}
