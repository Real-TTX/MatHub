Need 'Hyper-V'
$h = Get-VMHost
$os = Get-CimInstance Win32_OperatingSystem
$paths = @($h.VirtualHardDiskPath, $h.VirtualMachinePath)
$drive = ([string]$h.VirtualHardDiskPath)
$volume = if ($drive -match '^([A-Za-z]:)') { Get-CimInstance Win32_LogicalDisk -Filter "DeviceID='$($Matches[1])'" } else { $null }
$kvp = @{}
try {
    Get-CimInstance -Namespace root/virtualization/v2 -ClassName Msvm_KvpExchangeComponent | ForEach-Object {
        $id = $_.SystemName
        foreach ($item in @($_.GuestIntrinsicExchangeItems)) { $x = [xml]$item; $n = ($x.INSTANCE.PROPERTY | Where-Object { $_.NAME -eq 'Name' }).VALUE; if ($n -eq 'OSName') { $kvp[$id] = [string]($x.INSTANCE.PROPERTY | Where-Object { $_.NAME -eq 'Data' }).VALUE } }
    }
} catch { }
$checkpoints = @(Get-VM | Get-VMSnapshot -ErrorAction SilentlyContinue | Sort-Object CreationTime -Descending | ForEach-Object { [pscustomobject]@{ id = [string]$_.Id; name = [string]$_.Name; machine = [string]$_.VMName; machineId = [string]$_.VMId; created = Iso $_.CreationTime } })
$machines = @(Get-VM | Sort-Object Name | ForEach-Object {
    $vm = $_; $size = 0
    foreach ($d in @($vm.HardDrives)) { if ($d.Path) { try { $size += [int64](Get-VHD -Path $d.Path -ErrorAction Stop).Size } catch { } } }
    [pscustomobject]@{ id = [string]$vm.Id; name = [string]$vm.Name; state = [string]$vm.State; cpu = [int]$vm.CPUUsage; processors = [int]$vm.ProcessorCount
        memory = $(if ($vm.MemoryAssigned -gt 0) { [int64]$vm.MemoryAssigned } else { [int64]$vm.MemoryStartup }); disk = [int64]$size; generation = [int]$vm.Generation
        system = $kvp[[string]$vm.Id]; checkpoints = @($checkpoints | Where-Object { $_.machineId -eq [string]$vm.Id }).Count; uptime = [int]$vm.Uptime.TotalMinutes }
})
$switches = @(Get-VMSwitch | Sort-Object Name | ForEach-Object { $s = $_; [pscustomobject]@{ name = [string]$s.Name; type = [string]$s.SwitchType; machines = @(Get-VM | Get-VMNetworkAdapter | Where-Object { $_.SwitchName -eq $s.Name }).Count } })
$isos = @()
$data = @{ processors = [int]$h.LogicalProcessorCount; memory = [int64]$h.MemoryCapacity; memoryFree = [int64]$os.FreePhysicalMemory * 1024; drive = $(if ($volume) { [string]$volume.DeviceID } else { $null })
    diskTotal = $(if ($volume) { [int64]$volume.Size } else { 0 }); diskFree = $(if ($volume) { [int64]$volume.FreeSpace } else { 0 }); machines = $machines; checkpoints = $checkpoints; switches = $switches }
