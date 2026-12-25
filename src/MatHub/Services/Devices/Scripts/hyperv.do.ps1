Need 'Hyper-V'
function Machine { $vm = Get-VM -Id ([guid][string]$p.id) -ErrorAction SilentlyContinue; if (-not $vm) { throw 'mathub:not-found' }; $vm }
function Checkpoint { $c = Get-VM | Get-VMSnapshot | Where-Object { [string]$_.Id -eq [string]$p.id }; if (-not $c) { throw 'mathub:not-found' }; $c }
function Keyboard([string]$method, $values) {
    $vm = Get-CimInstance -Namespace 'root\virtualization\v2' -ClassName Msvm_ComputerSystem -Filter "Name='$([guid][string]$p.id)'"
    if (-not $vm) { throw 'mathub:not-found' }
    $keys = Get-CimAssociatedInstance -InputObject $vm -ResultClassName Msvm_Keyboard | Select-Object -First 1
    if (-not $keys) { throw 'mathub:vm-off' }
    $r = Invoke-CimMethod -InputObject $keys -MethodName $method -Arguments $values
    if ($r.ReturnValue -ne 0) { throw 'mathub:vm-screen' }
}
switch ($p.do) {
    'start' { Machine | Start-VM }
    'shutdown' { Machine | Stop-VM -Force }
    'off' { Machine | Stop-VM -TurnOff -Force }
    'restart' { Machine | Restart-VM -Force }
    'save' { Machine | Save-VM }
    'checkpoint' {
        $label = [string]$p.label; if (-not $label) { $label = 'MatHub ' + (Get-Date -Format 'yyyy-MM-dd HH:mm') }
        Machine | Checkpoint-VM -SnapshotName $label
    }
    'revert' { Checkpoint | Restore-VMSnapshot -Confirm:$false }
    'type' { Keyboard 'TypeText' @{ asciiText = [string]$p.text } }
    'key' { Keyboard 'TypeKey' @{ keyCode = [uint32]$p.code } }
    'secure' { Keyboard 'TypeCtrlAltDel' @{} }
    'checkpoint-remove' { Checkpoint | Remove-VMSnapshot -Confirm:$false }
    'remove' {
        # the machine goes, its disks stay: nobody loses data with one click
        $vm = Machine
        if ([string]$vm.State -ne 'Off') { throw 'mathub:vm-running' }
        $vm | Remove-VM -Force
    }
    'create' {
        $name = [string]$p.name
        if (Get-VM -Name $name -ErrorAction SilentlyContinue) { throw 'A virtual machine with this name is there already.' }
        $disk = Join-Path (Get-VMHost).VirtualHardDiskPath ("$name.vhdx" -replace '[\\/:*?"<>|]', '_')
        if (Test-Path -LiteralPath $disk) { throw "The disk $disk is there already." }
        $more = @{}; if ($p.switch) { $more.SwitchName = [string]$p.switch }
        $vm = New-VM -Name $name -Generation 2 -MemoryStartupBytes ([int64][double]$p.memory * 1GB) -NewVHDPath $disk -NewVHDSizeBytes ([int64][double]$p.disk * 1GB) @more
        Set-VM -VM $vm -ProcessorCount ([int]$p.processors) -AutomaticStopAction ShutDown
        if ($p.iso) {
            if (-not (Test-Path -LiteralPath ([string]$p.iso))) { throw "The file $($p.iso) is not there." }
            $dvd = Add-VMDvdDrive -VM $vm -Path ([string]$p.iso) -Passthru
            Set-VMFirmware -VM $vm -FirstBootDevice $dvd
        }
        Write-Output "$name is there ($disk)."
        Start-VM -VM $vm
    }
    default { throw 'mathub:unknown' }
}
