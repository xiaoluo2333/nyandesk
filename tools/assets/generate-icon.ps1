<#
.SYNOPSIS
    Generates the original NyanDesk application/tray icon.

.DESCRIPTION
    Draws a geometric black-cat / monitor mark and writes a multi-size PNG-compressed
    ICO file. This is a development-time asset generator; it is not part of the
    runtime product and uses only Windows PowerShell / System.Drawing.

    Superseded: the shipped icon is generated from the 1024x1024 master PNG by
    tools/assets/generate-icon.py (see NyanDesk-icon-source.png). Running this
    script overwrites Assets/NyanDesk.ico with the old placeholder artwork.

    Run from an elevated or normal Windows PowerShell session:
      powershell.exe -ExecutionPolicy Bypass -File ./tools/assets/generate-icon.ps1
#>
[CmdletBinding()]
param(
    [string]$OutputPath
)

if (-not $OutputPath) {
    $scriptDirectory = Split-Path -Parent $MyInvocation.MyCommand.Path
    $OutputPath = Join-Path $scriptDirectory '..\..\src\NyanDesk.Desktop\Assets\NyanDesk.ico'
}

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-RoundedRectanglePath {
    param([float]$X, [float]$Y, [float]$Width, [float]$Height, [float]$Radius)

    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $diameter = $Radius * 2
    $path.AddArc($X, $Y, $diameter, $diameter, 180, 90)
    $path.AddArc($X + $Width - $diameter, $Y, $diameter, $diameter, 270, 90)
    $path.AddArc($X + $Width - $diameter, $Y + $Height - $diameter, $diameter, $diameter, 0, 90)
    $path.AddArc($X, $Y + $Height - $diameter, $diameter, $diameter, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-IconPng {
    param([int]$Size)

    $bitmap = New-Object System.Drawing.Bitmap($Size, $Size)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.Clear([System.Drawing.Color]::Transparent)

    $night = [System.Drawing.Color]::FromArgb(255, 14, 17, 22)
    $teal = [System.Drawing.Color]::FromArgb(255, 53, 214, 200)
    $pink = [System.Drawing.Color]::FromArgb(255, 255, 143, 177)

    $backgroundBrush = New-Object System.Drawing.SolidBrush($night)
    $background = New-RoundedRectanglePath -X 0 -Y 0 -Width $Size -Height $Size -Radius ($Size * 0.20)
    $graphics.FillPath($backgroundBrush, $background)

    $stroke = [Math]::Max(1.5, $Size * 0.045)
    $pen = New-Object System.Drawing.Pen($teal, [float]$stroke)
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    # Cat ears (two strokes).
    $graphics.DrawLine($pen, $Size * 0.27, $Size * 0.33, $Size * 0.34, $Size * 0.19)
    $graphics.DrawLine($pen, $Size * 0.34, $Size * 0.19, $Size * 0.42, $Size * 0.32)
    $graphics.DrawLine($pen, $Size * 0.58, $Size * 0.32, $Size * 0.66, $Size * 0.19)
    $graphics.DrawLine($pen, $Size * 0.66, $Size * 0.19, $Size * 0.73, $Size * 0.33)

    # Monitor outline.
    $graphics.DrawRectangle(
        $pen,
        [float]($Size * 0.22),
        [float]($Size * 0.32),
        [float]($Size * 0.56),
        [float]($Size * 0.34))

    # Stand.
    $graphics.DrawLine($pen, $Size * 0.50, $Size * 0.66, $Size * 0.50, $Size * 0.76)
    $graphics.DrawLine($pen, $Size * 0.38, $Size * 0.78, $Size * 0.62, $Size * 0.78)

    # Pink nose.
    $noseBrush = New-Object System.Drawing.SolidBrush($pink)
    $noseSize = [Math]::Max(2, $Size * 0.09)
    $graphics.FillEllipse(
        $noseBrush,
        [float](($Size - $noseSize) / 2),
        [float]($Size * 0.45),
        [float]$noseSize,
        [float]$noseSize)

    $noseBrush.Dispose()
    $pen.Dispose()
    $backgroundBrush.Dispose()
    $background.Dispose()
    $graphics.Dispose()

    $stream = New-Object System.IO.MemoryStream
    $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
    $bytes = $stream.ToArray()
    $stream.Dispose()
    $bitmap.Dispose()
    Write-Output -NoEnumerate $bytes
}

$sizes = @(16, 32, 48, 256)
$images = foreach ($size in $sizes) {
    [PSCustomObject]@{
        Size = $size
        Bytes = New-IconPng -Size $size
    }
}

$outputFullPath = [System.IO.Path]::GetFullPath($OutputPath)
$outputDirectory = [System.IO.Path]::GetDirectoryName($outputFullPath)
if (-not (Test-Path $outputDirectory)) {
    New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
}

$file = [System.IO.File]::Create($outputFullPath)
$writer = New-Object System.IO.BinaryWriter($file)
$writer.Write([UInt16]0)
$writer.Write([UInt16]1)
$writer.Write([UInt16]$images.Count)

$offset = 6 + (16 * $images.Count)
foreach ($image in $images) {
    $dimension = if ($image.Size -ge 256) { 0 } else { $image.Size }
    $writer.Write([Byte]$dimension)
    $writer.Write([Byte]$dimension)
    $writer.Write([Byte]0)
    $writer.Write([Byte]0)
    $writer.Write([UInt16]1)
    $writer.Write([UInt16]32)
    $writer.Write([UInt32]$image.Bytes.Length)
    $writer.Write([UInt32]$offset)
    $offset += $image.Bytes.Length
}

foreach ($image in $images) {
    $writer.Write($image.Bytes)
}

$writer.Flush()
$writer.Dispose()
$file.Dispose()

Write-Host "Wrote $outputFullPath ($($images.Count) sizes)"
