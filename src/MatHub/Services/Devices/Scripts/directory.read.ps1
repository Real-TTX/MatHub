Need 'ActiveDirectory'
$domain = Get-ADDomain
$search = ([string]$p.search).Trim()
$props = 'DisplayName', 'LockedOut', 'Enabled', 'LastLogonDate', 'PasswordExpired', 'mail', 'MemberOf'
if ($p.view -eq 'locked') { $users = @(Search-ADAccount -LockedOut -UsersOnly | Select-Object -First 200 | ForEach-Object { Get-ADUser $_.DistinguishedName -Properties $props }) }
elseif ($p.view -eq 'disabled') { $users = @(Get-ADUser -Filter 'Enabled -eq $false' -Properties $props -ResultSetSize 200) }
elseif ($search) {
    # the signs with a meaning in a filter are written as numbers: a name can never become a filter of its own
    $safe = -join ($search.ToCharArray() | ForEach-Object { if ('\*()'.Contains([string]$_) -or [int]$_ -lt 32) { '\{0:x2}' -f [int]$_ } else { $_ } })
    $users = @(Get-ADUser -LDAPFilter "(&(objectCategory=person)(|(sAMAccountName=*$safe*)(displayName=*$safe*)(mail=*$safe*)))" -Properties $props -ResultSetSize 200)
}
else { $users = @(Get-ADUser -Filter * -Properties $props -ResultSetSize 100) }
$groups = @(Get-ADGroup -Filter * -ResultSetSize 1000 | Sort-Object Name | ForEach-Object { [string]$_.SamAccountName })
$data = @{ domain = [string]$domain.DNSRoot; computers = @(Get-ADComputer -Filter * -ResultSetSize 100000).Count; locked = @(Search-ADAccount -LockedOut -UsersOnly).Count
    groups = $groups
    users = @($users | Sort-Object DisplayName, SamAccountName | ForEach-Object { [pscustomobject]@{ name = [string]$_.SamAccountName; title = $(if ($_.DisplayName) { [string]$_.DisplayName } else { [string]$_.Name }); mail = [string]$_.mail; on = [bool]$_.Enabled; locked = [bool]$_.LockedOut; expired = [bool]$_.PasswordExpired; last = Iso $_.LastLogonDate
        groups = @($_.MemberOf | ForEach-Object { ([string]$_ -split '(?<!\\),')[0] -replace '^CN=', '' -replace '\\(.)', '$1' }) } }) }
