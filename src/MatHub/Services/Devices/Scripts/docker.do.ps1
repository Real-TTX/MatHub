$name = [string]$p.name
$root = Join-Path $env:ProgramData 'MatHub Agent\stacks'
# compose runs as SYSTEM: only with a file MatHub keeps, never with one a container names (whoever may start a container could name any)
$own = $name -match '^[a-z0-9][a-z0-9_-]{0,62}$' -and (Test-Path -LiteralPath (StackFile $name))
function Containers { $ids = @(Run $docker @('ps', '-aq', '--filter', "label=com.docker.compose.project=$name") | Where-Object { $_ }); if ($ids.Count -eq 0) { throw 'mathub:not-found' }; $ids }
function Compose([string[]]$arguments) {
    $ErrorActionPreference = 'Continue'
    & $docker compose version *> $null
    if ($LASTEXITCODE -ne 0) { throw 'docker compose is not installed on this device.' }
    $ErrorActionPreference = 'Stop'
    Tell $docker (@('compose', '-p', $name, '-f', (StackFile $name)) + $arguments)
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
        StackIs $docker $name ([string]$p.version)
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
    'stack-start' { if ($own) { Compose @('up', '-d') } else { Tell $docker (@('start') + (Containers)) } }
    'stack-stop' { if ($own) { Compose @('stop') } else { Tell $docker (@('stop') + (Containers)) } }
    'stack-update' { if (-not $own) { throw 'mathub:stack-foreign' }; Compose @('pull', '--ignore-buildable'); Compose @('up', '-d', '--remove-orphans') }
    'stack-remove' {
        if ($own) { Compose @('down', '--remove-orphans'); Remove-Item -LiteralPath (Join-Path $root $name) -Recurse -Force }
        else {
            Tell $docker (@('rm', '-f') + (Containers))
            $nets = @(Run $docker @('network', 'ls', '-q', '--filter', "label=com.docker.compose.project=$name") | Where-Object { $_ })
            if ($nets.Count -gt 0) { Tell $docker (@('network', 'rm') + $nets) }
        }
    }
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
            # into the folder of this run: nobody else can put a file there
            $zip = Join-Path $env:MATHUB_FILES 'docker.zip'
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
