<#
  Gera o ícone do aplicativo (app.ico) desenhando-o em código com GDI+.
  Desenho original: quadrado arredondado escuro com uma linha de pulso e três barras.
#>
param([Parameter(Mandatory)][string]$Destino)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-Arredondado([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
  $p = [System.Drawing.Drawing2D.GraphicsPath]::new()
  $d = $r * 2
  $p.AddArc($x, $y, $d, $d, 180, 90)
  $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
  $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
  $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
  $p.CloseFigure()
  return $p
}

$tamanhos = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = foreach ($s in $tamanhos) {
  $bmp = [System.Drawing.Bitmap]::new($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = 'AntiAlias'
  $g.Clear([System.Drawing.Color]::Transparent)
  $k = $s / 64.0
  $fundo = New-Arredondado (1*$k) (1*$k) (62*$k) (62*$k) (14*$k)
  $grad = [System.Drawing.Drawing2D.LinearGradientBrush]::new([System.Drawing.PointF]::new(0,0), [System.Drawing.PointF]::new($s,$s), [System.Drawing.Color]::FromArgb(255,22,30,46), [System.Drawing.Color]::FromArgb(255,12,16,26))
  $g.FillPath($grad, $fundo)
  $borda = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(90,94,234,212), [Math]::Max(1, 1.5*$k))
  $g.DrawPath($borda, $fundo)
  # Barras (armazenamento)
  $barras = @(@(14, 40, 8), @(24, 32, 16), @(34, 24, 24))
  foreach ($b in $barras) {
    $br = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(70,148,163,184))
    $g.FillPath($br, (New-Arredondado ($b[0]*$k) ($b[1]*$k) (7*$k) ((50-$b[1])*$k) (2*$k)))
  }
  # Linha de pulso (monitoramento)
  $pts = @(@(8,36), @(20,36), @(26,22), @(33,48), @(39,30), @(44,36), @(56,36)) | ForEach-Object { [System.Drawing.PointF]::new($_[0]*$k, $_[1]*$k) }
  $caneta = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(255,45,212,191), [Math]::Max(1.6, 4.2*$k))
  $caneta.LineJoin = 'Round'; $caneta.StartCap = 'Round'; $caneta.EndCap = 'Round'
  $g.DrawLines($caneta, [System.Drawing.PointF[]]$pts)
  $ponto = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255,163,230,53))
  $g.FillEllipse($ponto, (52*$k), (32*$k), (8*$k), (8*$k))
  $g.Dispose()
  $ms = [IO.MemoryStream]::new()
  $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  ,@($s, $ms.ToArray())
}

$fs = [IO.File]::Create($Destino)
$w = [IO.BinaryWriter]::new($fs)
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$pngs.Count)
$offset = 6 + 16 * $pngs.Count
foreach ($p in $pngs) {
  $s = $p[0]; $dados = $p[1]
  $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
  $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
  $w.Write([byte]0); $w.Write([byte]0)
  $w.Write([uint16]1); $w.Write([uint16]32)
  $w.Write([uint32]$dados.Length); $w.Write([uint32]$offset)
  $offset += $dados.Length
}
foreach ($p in $pngs) { $w.Write([byte[]]$p[1]) }
$w.Flush(); $fs.Dispose()
