# In the virtual machine of the test: never asleep, and two channels to the test – one as SYSTEM, one as the person who is signed in (restart.mjs says what they run)
powercfg.exe /change standby-timeout-ac 0
powercfg.exe /change monitor-timeout-ac 0
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 99 -RestartInterval (New-TimeSpan -Minutes 1)
function Get-Channel($Role) { New-ScheduledTaskAction -Execute conhost.exe -Argument "--headless powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\vm\channel.ps1 $Role" }
Register-ScheduledTask vm-system -Force -Settings $settings -Action (Get-Channel system) -Trigger (New-ScheduledTaskTrigger -AtStartup) -Principal (New-ScheduledTaskPrincipal -UserId SYSTEM -RunLevel Highest)
Register-ScheduledTask vm-person -Force -Settings $settings -Action (Get-Channel person) -Trigger (New-ScheduledTaskTrigger -AtLogOn) -Principal (New-ScheduledTaskPrincipal -GroupId 'BUILTIN\Users')
Start-ScheduledTask vm-system
