# Why the test hears nothing: read from a picture of the screen (Machine.explain)
"copied: $((Get-Content C:\copied.log -Tail 12 -ErrorAction SilentlyContinue) -join ' | ')"
"setup.log: $(Get-Content C:\vm\setup.log -Raw -ErrorAction SilentlyContinue)"
Get-ScheduledTask vm-* | Get-ScheduledTaskInfo | Format-Table TaskName, LastRunTime, LastTaskResult -AutoSize
Get-Content C:\Windows\Setup\State\State.ini, C:\Windows\Panther\UnattendGC\setupact.log -Tail 6 -ErrorAction SilentlyContinue
try { "answer of the test: $((Invoke-WebRequest http://10.0.2.2:4918/next?role=none -UseBasicParsing -TimeoutSec 10).StatusCode)" } catch { "the test: $_" }
