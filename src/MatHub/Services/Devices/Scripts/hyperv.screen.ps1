# the picture of a virtual machine, from Hyper-V itself: nothing has to run in the machine
Need 'Hyper-V'
$ns = 'root\virtualization\v2'
$vm = Get-CimInstance -Namespace $ns -ClassName Msvm_ComputerSystem -Filter "Name='$([guid][string]$p.id)'"
if (-not $vm) { throw 'mathub:not-found' }
if ($vm.EnabledState -ne 2) { throw 'mathub:vm-off' }
$video = Get-CimAssociatedInstance -InputObject $vm -ResultClassName Msvm_VideoHead | Select-Object -First 1
$w = 1024; $h = 768
if ($video.CurrentHorizontalResolution -gt 0) { $w = [int]$video.CurrentHorizontalResolution; $h = [int]$video.CurrentVerticalResolution }
if ($w -gt 1280) { $h = [int]($h * 1280 / $w); $w = 1280 }
$settings = Get-CimAssociatedInstance -InputObject $vm -ResultClassName Msvm_VirtualSystemSettingData | Where-Object { $_.VirtualSystemType -eq 'Microsoft:Hyper-V:System:Realized' } | Select-Object -First 1
$service = Get-CimInstance -Namespace $ns -ClassName Msvm_VirtualSystemManagementService
$r = Invoke-CimMethod -InputObject $service -MethodName GetVirtualSystemThumbnailImage -Arguments @{ TargetSystem = [Microsoft.Management.Infrastructure.CimInstance]$settings; WidthPixels = [uint16]$w; HeightPixels = [uint16]$h }
if ($r.ReturnValue -ne 0 -or -not $r.ImageData) { throw 'mathub:vm-screen' }
Add-Type -AssemblyName System.Drawing
$bitmap = New-Object Drawing.Bitmap $w, $h, ([Drawing.Imaging.PixelFormat]::Format16bppRgb565)
$lock = $bitmap.LockBits((New-Object Drawing.Rectangle 0, 0, $w, $h), 'WriteOnly', $bitmap.PixelFormat)
$bytes = [byte[]]$r.ImageData
for ($y = 0; $y -lt $h; $y++) { [Runtime.InteropServices.Marshal]::Copy($bytes, $y * $w * 2, [IntPtr]::Add($lock.Scan0, $y * $lock.Stride), $w * 2) }
$bitmap.UnlockBits($lock)
$memory = New-Object IO.MemoryStream
$bitmap.Save($memory, [Drawing.Imaging.ImageFormat]::Png)
$data = @{ image = [Convert]::ToBase64String($memory.ToArray()); width = $w; height = $h }
