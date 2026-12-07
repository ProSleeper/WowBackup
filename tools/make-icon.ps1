# 앱 아이콘(client\Resources\app.ico)을 그린다. 결과 파일은 저장소에 커밋되어 있으니 모양을 바꿀 때만 실행.
# Draws the app icon (client\Resources\app.ico). The .ico is committed; run only to change the design.
#
# 모양: 파란 둥근 사각형 + 흰 원형 화살표(백업·복원) + 가운데 점.

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$out = Join-Path (Split-Path $PSScriptRoot -Parent) 'client\Resources\app.ico'

function New-IconPng([int]$size) {
    $bmp = New-Object Drawing.Bitmap $size, $size, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([Drawing.Color]::Transparent)

    # 배경: 둥근 사각형
    $s = [single]$size
    $pad = [Math]::Max(0.5, $s * 0.03)
    $r = $s * 0.22
    $w = $s - 2 * $pad
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $path.AddArc($pad, $pad, 2 * $r, 2 * $r, 180, 90)
    $path.AddArc($pad + $w - 2 * $r, $pad, 2 * $r, 2 * $r, 270, 90)
    $path.AddArc($pad + $w - 2 * $r, $pad + $w - 2 * $r, 2 * $r, 2 * $r, 0, 90)
    $path.AddArc($pad, $pad + $w - 2 * $r, 2 * $r, 2 * $r, 90, 90)
    $path.CloseFigure()
    $bg = New-Object Drawing.Drawing2D.LinearGradientBrush ((New-Object Drawing.PointF 0, 0), (New-Object Drawing.PointF 0, $s),
        [Drawing.Color]::FromArgb(255, 0x3B, 0x7C, 0xF0), [Drawing.Color]::FromArgb(255, 0x1F, 0x56, 0xC9))
    $g.FillPath($bg, $path)

    # 원형 화살표: 원의 300도, 끝에 화살촉
    $cx = $s / 2; $cy = $s / 2
    $rad = $s * 0.27
    $thick = [Math]::Max(1.6, $s * 0.105)
    $pen = New-Object Drawing.Pen ([Drawing.Color]::White), $thick
    $pen.StartCap = 'Flat'; $pen.EndCap = 'Flat'
    $start = -60.0; $sweep = 285.0
    $g.DrawArc($pen, $cx - $rad, $cy - $rad, 2 * $rad, 2 * $rad, $start, $sweep)

    # 화살촉: 호 끝(시계 방향 진행) 지점에서 진행 방향으로 삼각형
    $endDeg = ($start + $sweep) * [Math]::PI / 180
    $ex = $cx + $rad * [Math]::Cos($endDeg); $ey = $cy + $rad * [Math]::Sin($endDeg)
    $tx = -[Math]::Sin($endDeg); $ty = [Math]::Cos($endDeg)      # 진행 방향(접선)
    $nx = [Math]::Cos($endDeg); $ny = [Math]::Sin($endDeg)       # 바깥 방향
    $head = $thick * 1.55
    $len = $thick * 1.7
    $pts = @(
        (New-Object Drawing.PointF ([single]($ex + $nx * $head)), ([single]($ey + $ny * $head))),
        (New-Object Drawing.PointF ([single]($ex - $nx * $head)), ([single]($ey - $ny * $head))),
        (New-Object Drawing.PointF ([single]($ex + $tx * $len)), ([single]($ey + $ty * $len)))
    )
    $g.FillPolygon([Drawing.Brushes]::White, $pts)

    # 가운데 점
    $dot = $s * 0.075
    if ($size -ge 24) { $g.FillEllipse([Drawing.Brushes]::White, $cx - $dot, $cy - $dot, 2 * $dot, 2 * $dot) }

    $g.Dispose()
    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = foreach ($sz in $sizes) { , (New-IconPng $sz) }

# ICO 파일: 헤더 + 항목 + PNG 데이터 (윈도우 Vista 이후 PNG 항목 지원)
$fs = New-Object IO.MemoryStream
$bw = New-Object IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $data = $images[$i]
    $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$data.Length); $bw.Write([uint32]$offset)
    $offset += $data.Length
}
foreach ($data in $images) { $bw.Write($data) }
$bw.Flush()
[IO.File]::WriteAllBytes($out, $fs.ToArray())
"{0}  ({1:N1} KB, {2}개 크기)" -f $out, ($fs.Length / 1KB), $sizes.Count

# 미리보기용 PNG (확인용, 커밋하지 않음)
$preview = Join-Path $PSScriptRoot '.dev\icon-preview'
New-Item -ItemType Directory -Force $preview | Out-Null
for ($i = 0; $i -lt $sizes.Count; $i++) { [IO.File]::WriteAllBytes((Join-Path $preview "icon-$($sizes[$i]).png"), $images[$i]) }
