$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$tiles = @()
$sizes = 16,24,32,48,64,128,256
foreach ($size in $sizes) {
    $bi = [System.Drawing.Bitmap]::new($size,$size)
    $g = [System.Drawing.Graphics]::FromImage($bi)
    $g.SmoothingMode = 'AntiAlias'
    $g.ScaleTransform([float]($size/128),[float]($size/128))
    $ink=[System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml('#242522'))
    $orange=[System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml('#FA5726'))
    $white=[System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml('#FFFFFF'))
    function Add-RoundedSquare($x,$y,$width,$r,$brush) {
        $p=[System.Drawing.Drawing2D.GraphicsPath]::new()
        $p.AddArc($x,$y,$r,$r,180,90)
        $p.AddArc(($x+$width-$r),$y,$r,$r,270,90)
        $p.AddArc(($x+$width-$r),($y+$width-$r),$r,$r,0,90)
        $p.AddArc($x,($y+$width-$r),$r,$r,90,90)
        $p.CloseFigure()
        $g.FillPath($brush,$p)
        $p.Dispose()
    }
    Add-RoundedSquare 1 1 126 56 $ink
    Add-RoundedSquare 23 26 36 14 $white
    Add-RoundedSquare 23 70 36 14 $white
    Add-RoundedSquare 67 70 36 14 $white
    $g.TranslateTransform(87,40)
    $g.RotateTransform(13)
    Add-RoundedSquare -18 -18 36 14 $orange
    $g.Dispose()
    $ms=[System.IO.MemoryStream]::new()
    $bi.Save($ms,[System.Drawing.Imaging.ImageFormat]::Png)
    $tiles+=,($ms.ToArray())
    $ink.Dispose(); $orange.Dispose(); $white.Dispose(); $ms.Dispose(); $bi.Dispose()
}
$writer=[System.IO.BinaryWriter]::new([System.IO.File]::Create((Join-Path $PSScriptRoot 'Proofsheet.ico')))
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Length)
$offset=6+16*$sizes.Length
for ($i=0; $i -lt $sizes.Length; $i++) {
    $writer.Write([byte]($sizes[$i]%256)); $writer.Write([byte]($sizes[$i]%256))
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]32)
    $writer.Write([int]$tiles[$i].Length); $writer.Write([int]$offset)
    $offset+=$tiles[$i].Length
}
foreach ($tile in $tiles) { $writer.Write([byte[]]$tile) }
$writer.Dispose()
