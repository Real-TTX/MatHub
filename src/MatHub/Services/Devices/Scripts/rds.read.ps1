# sign-ins (every session host), collections (a connection broker), licences (a licence server): what of it is here
$drain = 0; $v = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server').TSServerDrainMode; if ($null -ne $v) { $drain = [int]$v }
$collections = @()
if ((Get-WindowsFeature RDS-Connection-Broker).Installed) {
    try {
        Import-Module RemoteDesktop -DisableNameChecking
        $collections = @(Get-RDSessionCollection -ErrorAction Stop | ForEach-Object { $c = $_; [pscustomobject]@{ name = [string]$c.CollectionName; text = [string]$c.CollectionDescription; hosts = @(Get-RDSessionHost -CollectionName $c.CollectionName | ForEach-Object { [string]$_.SessionHost }); apps = @(Get-RDRemoteApp -CollectionName $c.CollectionName -ErrorAction SilentlyContinue | ForEach-Object { [string]$_.DisplayName }) } })
    } catch { }
}
$licences = @()
try { $licences = @(Get-CimInstance Win32_TSLicenseKeyPack -ErrorAction Stop | Where-Object { $_.TotalLicenses -gt 0 -and $_.KeyPackType -ne 4 } | ForEach-Object { [pscustomobject]@{ name = [string]$_.ProductVersion; perUser = ($_.ProductType -eq 1); total = [int]$_.TotalLicenses; used = [int]$_.IssuedLicenses } }) } catch { }
$left = $null; $mode = $null
try { $t = Get-CimInstance -Namespace root/cimv2/TerminalServices -ClassName Win32_TerminalServiceSetting -ErrorAction Stop; $mode = [int]$t.LicensingType; $g = Invoke-CimMethod -InputObject $t -MethodName GetGracePeriodDays -ErrorAction Stop; $left = [int]$g.DaysLeft } catch { }
$data = @{ host = [bool](Get-WindowsFeature RDS-RD-Server).Installed; broker = [bool](Get-WindowsFeature RDS-Connection-Broker).Installed; licensing = [bool](Get-WindowsFeature RDS-Licensing).Installed; allowed = ($drain -eq 0); collections = $collections; licences = $licences; mode = $mode; daysLeft = $left }
