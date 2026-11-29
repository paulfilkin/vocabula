# Makes vocabula\Resources\Vocabula.ico from the icon drawings in vocabula\Ui\Theme.xaml, at 16, 20, 24, 32, 40, 48,
# 64, 128 and 256 pixels, each stored as PNG: IconSmallImage (wider gaps on whole pixels) up to 24 pixels and IconImage
# from 32.  It also writes Docs\Design\Artwork\vocabula-icon-1024.png for splash screens and installer banners.  Run it
# with Windows PowerShell 5.1, which runs WPF on the single-threaded apartment it needs:
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-icon.ps1
# Run it again whenever the icon drawing changes.

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase

$root = Split-Path -Parent $PSScriptRoot
$theme = Join-Path $root 'vocabula\Ui\Theme.xaml'
$output = Join-Path $root 'vocabula\Resources\Vocabula.ico'
$large = Join-Path $root 'Docs\Design\Artwork\vocabula-icon-1024.png'

# The whole theme, so the drawings find the canvas square they share.
$dictionary = [Windows.Markup.XamlReader]::Parse([IO.File]::ReadAllText($theme))
$full = $dictionary['IconImage'].Drawing
$small = $dictionary['IconSmallImage'].Drawing
if ($null -eq $full -or $null -eq $small) { throw "IconImage or IconSmallImage was not found in $theme." }

# One drawing at one size as PNG bytes, transparent background.  The drawings' bounds are their 256-unit canvas.
function Get-Png($drawing, [int]$size) {
    $bounds = $drawing.Bounds
    $visual = New-Object Windows.Media.DrawingVisual
    $context = $visual.RenderOpen()
    $scale = $size / [Math]::Max($bounds.Width, $bounds.Height)
    $context.PushTransform((New-Object Windows.Media.ScaleTransform $scale, $scale))
    $context.PushTransform((New-Object Windows.Media.TranslateTransform (-$bounds.X), (-$bounds.Y)))
    $context.DrawDrawing($drawing)
    $context.Close()
    $bitmap = New-Object Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = New-Object IO.MemoryStream
    $encoder.Save($stream)
    , $stream.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = foreach ($size in $sizes) {
    $drawing = if ($size -le 24) { $small } else { $full }
    , (Get-Png $drawing $size)
}
[IO.File]::WriteAllBytes($large, (Get-Png $full 1024))
Write-Host "Wrote $large."

# ICO: a 6-byte header, a 16-byte entry per image, then the PNG data.
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $output) | Out-Null
$file = [IO.File]::Create($output)
$writer = New-Object IO.BinaryWriter $file
$writer.Write([UInt16]0); $writer.Write([UInt16]1); $writer.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $size = $sizes[$i]
    $writer.Write([byte]($(if ($size -ge 256) { 0 } else { $size })))
    $writer.Write([byte]($(if ($size -ge 256) { 0 } else { $size })))
    $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([UInt16]1); $writer.Write([UInt16]32)
    $writer.Write([UInt32]$pngs[$i].Length); $writer.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($png in $pngs) { $writer.Write($png) }
$writer.Close()
Write-Host "Wrote $output ($((Get-Item $output).Length) bytes, $($sizes.Count) sizes)."
