param(
  [string]$OutSuffix = ''
)

$ErrorActionPreference = 'Stop'

# Build 「智境桌面 (AgentDesk)」 from source with the .NET Framework C# compiler that
# ships with Windows. Works with both Windows PowerShell 5.1 and PowerShell 7.
$root = $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
  $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $compiler)) {
  throw 'Could not find the .NET Framework C# compiler (csc.exe).'
}

# Generate a crisp multi-resolution app.ico matching icon.svg (dual virtual desktop emblem).
$icoPath = Join-Path $root 'app.ico'
function New-AppIcon {
  param([string]$OutputPath)
  Add-Type -AssemblyName System.Drawing
  $sizes = @(16, 24, 32, 48, 64, 256)
  $pngBuffers = New-Object System.Collections.Generic.List[byte[]]

  foreach ($sz in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap($sz, $sz, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $scale = [float]$sz / 36.0
    $g.ScaleTransform($scale, $scale)

    # Helper for rounded rectangle GraphicsPath
    function New-RoundRectPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
      $p = New-Object System.Drawing.Drawing2D.GraphicsPath
      $d = $r * 2.0
      $p.AddArc($x, $y, $d, $d, 180, 90)
      $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
      $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
      $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
      $p.CloseFigure()
      return $p
    }

    # Back desktop frame (soft blue translucent fill + steel-blue border)
    $backPath = New-RoundRectPath 2.5 4.0 22.0 17.0 3.0
    $backFill = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(235, 224, 236, 255))
    $backPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 92, 133, 214), [math]::Max(1.8, 2.0))
    $g.FillPath($backFill, $backPath)
    $g.DrawPath($backPen, $backPath)

    # Subtle drop shadow behind front desktop
    $shadowPath = New-RoundRectPath 11.5 14.5 22.0 17.0 3.0
    $shadowBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(50, 18, 42, 92))
    $g.FillPath($shadowBrush, $shadowPath)

    # Front desktop frame (crisp white card + deep royal blue border + top bar)
    $frontPath = New-RoundRectPath 10.5 13.0 22.5 17.5 3.0
    $frontFill = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $frontPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 34, 92, 204), [math]::Max(2.0, 2.2))
    $g.FillPath($frontFill, $frontPath)

    # Title strip inside front window
    $barBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 34, 92, 204))
    $barPath = New-RoundRectPath 10.5 13.0 22.5 5.2 2.5
    $g.FillPath($barBrush, $barPath)
    $g.FillRectangle($barBrush, [float]10.5, [float]15.5, [float]22.5, [float]2.8)
    $g.DrawPath($frontPen, $frontPath)

    # Accent content lines inside front desktop
    $linePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 45, 95, 184), 2.1)
    $linePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $linePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawLine($linePen, [float]15.0, [float]22.2, [float]27.5, [float]22.2)
    $g.DrawLine($linePen, [float]15.0, [float]26.0, [float]23.0, [float]26.0)

    # Tiny window dot on title bar
    $dotBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(230, 255, 255, 255))
    $g.FillEllipse($dotBrush, [float]13.5, [float]14.6, [float]2.0, [float]2.0)
    $g.FillEllipse($dotBrush, [float]16.8, [float]14.6, [float]2.0, [float]2.0)

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngBuffers.Add($ms.ToArray())

    $ms.Dispose(); $dotBrush.Dispose(); $linePen.Dispose(); $barPath.Dispose(); $barBrush.Dispose()
    $frontPen.Dispose(); $frontFill.Dispose(); $frontPath.Dispose()
    $shadowBrush.Dispose(); $shadowPath.Dispose()
    $backPen.Dispose(); $backFill.Dispose(); $backPath.Dispose()
    $g.Dispose(); $bmp.Dispose()
  }

  # Write ICO container with PNG payloads (supported on Vista/7/10/11)
  $fs = New-Object System.IO.FileStream($OutputPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
  $bw = New-Object System.IO.BinaryWriter($fs)
  try {
    $count = $sizes.Count
    $bw.Write([UInt16]0)      # Reserved
    $bw.Write([UInt16]1)      # Type: Icon
    $bw.Write([UInt16]$count) # Image count

    $offset = 6 + ($count * 16)
    for ($i = 0; $i -lt $count; $i++) {
      $sz = $sizes[$i]
      $data = $pngBuffers[$i]
      $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
      $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
      $bw.Write([byte]0) # Color palette
      $bw.Write([byte]0) # Reserved
      $bw.Write([UInt16]1)  # Color planes
      $bw.Write([UInt16]32) # Bits per pixel
      $bw.Write([UInt32]$data.Length)
      $bw.Write([UInt32]$offset)
      $offset += $data.Length
    }
    for ($i = 0; $i -lt $count; $i++) {
      $bw.Write($pngBuffers[$i])
    }
  } finally {
    $bw.Dispose()
    $fs.Dispose()
  }
}

New-AppIcon -OutputPath $icoPath
Write-Host ("Generated icon: {0} ({1} bytes)" -f $icoPath, (Get-Item -LiteralPath $icoPath).Length)

$manifestPath = Join-Path $root 'app.manifest'
$manifestArg = if (Test-Path -LiteralPath $manifestPath) { "/win32manifest:$manifestPath" } else { $null }

$hostOut    = Join-Path $root ("ChildDesktopHost{0}.exe" -f $OutSuffix)
$appOut     = Join-Path $root ("DSHVirtualDesktop{0}.exe" -f $OutSuffix)
$browserOut = Join-Path $root ("VDBrowser{0}.exe" -f $OutSuffix)
$startupOut = Join-Path $root ("SessionStartup{0}.exe" -f $OutSuffix)

$commonArgs = @(
  '/nologo', '/target:winexe', '/optimize+', '/platform:anycpu', '/codepage:65001',
  ("/win32icon:{0}" -f $icoPath),
  '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Web.Extensions.dll'
)
if ($manifestArg) { $commonArgs += $manifestArg }

# 1) The RDP ActiveX host.
& $compiler @commonArgs ("/out:{0}" -f $hostOut) (Join-Path $root 'src\ChildDesktopHost.cs')
if ($LASTEXITCODE -ne 0) { throw "ChildDesktopHost build failed (exit $LASTEXITCODE)" }

# 2) The standalone launcher / tray application.
& $compiler @commonArgs ("/out:{0}" -f $appOut) (Join-Path $root 'src\DSHVirtualDesktop.cs')
if ($LASTEXITCODE -ne 0) { throw "DSHVirtualDesktop build failed (exit $LASTEXITCODE)" }

# 3) The isolated browser launcher for AI / virtual desktop sessions.
& $compiler @commonArgs ("/out:{0}" -f $browserOut) (Join-Path $root 'src\VDBrowser.cs')
if ($LASTEXITCODE -ne 0) { throw "VDBrowser build failed (exit $LASTEXITCODE)" }

# 4) The session-aware startup dispatcher (Main Desktop vs Virtual Desktop).
& $compiler @commonArgs ("/out:{0}" -f $startupOut) (Join-Path $root 'src\SessionStartup.cs')
if ($LASTEXITCODE -ne 0) { throw "SessionStartup build failed (exit $LASTEXITCODE)" }

Write-Host ("Built: {0} ({1} bytes)" -f $appOut, (Get-Item -LiteralPath $appOut).Length)
Write-Host ("Built: {0} ({1} bytes)" -f $hostOut, (Get-Item -LiteralPath $hostOut).Length)
Write-Host ("Built: {0} ({1} bytes)" -f $browserOut, (Get-Item -LiteralPath $browserOut).Length)
Write-Host ("Built: {0} ({1} bytes)" -f $startupOut, (Get-Item -LiteralPath $startupOut).Length)

# Notify Explorer to refresh icon cache for desktop / Start Menu shortcuts
if ([string]::IsNullOrEmpty($OutSuffix)) {
  try {
    Add-Type -Namespace Win32Shell -Name Notify -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("shell32.dll")]
public static extern void SHChangeNotify(int wEventId, int uFlags, System.IntPtr dwItem1, System.IntPtr dwItem2);
'@
    [Win32Shell.Notify]::SHChangeNotify(0x08000000, 0x0000, [IntPtr]::Zero, [IntPtr]::Zero)
  } catch {}
}
