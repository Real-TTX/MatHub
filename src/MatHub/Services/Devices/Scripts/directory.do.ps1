Need 'ActiveDirectory'
$user = Get-ADUser -Identity ([string]$p.name)
switch ($p.do) {
    'unlock' { Unlock-ADAccount -Identity $user }
    'enable' { Enable-ADAccount -Identity $user }
    'disable' { Disable-ADAccount -Identity $user }
    'password' {
        # a password the rules of the domain refuse comes as "an error processing the operation": the plain kinds of error mean that, the others say what they are
        try { Set-ADAccountPassword -Identity $user -Reset -NewPassword (ConvertTo-SecureString ([string]$p.password) -AsPlainText -Force) }
        catch { if ($_.Exception.GetType().Name -in 'ADException', 'ADPasswordComplexityException') { throw 'mathub:weak' }; throw }
        Set-ADUser -Identity $user -ChangePasswordAtLogon $true
        Unlock-ADAccount -Identity $user
    }
    'group-add' { Add-ADGroupMember -Identity ([string]$p.group) -Members $user }
    'group-remove' { Remove-ADGroupMember -Identity ([string]$p.group) -Members $user -Confirm:$false }
    default { throw 'mathub:unknown' }
}
