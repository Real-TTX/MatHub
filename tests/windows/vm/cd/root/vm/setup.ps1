# In the virtual machine of the test: never asleep, and two channels to the test – one as SYSTEM, one as the person who is signed in (restart.mjs says what they run)
powercfg.exe /change standby-timeout-ac 0
powercfg.exe /change monitor-timeout-ac 0
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 99 -RestartInterval (New-TimeSpan -Minutes 1)
$channel = '-NoProfile -ExecutionPolicy Bypass -File C:\vm\channel.ps1'
$ofSystem = New-ScheduledTaskAction -Execute powershell.exe -Argument "$channel system"
# without a window on the desktop of the person (conhost --headless ends at once)
$ofPerson = New-ScheduledTaskAction -Execute wscript.exe -Argument 'C:\vm\hidden.vbs'
Register-ScheduledTask vm-system -Force -Settings $settings -Action $ofSystem -Trigger (New-ScheduledTaskTrigger -AtStartup) -Principal (New-ScheduledTaskPrincipal -UserId SYSTEM -RunLevel Highest)
Register-ScheduledTask vm-person -Force -Settings $settings -Action $ofPerson -Trigger (New-ScheduledTaskTrigger -AtLogOn) -Principal (New-ScheduledTaskPrincipal -GroupId 'BUILTIN\Users')
Start-ScheduledTask vm-system
