$right = switch ([string]$p.right) { 'full' { 'Full' } 'change' { 'Change' } default { 'Read' } }
switch ($p.do) {
    'create' {
        $path = [string]$p.path
        if ($path -notmatch '^[A-Za-z]:\\') { throw 'mathub:path' }
        if (-not (Test-Path -LiteralPath $path)) { $null = New-Item -ItemType Directory -Force -Path $path }
        $null = New-SmbShare -Name ([string]$p.name) -Path $path -FolderEnumerationMode AccessBased
        # Windows gives a new share to everybody: only the one who was asked for stays
        Get-SmbShareAccess -Name ([string]$p.name) | ForEach-Object { $null = Revoke-SmbShareAccess -Name ([string]$p.name) -AccountName $_.AccountName -Force }
        $null = Grant-SmbShareAccess -Name ([string]$p.name) -AccountName ([string]$p.account) -AccessRight $right -Force
    }
    'remove' { Remove-SmbShare -Name ([string]$p.name) -Force }
    'grant' { $null = Grant-SmbShareAccess -Name ([string]$p.name) -AccountName ([string]$p.account) -AccessRight $right -Force }
    'revoke' { $null = Revoke-SmbShareAccess -Name ([string]$p.name) -AccountName ([string]$p.account) -Force }
    'close' { Close-SmbOpenFile -FileId ([uint64][string]$p.id) -Force }
    default { throw 'mathub:unknown' }
}
