param(
    [string]$Exe = "$PSScriptRoot/../dist/win-x64/VelarBrowser.exe",
    [string]$Output = "$PSScriptRoot/../pc/ui-window.png",
    [int]$DelaySeconds = 9
)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$process = Start-Process -FilePath $Exe -PassThru
Start-Sleep -Seconds $DelaySeconds
$bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$bitmap = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
$graphics = [System.Drawing.Graphics]::FromImage($bitmap)
$graphics.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
$bitmap.Save($Output, [System.Drawing.Imaging.ImageFormat]::Png)
$graphics.Dispose()
$bitmap.Dispose()
$process.CloseMainWindow() | Out-Null
Start-Sleep -Seconds 3
if (-not $process.HasExited) { $process.Kill() }
Write-Output "captured $Output"
