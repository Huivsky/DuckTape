# Builds DuckTape.ico (16..256 px) from the geometry of 01-duck-tape.svg using WPF rendering.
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
    $teal = New-Brush '#58D3C3'

    $grad = New-Object System.Windows.Media.LinearGradientBrush
    $grad.StartPoint = New-Object System.Windows.Point 0, 0
    $grad.EndPoint = New-Object System.Windows.Point 1, 1
    $grad.GradientStops.Add((New-Object System.Windows.Media.GradientStop ([System.Windows.Media.ColorConverter]::ConvertFromString('#FFD86B')), 0))
    $grad.GradientStops.Add((New-Object System.Windows.Media.GradientStop ([System.Windows.Media.ColorConverter]::ConvertFromString('#FF9D2E')), 1))
    $grad.Freeze()

    $body = [System.Windows.Media.Geometry]::Parse('M43 150c20-22 42-31 68-28 5-25 24-43 49-43 29 0 52 22 53 51 0 38-34 69-80 69-46 0-79-17-90-49Z')
    $beakG = [System.Windows.Media.Geometry]::Parse('M201 124h32c7 0 10 8 4 12l-30 18c2-10 0-21-6-30Z')

    $small = $size -le 24

    $dv = New-Object System.Windows.Media.DrawingVisual
    $dc = $dv.RenderOpen()
    $scale = $size / 256.0
    $dc.PushTransform((New-Object System.Windows.Media.ScaleTransform $scale, $scale))

    $dc.DrawRoundedRectangle($bg, $null, (New-Object System.Windows.Rect 0, 0, 256, 256), 58, 58)
    $dc.DrawGeometry($grad, $null, $body)
    $dc.DrawGeometry($beak, $null, $beakG)

    # eye (slightly bigger on tiny sizes so it survives downscaling)
    $eyeR = if ($small) { 11 } else { 7 }
    $dc.DrawEllipse($bg, $null, (New-Object System.Windows.Point 172, 111), $eyeR, $eyeR)

    # tape roll in the duck's side
    $dc.DrawEllipse($bg, $null, (New-Object System.Windows.Point 92, 171), 31, 29)
    $dc.DrawEllipse($roll, $null, (New-Object System.Windows.Point 92, 171), 20, 20)
    $holeR = if ($small) { 11 } else { 9 }
    $dc.DrawEllipse($bg, $null, (New-Object System.Windows.Point 92, 171), $holeR, $holeR)

    # sound lines: dropped on 16/24 px where they turn into noise
    if (-not $small) {
        $pen = New-Object System.Windows.Media.Pen $teal, 10
        $pen.StartLineCap = 'Round'; $pen.EndLineCap = 'Round'
        $dc.PushOpacity(0.9)
        $dc.DrawLine($pen, (New-Object System.Windows.Point 33, 96), (New-Object System.Windows.Point 98, 96))
        $dc.DrawLine($pen, (New-Object System.Windows.Point 23, 112), (New-Object System.Windows.Point 75, 112))
        $dc.Pop()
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
