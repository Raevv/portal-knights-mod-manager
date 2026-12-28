# Draws src\ModManager\app.ico from the same original shapes as the logo in MainWindow.xaml.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase
$shapes = @(
    @('#5B4778', 'M14 0H50A14 14 0 0 1 64 14V50A14 14 0 0 1 50 64H14A14 14 0 0 1 0 50V14A14 14 0 0 1 14 0z'),
    @('#CBBBE0', 'M12 54V30a20 20 0 0 1 40 0v24z'),
    @('#EBE2F5', 'M12 54V30a20 20 0 0 1 20-20v44z'),
    @('#48D3B5', 'M20 54V30a12 12 0 0 1 24 0v24z')
)
$images = foreach ($size in 16, 20, 24, 32, 40, 48, 64, 256) {
    $visual = New-Object Windows.Media.DrawingVisual
    $draw = $visual.RenderOpen()
    $draw.PushTransform((New-Object Windows.Media.ScaleTransform ($size / 64), ($size / 64)))
    foreach ($shape in $shapes) {
        $brush = New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString($shape[0]))
        $draw.DrawGeometry($brush, $null, [Windows.Media.Geometry]::Parse($shape[1]))
    }
    $pen = New-Object Windows.Media.Pen (New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString('#173A35'))), 5
    $pen.StartLineCap = $pen.EndLineCap = 'Round'; $pen.LineJoin = 'Round'
    $draw.DrawGeometry($null, $pen, [Windows.Media.Geometry]::Parse('M32 23v18m-8-7 8 8 8-8'))
    $draw.Close()
    $bitmap = New-Object Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = New-Object IO.MemoryStream
    $encoder.Save($stream)
    [pscustomobject]@{ Size = $size; Data = $stream.ToArray() }
}
$out = New-Object IO.MemoryStream
$writer = New-Object IO.BinaryWriter $out
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($image in $images) {
    $side = [byte]($image.Size % 256)
    $writer.Write($side); $writer.Write($side); $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([uint16]1); $writer.Write([uint16]32); $writer.Write([uint32]$image.Data.Length); $writer.Write([uint32]$offset)
    $offset += $image.Data.Length
}
foreach ($image in $images) { $writer.Write([byte[]]$image.Data) }
[IO.File]::WriteAllBytes("$PSScriptRoot\..\src\ModManager\app.ico", $out.ToArray())
