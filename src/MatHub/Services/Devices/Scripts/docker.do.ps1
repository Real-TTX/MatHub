$name = [string]$p.name
$root = Join-Path $env:ProgramData 'MatHub Agent\stacks'
# a stack of MatHub has its file; one somebody else started tells where its files are
function Compose([string[]]$arguments) {
    $ErrorActionPreference = 'Continue'
    & $docker compose version *> $null
    if ($LASTEXITCODE -ne 0) { throw 'docker compose is not installed on this device.' }
    $ErrorActionPreference = 'Stop'
    $file = Join-Path $root "$name\compose.yaml"
    $files = @()
    if (Test-Path -LiteralPath $file) { $files = @('-f', $file) }
    else {
        $where = Run $docker @('ps', '-a', '--filter', "label=com.docker.compose.project=$name", '--format', '{{.Label "com.docker.compose.project.config_files"}}|{{.Label "com.docker.compose.project.working_dir"}}') | Select-Object -First 1
        if ($where) {
            foreach ($f in ([string]$where).Split('|')[0].Split(',')) { if ($f -and (Test-Path -LiteralPath $f)) { $files += @('-f', $f) } }
            $dir = ([string]$where).Split('|')[1]
            if ($files.Count -gt 0 -and $dir) { $files += @('--project-directory', $dir) }
        }
    }
    Tell $docker (@('compose', '-p', $name) + $files + $arguments)
}
if ($p.do -ne 'install') { $docker = Docker }
switch ($p.do) {
    'start' { $null = Run $docker @('start', [string]$p.id) }
    'stop' { $null = Run $docker @('stop', [string]$p.id) }
    'restart' { $null = Run $docker @('restart', [string]$p.id) }
    'remove' { $null = Run $docker @('rm', '-f', [string]$p.id) }
    'image-remove' { $null = Run $docker @('rmi', [string]$p.id) }
    'pull' { Tell $docker @('pull', $name) }
    'prune' { Tell $docker @('image', 'prune', '-a', '-f') }
    'stack-save' {
        $dir = Join-Path $root $name
        if (-not (Test-Path -LiteralPath $root)) {
            # the file may hold passwords: only SYSTEM and the administrators
            $null = New-Item -ItemType Directory -Force -Path $root
            $null = Run "$env:SystemRoot\System32\icacls.exe" @($root, '/inheritance:r', '/grant', '*S-1-5-18:(OI)(CI)F', '/grant', '*S-1-5-32-544:(OI)(CI)F')
        }
        $null = New-Item -ItemType Directory -Force -Path $dir
        $file = Join-Path $dir 'compose.yaml'
        $before = if (Test-Path -LiteralPath $file) { [IO.File]::ReadAllText($file) } else { $null }
        [IO.File]::WriteAllText($file, [string]$p.compose, (New-Object Text.UTF8Encoding $false))
        try { Compose @('config', '--quiet') }
        catch {
            # a file that is wrong does not replace the one that works
            if ($null -ne $before) { [IO.File]::WriteAllText($file, $before, (New-Object Text.UTF8Encoding $false)) } else { Remove-Item -LiteralPath $dir -Recurse -Force }
            throw
        }
        Compose @('up', '-d', '--remove-orphans')
    }
    'stack-start' { Compose @('up', '-d') }
    'stack-stop' { Compose @('stop') }
    'stack-update' { Compose @('pull', '--ignore-buildable'); Compose @('up', '-d', '--remove-orphans') }
    'stack-remove' { Compose @('down', '--remove-orphans'); if (Test-Path -LiteralPath (Join-Path $root $name)) { Remove-Item -LiteralPath (Join-Path $root $name) -Recurse -Force } }
    'install' {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        if ((Get-CimInstance Win32_OperatingSystem).ProductType -eq 1) {
            # a PC gets Docker Desktop; it starts when somebody signs in and opens it for the first time
            $winget = $env:MATHUB_WINGET
            if (-not $winget) { throw 'winget is not available on this device.' }
            Tell $winget @('install', '--id', 'Docker.DockerDesktop', '--exact', '--silent', '--accept-package-agreements', '--accept-source-agreements', '--disable-interactivity')
        }
        else {
            if (-not (Get-WindowsFeature Containers).Installed) {
                Write-Output 'Installing the feature Containers'
                if ([string](Install-WindowsFeature Containers).RestartNeeded -eq 'Yes') { Write-Output 'The device has to restart once; then install Docker again.'; exit 0 }
            }
            $page = Invoke-WebRequest -UseBasicParsing -Uri 'https://download.docker.com/win/static/stable/x86_64/'
            $latest = @([regex]::Matches($page.Content, 'docker-(\d+\.\d+\.\d+)\.zip') | ForEach-Object { [version]$_.Groups[1].Value } | Sort-Object -Unique)[-1]
            Write-Output "Docker Engine $latest"
            $zip = Join-Path $env:TEMP 'docker.zip'
            Invoke-WebRequest -UseBasicParsing -Uri "https://download.docker.com/win/static/stable/x86_64/docker-$latest.zip" -OutFile $zip
            if (Get-Service docker -ErrorAction SilentlyContinue) { Stop-Service docker -Force }
            Expand-Archive -LiteralPath $zip -DestinationPath $env:ProgramFiles -Force
            Remove-Item -LiteralPath $zip
            $plugins = "$env:ProgramFiles\Docker\cli-plugins"
            $null = New-Item -ItemType Directory -Force -Path $plugins
            Write-Output 'Docker Compose'
            Invoke-WebRequest -UseBasicParsing -Uri 'https://github.com/docker/compose/releases/latest/download/docker-compose-windows-x86_64.exe' -OutFile "$plugins\docker-compose.exe"
            if (-not (Get-Service docker -ErrorAction SilentlyContinue)) { Tell "$env:ProgramFiles\Docker\dockerd.exe" @('--register-service') }
            Start-Service docker
            Tell "$env:ProgramFiles\Docker\docker.exe" @('version')
        }
    }
    default { throw 'mathub:unknown' }
}
