# Builds DuckTape.ico (16..256 px) from the geometry of 01-duck-tape.svg using WPF rendering.
# Sizes <= 24 px use the simplified optical frame: larger eye, tape roll and hole, no sound bars.
# ASCII-only on purpose: Windows PowerShell 5.1 reads BOM-less scripts as ANSI.
param(
    [string]$OutIco = (Join-Path $PSScriptRoot '..\..\src\DuckTape\Assets\DuckTape.ico'),
    [string]$PreviewDir = (Join-Path $PSScriptRoot 'png')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase

function New-Brush([string]$hex) {
    $b = New-Object System.Windows.Media.SolidColorBrush ([System.Windows.Media.ColorConverter]::ConvertFromString($hex))
    $b.Freeze(); return $b
}

function Render-Icon([int]$size) {
    $bg = New-Brush '#121A24'
    $beak = New-Brush '#FFB13B'
    $roll = New-Brush '#FFD86B'
    $highlight = New-Brush '#FFF3C8'
    $teal = New-Brush '#63E0D0'

    $grad = New-Object System.Windows.Media.LinearGradientBrush
    $grad.StartPoint = New-Object System.Windows.Point 0, 0
    $grad.EndPoint = New-Object System.Windows.Point 1, 1
    $grad.GradientStops.Add((New-Object System.Windows.Media.GradientStop ([System.Windows.Media.ColorConverter]::ConvertFromString('#FFE182')), 0))
    $grad.GradientStops.Add((New-Object System.Windows.Media.GradientStop ([System.Windows.Media.ColorConverter]::ConvertFromString('#FF9424')), 1))
    $grad.Freeze()

    $body = [System.Windows.Media.Geometry]::Parse('M32 144C51 118 80 108 109 113C116 83 139 61 170 61C206 61 231 88 231 124C231 170 190 209 137 209C84 209 46 185 32 144Z')
    $beakG = [System.Windows.Media.Geometry]::Parse('M209 116H241C250 116 254 127 247 134L214 162C218 149 216 130 209 116Z')

    $small = $size -le 24

    $dv = New-Object System.Windows.Media.DrawingVisual
    $dc = $dv.RenderOpen()
    $scale = $size / 256.0
    $dc.PushTransform((New-Object System.Windows.Media.ScaleTransform $scale, $scale))

    $dc.DrawRoundedRectangle($bg, $null, (New-Object System.Windows.Rect 0, 0, 256, 256), 52, 52)
    $dc.DrawGeometry($grad, $null, $body)
    $dc.DrawGeometry($beak, $null, $beakG)

    # eye (bigger on tiny sizes so it survives downscaling)
    $eyeR = if ($small) { 17 } else { 13.5 }
    $dc.DrawEllipse($bg, $null, (New-Object System.Windows.Point 180, 100), $eyeR, $eyeR)
    if (-not $small) {
        $dc.DrawEllipse($highlight, $null, (New-Object System.Windows.Point 175.5, 95.5), 3.6, 3.6)
    }

    # tape roll in the duck's side
    if ($small) {
        $dc.DrawEllipse($bg, $null, (New-Object System.Windows.Point 86, 174), 42, 42)
        $dc.DrawEllipse($roll, $null, (New-Object System.Windows.Point 86, 174), 29, 29)
        $dc.DrawEllipse($bg, $null, (New-Object System.Windows.Point 86, 174), 15, 15)
    } else {
        $dc.DrawEllipse($bg, $null, (New-Object System.Windows.Point 86, 174), 40, 40)
        $dc.DrawEllipse($roll, $null, (New-Object System.Windows.Point 86, 174), 27, 27)
        $dc.DrawEllipse($bg, $null, (New-Object System.Windows.Point 86, 174), 10, 10)

        # sound lines: dropped on 16/20/24 px where they turn into noise
        $pen = New-Object System.Windows.Media.Pen $teal, 15
        $pen.StartLineCap = [System.Windows.Media.PenLineCap]::Round
        $pen.EndLineCap = [System.Windows.Media.PenLineCap]::Round
        $dc.DrawLine($pen, (New-Object System.Windows.Point 22, 90), (New-Object System.Windows.Point 99, 90))
        $dc.DrawLine($pen, (New-Object System.Windows.Point 11, 112), (New-Object System.Windows.Point 76, 112))
    }

    $dc.Pop()
    $dc.Close()

    $rtb = New-Object System.Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([System.Windows.Media.PixelFormats]::Pbgra32)
    $rtb.Render($dv)

    $enc = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($rtb))
    $ms = New-Object System.IO.MemoryStream
    $enc.Save($ms)
    return ,$ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
New-Item -ItemType Directory -Force -Path $PreviewDir | Out-Null

$images = @()
foreach ($s in $sizes) {
    $bytes = Render-Icon $s
    [System.IO.File]::WriteAllBytes((Join-Path $PreviewDir ("ducktape-$s.png")), $bytes)
    $images += ,@{ Size = $s; Bytes = $bytes }
}

# ICO container with PNG-compressed entries
$out = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter $out
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($img in $images) {
    $dim = if ($img.Size -ge 256) { 0 } else { $img.Size }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim)
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$img.Bytes.Length); $bw.Write([uint32]$offset)
    $offset += $img.Bytes.Length
}
foreach ($img in $images) { $bw.Write($img.Bytes) }
$bw.Flush()

$OutIco = [System.IO.Path]::GetFullPath($OutIco)
New-Item -ItemType Directory -Force -Path (Split-Path $OutIco) | Out-Null
[System.IO.File]::WriteAllBytes($OutIco, $out.ToArray())
"ICO: $OutIco ($($out.Length) bytes, sizes: $($sizes -join ', '))"
