# Asks the test for the next script, runs it, sends back what it said. Only in the virtual machine of the test (10.0.2.2 = the machine it runs on).
param([string]$Role)
$ProgressPreference = 'SilentlyContinue'
$base = 'http://10.0.2.2:4918'
while ($true) {
    try { $next = Invoke-RestMethod "$base/next?role=$Role" -TimeoutSec 10 } catch { Start-Sleep 2; continue }
    if (-not $next.id) { Start-Sleep -Milliseconds 500; continue }
    $ok = $true
    try { $said = & ([scriptblock]::Create($next.script)) 2>&1 | Out-String -Width 4000 } catch { $ok = $false; $said = "$_ $($_.ScriptStackTrace)" }
    $body = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json @{ id = $next.id; ok = $ok; said = [string]$said } -Compress))
    foreach ($i in 1..5) { try { Invoke-RestMethod "$base/said" -Method Post -Body $body -ContentType 'application/json' -TimeoutSec 20 | Out-Null; break } catch { Start-Sleep 2 } }
}
