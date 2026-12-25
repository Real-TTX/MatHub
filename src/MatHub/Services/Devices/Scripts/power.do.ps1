# a planned restart or shutdown with a word to the people signed in
$how = if ($p.restart) { '/r' } else { '/s' }
Tell "$env:SystemRoot\System32\shutdown.exe" @($how, '/t', [string][int]$p.seconds, '/d', 'p:0:0', '/c', [string]$p.text)
Write-Output $p.text
