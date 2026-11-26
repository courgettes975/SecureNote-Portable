<#
.SYNOPSIS
  Régénère l'icône de l'application (src/SecureNote.App/Assets/app.ico) : une feuille de notes et un cadenas.
.DESCRIPTION
  Dessin vectoriel rendu à 16, 24, 32, 48, 64, 128 et 256 px, puis assemblé en un fichier .ico multi-tailles
  (entrées PNG). Aucun outil externe : System.Drawing uniquement. L'icône produite est versionnée dans le dépôt ;
  ce script n'est utile que pour la modifier.
#>
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'src\SecureNote.App\Assets\app.ico'
New-Item -ItemType Directory -Force (Split-Path -Parent $out) | Out-Null

function New-RoundedRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 256.0
    $g.ScaleTransform($s, $s)

    # Fond : carré arrondi bleu nuit, dégradé vertical
    $bg = New-RoundedRect 8 8 240 240 52
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush (
        (New-Object System.Drawing.PointF 0, 8), (New-Object System.Drawing.PointF 0, 248),
        [System.Drawing.Color]::FromArgb(255, 37, 99, 160), [System.Drawing.Color]::FromArgb(255, 18, 44, 84))
    $g.FillPath($grad, $bg)

    # Feuille de notes
    $sheet = New-RoundedRect 52 40 124 160 14
    $g.FillPath([System.Drawing.Brushes]::White, $sheet)
    $line = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 150, 170, 195)), 10
    $line.StartCap = 'Round'; $line.EndCap = 'Round'
    if ($size -ge 32) {
        foreach ($y in 76, 104, 132) { $g.DrawLine($line, 74, $y, 154, $y) }
        $g.DrawLine($line, 74, 160, 118, 160)
    } else {
        $line.Width = 16
        foreach ($y in 82, 122) { $g.DrawLine($line, 76, $y, 150, $y) }
    }

    # Cadenas doré, en bas à droite
    $gold = [System.Drawing.Color]::FromArgb(255, 245, 183, 49)
    $goldDark = [System.Drawing.Color]::FromArgb(255, 176, 120, 12)
    $shackle = New-Object System.Drawing.Pen $gold, 18
    $g.DrawArc($shackle, 144, 108, 64, 76, 180, 180)
    $body = New-RoundedRect 124 146 104 86 18
    $g.FillPath((New-Object System.Drawing.SolidBrush $gold), $body)
    $g.DrawPath((New-Object System.Drawing.Pen $goldDark, 5), $body)
    if ($size -ge 32) {
        $hole = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 18, 44, 84))
        $g.FillEllipse($hole, 164, 170, 24, 24)
        $g.FillRectangle($hole, 171, 186, 10, 26)
    }

    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$images = foreach ($s in $sizes) { , (New-IconPng $s) }

$fs = [System.IO.File]::Create($out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write($img) }
$w.Dispose(); $fs.Dispose()

# Aperçu PNG 256 px pour la documentation
[System.IO.File]::WriteAllBytes((Join-Path $root 'docs\icone.png'), $images[$sizes.Count - 1])
Write-Host "Icône écrite : $out ($((Get-Item $out).Length) octets)" -ForegroundColor Green
