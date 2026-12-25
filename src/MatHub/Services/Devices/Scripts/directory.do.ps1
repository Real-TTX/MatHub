Need 'ActiveDirectory'
$user = Get-ADUser -Identity ([string]$p.name)
switch ($p.do) {
    'unlock' { Unlock-ADAccount -Identity $user }
    'enable' { Enable-ADAccount -Identity $user }
    'disable' { Disable-ADAccount -Identity $user }
    'password' {
        Set-ADAccountPassword -Identity $user -Reset -NewPassword (ConvertTo-SecureString ([string]$p.password) -AsPlainText -Force)
        Set-ADUser -Identity $user -ChangePasswordAtLogon $true
        Unlock-ADAccount -Identity $user
    }
    'group-add' { Add-ADGroupMember -Identity ([string]$p.group) -Members $user }
    'group-remove' { Remove-ADGroupMember -Identity ([string]$p.group) -Members $user -Confirm:$false }
    default { throw 'mathub:unknown' }
}
