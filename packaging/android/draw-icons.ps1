# SPDX-License-Identifier: MPL-2.0
# Draws the modded app's icon into packaging\android\icon, from the same picture as the Linux app's: an orange chess pawn.
# Only needed when that picture changes. The files it makes are in the repository, and the builder puts them in the app.
#
# Android puts an app's icon together from layers of 432 by 432 and cuts them to the shape each phone likes. Only the
# middle 264 are always seen, so the pawn stays inside them.
#   icon_background.png   the coloured tile, over the whole layer
#   icon_foreground.png   the pawn
#   icon_monochrome.png   the pawn in white, for phones that give all icons one colour
#   icon.png              the whole picture in 192 by 192, for launchers that don't know layers
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase
$out = "$PSScriptRoot\icon"
New-Item -ItemType Directory -Force $out | Out-Null

# Every shape in the picture, bottom to top. Windows' own drawing part understands the paths of an .svg as they are.
function Read-Shape($node) {
    $n = @{ rx = 0 }
    foreach ($a in $node.Attributes) { if ($a.Name -notin 'd', 'fill') { $n[$a.Name] = [double]::Parse($a.Value, [Globalization.CultureInfo]::InvariantCulture) } }
    switch ($node.LocalName) {
        'circle' { New-Object Windows.Media.EllipseGeometry (New-Object Windows.Point $n.cx, $n.cy), $n.r, $n.r }
        'rect'   { New-Object Windows.Media.RectangleGeometry (New-Object Windows.Rect $n.x, $n.y, $n.width, $n.height), $n.rx, $n.rx }
        'path'   { [Windows.Media.Geometry]::Parse('F1 ' + $node.GetAttribute('d')) }
        # As one shape, or a thin line would show where two parts touch.
        'g'      { Join-Shapes @($node.SelectNodes('*') | ForEach-Object { Read-Shape $_ }) }
        default  { throw "this script can't draw a $($node.LocalName)" }
    }
}
function Join-Shapes($all) {
    $group = New-Object Windows.Media.GeometryGroup
    $group.FillRule = 'Nonzero'
    foreach ($shape in $all) { $group.Children.Add($shape) }
    $group
}
$picture = New-Object Xml.XmlDocument
$picture.Load("$PSScriptRoot\..\flatpak\io.github.bananabatch.PawnsModLoader.svg")
$shapes = foreach ($node in $picture.DocumentElement.SelectNodes('*')) {
    $opacity = $node.GetAttribute('opacity')
    [pscustomobject]@{
        Shape = Read-Shape $node
        Fill = $node.GetAttribute('fill')
        Opacity = $(if ($opacity) { [double]::Parse($opacity, [Globalization.CultureInfo]::InvariantCulture) } else { 1 })
        Pawn = $node.LocalName -ne 'rect'   # the tile is the two rectangles on their own
    }
}
$pawn = @($shapes | Where-Object Pawn)
$tile = @($shapes | Where-Object { -not $_.Pawn })
if ($pawn.Count -eq 0 -or $tile.Count -eq 0) { throw "the picture has no pawn or no tile" }

# Draws shapes in the middle of a layer, as high as asked for. With a colour, everything gets that one.
function Add-Shapes($canvas, $what, [double]$size, [double]$height, [string]$color) {
    $b = (Join-Shapes $what.Shape).Bounds
    $scale = $height / $b.Height
    $canvas.PushTransform((New-Object Windows.Media.MatrixTransform $scale, 0, 0, $scale, ($size / 2 - $scale * ($b.X + $b.Width / 2)), ($size / 2 - $scale * ($b.Y + $b.Height / 2))))
    foreach ($s in $what) {
        $brush = New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString($(if ($color) { $color } else { $s.Fill })))
        if (-not $color) { $brush.Opacity = $s.Opacity }
        $canvas.DrawGeometry($brush, $null, $s.Shape)
    }
    $canvas.Pop()
}

function ConvertTo-Picture($visual, [int]$size) {
    $bitmap = New-Object Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $bitmap
}

function Save-Layer([string]$name, [int]$size, [scriptblock]$draw) {
    # Drawn four times as large first, for smoother edges.
    $large = New-Object Windows.Media.DrawingVisual
    $canvas = $large.RenderOpen()
    & $draw $canvas ($size * 4)
    $canvas.Close()
    $final = New-Object Windows.Media.DrawingVisual
    [Windows.Media.RenderOptions]::SetBitmapScalingMode($final, 'Fant')
    $canvas = $final.RenderOpen()
    $canvas.DrawImage((ConvertTo-Picture $large ($size * 4)), (New-Object Windows.Rect 0, 0, $size, $size))
    $canvas.Close()
    $png = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create((ConvertTo-Picture $final $size)))
    $file = [IO.File]::Create("$out\$name")
    try { $png.Save($file) } finally { $file.Close() }
    Write-Host "$name  $size x $size"
}

$inside = 222 / 432   # of the height, so that the corners of the foot stay inside the round middle too
Save-Layer 'icon_background.png' 432 { param($canvas, $size)
    $brush = New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString($tile[-1].Fill))
    $canvas.DrawRectangle($brush, $null, (New-Object Windows.Rect 0, 0, $size, $size))
}
Save-Layer 'icon_foreground.png' 432 { param($canvas, $size) Add-Shapes $canvas $pawn $size ($size * $inside) }
Save-Layer 'icon_monochrome.png' 432 { param($canvas, $size) Add-Shapes $canvas $pawn $size ($size * $inside) '#ffffff' }
Save-Layer 'icon.png' 192 { param($canvas, $size) Add-Shapes $canvas $shapes $size ($size * 0.96) }
