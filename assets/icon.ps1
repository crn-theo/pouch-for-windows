# Draws pouch.ico: the pocket of the chip, white on a dark rounded square. Run it only to change the icon.
Add-Type -AssemblyName PresentationCore, WindowsBase
$sizes = 16, 20, 24, 32, 40, 48, 64, 256; $pngs = foreach ($s in $sizes) {
  $v = [Windows.Media.DrawingVisual]::new(); $dc = $v.RenderOpen(); $u = $s / 32.0
  $fill = [Windows.Media.LinearGradientBrush]::new([Windows.Media.Color]::FromRgb(0x3A, 0x3A, 0x42), [Windows.Media.Color]::FromRgb(0x17, 0x17, 0x1B), 90)
  $dc.DrawRoundedRectangle($fill, $null, [Windows.Rect]::new($u, $u, 30 * $u, 30 * $u), 8 * $u, 8 * $u)
  $dc.PushTransform([Windows.Media.MatrixTransform]::new($u, 0, 0, $u, 6 * $u, 6 * $u))
  $pen = [Windows.Media.Pen]::new([Windows.Media.Brushes]::White, $(if ($s -le 24) { 2.1 } else { 1.7 })); $pen.LineJoin = 'Round'; $pen.StartLineCap = 'Round'; $pen.EndLineCap = 'Round'
  $dc.DrawGeometry($null, $pen, [Windows.Media.Geometry]::Parse('M4.6,2.8 H15.4 A2.2,2.2 0 0 1 17.6,5 V11 A6.4,6.4 0 0 1 11.2,17.4 H8.8 A6.4,6.4 0 0 1 2.4,11 V5 A2.2,2.2 0 0 1 4.6,2.8 Z M2.4,7.2 C5.6,11.2 14.4,11.2 17.6,7.2'))
  $dc.Pop(); $dc.Close()
  $b = [Windows.Media.Imaging.RenderTargetBitmap]::new($s, $s, 96, 96, [Windows.Media.PixelFormats]::Pbgra32); $b.Render($v)
  $e = [Windows.Media.Imaging.PngBitmapEncoder]::new(); $e.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($b)); $m = [IO.MemoryStream]::new(); $e.Save($m); , $m.ToArray()
}
$o = [IO.MemoryStream]::new(); $w = [IO.BinaryWriter]::new($o); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count); $at = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) { $d = [byte]($sizes[$i] % 256); $w.Write($d); $w.Write($d); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$at); $at += $pngs[$i].Length }
foreach ($p in $pngs) { $w.Write([byte[]]$p) }; [IO.File]::WriteAllBytes("$PSScriptRoot\pouch.ico", $o.ToArray()); [IO.File]::WriteAllBytes("$PSScriptRoot\pouch.png", $pngs[-1]); "icon: $($o.Length) bytes"
