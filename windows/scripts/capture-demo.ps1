param(
    [Parameter(Mandatory)] [string] $Exe,
    [Parameter(Mandatory)] [string] $Output,
    [int] $SettleSeconds = 6
)

# Launches MuteGlow in explicitly simulated demo mode with the glow visible to screen capture
# (--capturable) and saves a full-screen PNG. The result shows the demo window and its simulated
# glow. It is NOT evidence of Microsoft Teams detection: no Teams window is involved.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing

$process = Start-Process -FilePath $Exe -ArgumentList '--demo', '--capturable' -PassThru
try {
    Start-Sleep -Seconds $SettleSeconds
    $bounds = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $bitmap = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
    $bitmap.Save($Output, [System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose()
    $bitmap.Dispose()
    Write-Host "Saved $Output ($($bounds.Width)x$($bounds.Height))"
}
finally {
    if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force }
}
