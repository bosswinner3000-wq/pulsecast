<#
.SYNOPSIS
Developer tool: exports the PulseCast logo PNGs and .ico from the SVG sources in assets/brand.
The SVG sources use only <path> elements with a solid fill, so WPF can render them without extra tools.
#>
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase

$dir = Join-Path (Split-Path -Parent $PSScriptRoot) 'assets\brand'

function New-Drawing([string]$name) {
    [xml]$svg = Get-Content -Raw (Join-Path $dir $name)
    $box = $svg.svg.viewBox -split ' ' | ForEach-Object { [double]$_ }
    $group = New-Object Windows.Media.DrawingGroup
    $group.Children.Add((New-Object Windows.Media.GeometryDrawing ([Windows.Media.Brushes]::Transparent), $null,
        (New-Object Windows.Media.RectangleGeometry (New-Object Windows.Rect 0, 0, $box[2], $box[3]))))
    foreach ($p in $svg.svg.path) {
        $brush = New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString($p.fill))
        $rule = if ($p.'fill-rule' -eq 'evenodd') { 'F0 ' } else { 'F1 ' }
        $group.Children.Add((New-Object Windows.Media.GeometryDrawing $brush, $null, ([Windows.Media.Geometry]::Parse($rule + $p.d))))
    }
    $group
}

function Get-PngBytes([string]$name, [int]$width, [int]$height) {
    $visual = New-Object Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    $dc.DrawImage((New-Object Windows.Media.DrawingImage (New-Drawing $name)), (New-Object Windows.Rect 0, 0, $width, $height))
    $dc.Close()
    $bmp = New-Object Windows.Media.Imaging.RenderTargetBitmap $width, $height, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($visual)
    $enc = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $ms = New-Object IO.MemoryStream
    $enc.Save($ms)
    , $ms.ToArray()
}

function Save-Png([string]$source, [string]$target, [int]$width, [int]$height) {
    [IO.File]::WriteAllBytes((Join-Path $dir $target), (Get-PngBytes $source $width $height))
}

function Get-Mark([int]$size) { if ($size -le 32) { 'pulsecast-mark-small.svg' } else { 'pulsecast-mark.svg' } }

New-Item -ItemType Directory -Force (Join-Path $dir 'png') | Out-Null
foreach ($s in 16, 24, 32, 48, 64, 96, 128, 180, 192, 256, 512, 1024) {
    Save-Png (Get-Mark $s) "png\pulsecast-mark-$s.png" $s $s
}
foreach ($theme in 'dark', 'light') {
    $src = "pulsecast-logo-$theme.svg"
    $box = ([xml](Get-Content -Raw (Join-Path $dir $src))).svg.viewBox -split ' '
    foreach ($h in 64, 128, 256) {
        Save-Png $src "png\pulsecast-logo-$theme-$h.png" ([int][math]::Round([double]$box[2] * $h / [double]$box[3])) $h
    }
}

# Multi-size .ico with PNG frames, used by the .exe, windows, shortcuts, and the installer.
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$frames = foreach ($s in $sizes) { , (Get-PngBytes (Get-Mark $s) $s $s) }
$ms = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $ms
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $d = [byte]($sizes[$i] % 256)
    $w.Write($d); $w.Write($d); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$frames[$i].Length); $w.Write([uint32]$offset)
    $offset += $frames[$i].Length
}
foreach ($f in $frames) { $w.Write([byte[]]$f) }
$w.Flush()
[IO.File]::WriteAllBytes((Join-Path $dir 'pulsecast.ico'), $ms.ToArray())
Write-Host "Exported brand assets to $dir"
