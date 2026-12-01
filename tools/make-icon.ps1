# Generates src\app.ico (16-256 px, PNG-compressed entries) with System.Drawing.
# The icon is a tiny version of the app: a checked blue checkbox row and an empty
# checkbox row with the yellow/green/red priority gauge.
#   .\tools\make-icon.ps1            -> src\app.ico
#   .\tools\make-icon.ps1 -Preview x -> also writes a 256px PNG preview to x
param([string]$Preview)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'src\app.ico'

function C($hex) { [System.Drawing.ColorTranslator]::FromHtml($hex) }
function RoundPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    if ($d -le 0) { $p.AddRectangle((New-Object System.Drawing.RectangleF $x, $y, $w, $h)); return $p }
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function Draw([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    # background tile
    $bg = RoundPath 0.5 0.5 ($s - 1) ($s - 1) ($s * 0.22)
    $g.FillPath((New-Object System.Drawing.SolidBrush (C '#1e1e1e')), $bg)
    if ($s -ge 32) { $g.DrawPath((New-Object System.Drawing.Pen (C '#3a3a3a'), ([single]($s / 64))), $bg) }

    $cb = $s * 0.27          # checkbox size
    $x0 = $s * 0.17          # left column
    $y1 = $s * 0.20          # row 1 top
    $y2 = $s * 0.55          # row 2 top
    $rad = $cb * 0.24

    # row 1: checked checkbox + text line
    $g.FillPath((New-Object System.Drawing.SolidBrush (C '#4a9eff')), (RoundPath $x0 $y1 $cb $cb $rad))
    $pen = New-Object System.Drawing.Pen (C '#1e1e1e'), ([single][math]::Max(1.2, $s * 0.045))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $pts = [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF ($x0 + $cb * 0.24), ($y1 + $cb * 0.52)),
        (New-Object System.Drawing.PointF ($x0 + $cb * 0.43), ($y1 + $cb * 0.71)),
        (New-Object System.Drawing.PointF ($x0 + $cb * 0.77), ($y1 + $cb * 0.31)))
    $g.DrawLines($pen, $pts)
    $lineH = [math]::Max(1.5, $s * 0.075)
    $tx = $x0 + $cb + $s * 0.10
    $g.FillPath((New-Object System.Drawing.SolidBrush (C '#6a6a6a')),
        (RoundPath $tx ($y1 + ($cb - $lineH) / 2) ($s * 0.83 - $tx) $lineH ($lineH / 2)))

    # row 2: empty checkbox + priority gauge (yellow, green, red)
    $bw = [single][math]::Max(1, $s * 0.045)
    $g.DrawPath((New-Object System.Drawing.Pen (C '#9a9a9a'), $bw),
        (RoundPath ($x0 + $bw / 2) ($y2 + $bw / 2) ($cb - $bw) ($cb - $bw) $rad))
    $gap = $s * 0.035
    $sq = (($s * 0.83 - $tx) - 2 * $gap) / 3
    $gy = $y2 + ($cb - $sq) / 2
    $cols = '#e5c07b', '#98c379', '#e06c75'
    for ($j = 0; $j -lt 3; $j++) {
        $g.FillPath((New-Object System.Drawing.SolidBrush (C $cols[$j])),
            (RoundPath ($tx + $j * ($sq + $gap)) $gy $sq $sq ([math]::Max(0.5, $sq * 0.2))))
    }
    $g.Dispose()
    return $bmp
}

# 32-bit DIB entry (BITMAPINFOHEADER + bottom-up BGRA + empty AND mask).
# Small sizes use DIB because .NET Framework's Icon class can't read PNG entries.
function ToDib([System.Drawing.Bitmap]$b) {
    $s = $b.Width
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter $ms
    $bw.Write([uint32]40); $bw.Write([int32]$s); $bw.Write([int32]($s * 2))
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]0)
    $maskRow = [int]([math]::Ceiling($s / 32.0) * 4)
    $bw.Write([uint32]($s * $s * 4 + $maskRow * $s))
    $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([uint32]0); $bw.Write([uint32]0)
    $rect = New-Object System.Drawing.Rectangle 0, 0, $s, $s
    $data = $b.LockBits($rect, 'ReadOnly', ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb))
    $buf = New-Object byte[] ($data.Stride * $s)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $buf, 0, $buf.Length)
    $b.UnlockBits($data)
    for ($y = $s - 1; $y -ge 0; $y--) { $bw.Write($buf, $y * $data.Stride, $s * 4) }
    $bw.Write((New-Object byte[] ($maskRow * $s)))
    $bw.Flush()
    return , $ms.ToArray()
}

$sizes = 16, 24, 32, 48, 256
$pngs = @()
foreach ($s in $sizes) {
    $b = Draw $s
    if ($s -ge 256) {
        $ms = New-Object System.IO.MemoryStream
        $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $blob = $ms.ToArray()
    } else { $blob = ToDib $b }
    if ($s -eq 256 -and $Preview) { $b.Save($Preview) }
    $b.Dispose()
    $pngs += , $blob
}

# ICO container: ICONDIR + ICONDIRENTRY[] + image blobs
$fs = [System.IO.File]::Create($out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()
"wrote $out ($([math]::Round((Get-Item $out).Length / 1KB, 1)) KB)"
