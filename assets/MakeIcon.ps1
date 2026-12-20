# Run this script in Windows PowerShell to regenerate the packaged icon
# after updating the source artwork. The normal build uses the saved ICO.
using namespace System.Windows
using namespace System.Windows.Media
using namespace System.Windows.Media.Imaging
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore
$svg = [System.Xml.XmlDocument]::new()
$svg.XmlResolver = $null
$svg.Load((Join-Path $PSScriptRoot 'johnbeclippin-full.svg'))

# This artwork uses solid shapes, SVG path data, and a translated/scaled group.
# Read the geometry as data. No browser, fonts or external resources are needed.
function Write-IconShapes($context, $group, $inheritedFill) {
    foreach ($shape in $group.ChildNodes) {
        if ($shape.NodeType -ne 'Element') { continue }
        $brush = if ($shape.fill) { [Brush]$shape.fill } else { $inheritedFill }
        switch ($shape.LocalName) {
            'title' { }
            'metadata' { }
            'rect' {
                $box = [Rect]::new([double]$shape.x, [double]$shape.y, $shape.width, $shape.height)
                $context.DrawRoundedRectangle($brush, $null, $box, $shape.rx, $shape.rx)
            }
            'path' {
                $context.DrawGeometry($brush, $null, [Geometry]::Parse('F1 ' + $shape.d))
            }
            'circle' {
                $center = [Point]::new($shape.cx, $shape.cy)
                $pen = [Pen]::new([Brush]$shape.stroke, $shape.'stroke-width')
                $context.DrawEllipse($brush, $pen, $center, $shape.r, $shape.r)
            }
            'g' {
                if ($shape.transform) {
                    if ($shape.transform -notmatch '^translate\(([\d.]+),([\d.]+)\) scale\(([\d.]+)\)$') {
                        throw 'Unsupported icon transform.'
                    }
                    $context.PushTransform([TranslateTransform]::new($Matches[1], $Matches[2]))
                    $context.PushTransform([ScaleTransform]::new($Matches[3], $Matches[3]))
                }
                Write-IconShapes $context $shape $brush
                if ($shape.transform) { $context.Pop(); $context.Pop() }
            }
            default { throw "Unsupported icon element $($shape.LocalName)" }
        }
    }
}

$visual = [DrawingVisual]::new()
$context = $visual.RenderOpen()
try {
    $view = [Rect]::Parse($svg.svg.viewBox)
    $context.PushTransform([ScaleTransform]::new(1024 / $view.Width, 1024 / $view.Height))
    Write-IconShapes $context $svg.DocumentElement $null
    $context.Pop()
} finally { $context.Close() }
$bitmap = [RenderTargetBitmap]::new(1024, 1024, 96, 96, [PixelFormats]::Pbgra32)
$bitmap.Render($visual)
$bitmap.Freeze()

# Downsample the full vector rendering to preserve fine detail at tray sizes.
$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$images = @()
foreach ($size in $sizes) {
    $scale = [ScaleTransform]::new($size / 1024, $size / 1024)
    $frame = [TransformedBitmap]::new($bitmap, $scale)
    $png = [PngBitmapEncoder]::new()
    $png.Frames.Add([BitmapFrame]::Create($frame))
    $memory = [System.IO.MemoryStream]::new()
    try {
        $png.Save($memory)
        $images += ,$memory.ToArray()
    } finally { $memory.Dispose() }
}

$ico = [System.IO.BinaryWriter]::new([System.IO.File]::Create((Join-Path $PSScriptRoot 'JohnBeClippin.ico')))
try {
    $ico.Write([uint16]0)
    $ico.Write([uint16]1)
    $ico.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $ico.Write([byte]($sizes[$i] % 256))
        $ico.Write([byte]($sizes[$i] % 256))
        $ico.Write([uint16]0)
        $ico.Write([uint16]1)
        $ico.Write([uint16]32)
        $ico.Write([int]$images[$i].Length)
        $ico.Write([int]$offset)
        $offset += $images[$i].Length
    }
    foreach ($image in $images) { $ico.Write([byte[]]$image) }
} finally { $ico.Dispose() }
