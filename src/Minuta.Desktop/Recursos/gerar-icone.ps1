# Gera minuta.ico e icone-256.png a partir dos SVGs de Recursos/svg.
# Uso (Windows PowerShell, na pasta Recursos):  powershell -File gerar-icone.ps1
# O ícone é a logo sobre um quadrado branco arredondado. De 16 a 24 px vai só o balão (o selo M
# viraria um borrão); de 32 px para cima, o balão com o selo M.
Add-Type -AssemblyName PresentationCore, WindowsBase
$pasta = $PSScriptRoot

function Ler-Formas([string]$arquivo) {
  $texto = Get-Content -Raw -Encoding UTF8 (Join-Path $pasta "svg\$arquivo")
  $grupo = New-Object System.Windows.Media.GeometryGroup
  $grupo.FillRule = 'EvenOdd'
  foreach ($m in [regex]::Matches($texto, ' d="([^"]+)"')) {
    $grupo.Children.Add([System.Windows.Media.Geometry]::Parse($m.Groups[1].Value))
  }
  return $grupo
}

$balao = Ler-Formas 'minuta-balao.svg'
$logo = Ler-Formas 'minuta-logo.svg'
$azul = New-Object System.Windows.Media.SolidColorBrush ([System.Windows.Media.Color]::FromRgb(0x1F, 0x4E, 0x9C))
$cinza = [System.Windows.Media.Color]::FromRgb(0xD4, 0xD4, 0xD8)

function Desenhar([int]$n) {
  $pequeno = $n -le 24
  $forma = if ($pequeno) { $balao } else { $logo }
  $visual = New-Object System.Windows.Media.DrawingVisual
  $dc = $visual.RenderOpen()
  $borda = [Math]::Max(1.0, $n / 128.0)
  $margem = [Math]::Max(0.5, $n * 0.03) + $borda / 2
  $lado = $n - 2 * $margem
  $raio = $lado * 0.22
  $caneta = New-Object System.Windows.Media.Pen (New-Object System.Windows.Media.SolidColorBrush $cinza), $borda
  $dc.DrawRoundedRectangle([System.Windows.Media.Brushes]::White, $caneta,
    (New-Object System.Windows.Rect $margem, $margem, $lado, $lado), $raio, $raio)
  # A logo ocupa uma fração do quadrado, centralizada pelos limites do desenho.
  $b = $forma.Bounds
  $fracao = if ($pequeno) { 0.78 } elseif ($n -le 48) { 0.74 } else { 0.68 }
  $escala = $lado * $fracao / [Math]::Max($b.Width, $b.Height)
  $grupo = New-Object System.Windows.Media.TransformGroup
  $grupo.Children.Add((New-Object System.Windows.Media.TranslateTransform (-$b.X - $b.Width / 2), (-$b.Y - $b.Height / 2)))
  $grupo.Children.Add((New-Object System.Windows.Media.ScaleTransform $escala, $escala))
  $grupo.Children.Add((New-Object System.Windows.Media.TranslateTransform ($n / 2), ($n / 2)))
  $dc.PushTransform($grupo)
  $dc.DrawGeometry($azul, $null, $forma)
  $dc.Pop()
  $dc.Close()
  $bmp = New-Object System.Windows.Media.Imaging.RenderTargetBitmap $n, $n, 96, 96, ([System.Windows.Media.PixelFormats]::Pbgra32)
  $bmp.Render($visual)
  $codificador = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
  $codificador.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bmp))
  $ms = New-Object System.IO.MemoryStream
  $codificador.Save($ms)
  return , $ms.ToArray()
}

$tamanhos = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256
$pngs = foreach ($n in $tamanhos) { , (Desenhar $n) }
[System.IO.File]::WriteAllBytes((Join-Path $pasta 'icone-256.png'), $pngs[-1])

# ICO: cabeçalho, diretório (16 bytes por imagem) e as imagens PNG.
$saida = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $saida
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$tamanhos.Count)
$deslocamento = 6 + 16 * $tamanhos.Count
for ($i = 0; $i -lt $tamanhos.Count; $i++) {
  $n = $tamanhos[$i]; $dado = $pngs[$i]
  $w.Write([byte]($n % 256)); $w.Write([byte]($n % 256)); $w.Write([byte]0); $w.Write([byte]0)
  $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$dado.Length); $w.Write([uint32]$deslocamento)
  $deslocamento += $dado.Length
}
foreach ($dado in $pngs) { $w.Write($dado) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $pasta 'minuta.ico'), $saida.ToArray())
Write-Host "minuta.ico ($($tamanhos -join ', ') px) e icone-256.png gerados."
