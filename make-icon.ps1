# Render the same nib used in the title bar into all ICO sizes. No external assets.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName WindowsBase,PresentationCore
$edges = @(16,20,24,32,40,48,64,96,128,256)
$pen = [Windows.Media.Pen]::new([Windows.Media.Brushes]::White,1.7)
$pen.StartLineCap = $pen.EndLineCap = [Windows.Media.PenLineCap]::Round
$fill = [Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString('#B84632'))
$penShape = [Windows.Media.Geometry]::Parse('F0 M4,19 L6,10 14,3 21,10 14,18 5,20 10,15 A2.6,2.6 0 1 0 9,14 Z')
$line = [Windows.Media.Geometry]::Parse('M11,21 Q16,19 21,20')
$frames = @()
foreach ($size in $edges) {
    $drawing = [Windows.Media.DrawingVisual]::new()
    $dc = $drawing.RenderOpen()
    $dc.PushTransform([Windows.Media.ScaleTransform]::new($size/32.0,$size/32.0))
    $dc.DrawRoundedRectangle($fill,$null,[Windows.Rect]::new(1,1,30,30),8,8)
    $dc.PushTransform([Windows.Media.TranslateTransform]::new(4,4))
    $dc.DrawGeometry([Windows.Media.Brushes]::White,$null,$penShape)
    $dc.DrawGeometry($null,$pen,$line)
    $dc.Pop()
    $dc.Pop()
    $dc.Close()
    $image = [Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $image.Render($drawing)
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($image))
    $memory = [IO.MemoryStream]::new()
    $encoder.Save($memory)
    $frames += ,$memory.ToArray()
    $memory.Dispose()
}
$writer = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot 'src\ZhiMo.ico')))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$edges.Length)
    $offset = 6 + 16*$edges.Length
    for ($i=0; $i -lt $edges.Length; $i++) {
        $s = [byte]($edges[$i]%256)
        $writer.Write($s)
        $writer.Write($s)
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$frames[$i].Length)
        $writer.Write([uint32]$offset)
        $offset += $frames[$i].Length
    }
    foreach($frame in $frames) { $writer.Write([byte[]]$frame) }
} finally { $writer.Dispose() }
