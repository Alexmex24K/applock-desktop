<#
    Generates src/AppLock.App/Assets/applock.ico from code.

    Why generate instead of shipping a binary: the repository stays text-only and reviewable, and
    the icon is reproducible. Modern .ico files may embed PNG payloads directly (Vista+), which is
    what this script does - one 256x256 entry and one 48x48 entry.

    Run:  pwsh -File build/make-icon.ps1
#>

[CmdletBinding()]
param(
    [string] $OutputPath = (Join-Path $PSScriptRoot '..\src\AppLock.App\Assets\applock.ico')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

function New-LockBitmap {
    param([int] $Size)

    $bitmap = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.Clear([System.Drawing.Color]::Transparent)

        $u = $Size / 32.0   # design grid: 32x32 units

        # --- shackle (the arc on top) --------------------------------------
        $shacklePen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 156, 163, 175)), ([float](3.2 * $u))
        $shacklePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
        $shacklePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
        $arcRect = New-Object System.Drawing.RectangleF ([float](9.5 * $u)), ([float](4.0 * $u)), ([float](13 * $u)), ([float](14 * $u))
        $g.DrawArc($shacklePen, $arcRect, 180, 180)
        $shacklePen.Dispose()

        # --- body ------------------------------------------------------------
        $bodyRect = New-Object System.Drawing.RectangleF ([float](6.5 * $u)), ([float](13.5 * $u)), ([float](19 * $u)), ([float](14 * $u))
        $radius = [float](3.0 * $u)
        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $d = $radius * 2
        $path.AddArc($bodyRect.Left, $bodyRect.Top, $d, $d, 180, 90)
        $path.AddArc($bodyRect.Right - $d, $bodyRect.Top, $d, $d, 270, 90)
        $path.AddArc($bodyRect.Right - $d, $bodyRect.Bottom - $d, $d, $d, 0, 90)
        $path.AddArc($bodyRect.Left, $bodyRect.Bottom - $d, $d, $d, 90, 90)
        $path.CloseFigure()

        $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            $bodyRect,
            [System.Drawing.Color]::FromArgb(255, 237, 237, 237),
            [System.Drawing.Color]::FromArgb(255, 156, 163, 175),
            [System.Drawing.Drawing2D.LinearGradientMode]::Vertical)
        $g.FillPath($brush, $path)
        $brush.Dispose()
        $path.Dispose()

        # --- keyhole ----------------------------------------------------------
        $hole = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 17, 24, 39))
        $g.FillEllipse($hole, [float](14.2 * $u), [float](17.4 * $u), [float](3.6 * $u), [float](3.6 * $u))
        $g.FillRectangle($hole, [float](15.2 * $u), [float](19.8 * $u), [float](1.6 * $u), [float](4.2 * $u))
        $hole.Dispose()
    }
    finally {
        $g.Dispose()
    }

    return $bitmap
}

function Get-PngBytes {
    param([System.Drawing.Bitmap] $Bitmap)

    $stream = New-Object System.IO.MemoryStream
    try {
        $Bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
        return $stream.ToArray()
    }
    finally {
        $stream.Dispose()
    }
}

$sizes = @(256, 48)
$payloads = @()

foreach ($size in $sizes) {
    $bmp = New-LockBitmap -Size $size
    try {
        $payloads += , @{ Size = $size; Bytes = (Get-PngBytes -Bitmap $bmp) }
    }
    finally {
        $bmp.Dispose()
    }
}

$headerSize = 6 + (16 * $payloads.Count)
$offset = $headerSize

# Assembled with BitConverter rather than BinaryWriter: PowerShell resolves BinaryWriter.Write
# overloads by CLR conversion, so [uint16] silently binds to Write(char) and truncates.
$bytes = New-Object System.Collections.Generic.List[byte]

$bytes.AddRange([System.BitConverter]::GetBytes([uint16]0))                 # reserved
$bytes.AddRange([System.BitConverter]::GetBytes([uint16]1))                 # type: icon
$bytes.AddRange([System.BitConverter]::GetBytes([uint16]$payloads.Count))   # image count

foreach ($p in $payloads) {
    $dim = if ($p.Size -ge 256) { 0 } else { $p.Size }
    $bytes.Add([byte]$dim)                                                  # width (0 means 256)
    $bytes.Add([byte]$dim)                                                  # height
    $bytes.Add([byte]0)                                                     # palette entries
    $bytes.Add([byte]0)                                                     # reserved
    $bytes.AddRange([System.BitConverter]::GetBytes([uint16]1))             # colour planes
    $bytes.AddRange([System.BitConverter]::GetBytes([uint16]32))            # bits per pixel
    $bytes.AddRange([System.BitConverter]::GetBytes([uint32]$p.Bytes.Length))
    $bytes.AddRange([System.BitConverter]::GetBytes([uint32]$offset))
    $offset += $p.Bytes.Length
}

foreach ($p in $payloads) {
    $bytes.AddRange([byte[]]$p.Bytes)
}

$dir = Split-Path -Parent $OutputPath
if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
[System.IO.File]::WriteAllBytes($OutputPath, $bytes.ToArray())

Write-Host "Icon written to $OutputPath ($((Get-Item $OutputPath).Length) bytes)"

