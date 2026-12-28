param(
    [string]$OutputDir = "$PSScriptRoot\..\assets"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.Drawing

if (-not (Test-Path $OutputDir)) {
    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
}

function New-RoundedRectPath {
    param([float]$X, [float]$Y, [float]$W, [float]$H, [float]$R)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $R * 2
    if ($d -gt $W) { $d = $W }
    if ($d -gt $H) { $d = $H }
    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc($X + $W - $d, $Y, $d, $d, 270, 90)
    $path.AddArc($X + $W - $d, $Y + $H - $d, $d, $d, 0, 90)
    $path.AddArc($X, $Y + $H - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Render-IconBitmap {
    param([int]$Size)

    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = $Size / 256.0

    # AM5-style pin ticks (omit at tiny 16px to keep silhouette super crisp)
    if ($Size -ge 24) {
        $pinBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(230, 201, 162, 75))
        $positions = @(64, 92, 122, 152, 180)
        foreach ($p in $positions) {
            $t = New-RoundedRectPath ($p*$s) (10*$s) (12*$s) (16*$s) (4*$s)
            $g.FillPath($pinBrush, $t); $t.Dispose()
            $b = New-RoundedRectPath ($p*$s) (230*$s) (12*$s) (16*$s) (4*$s)
            $g.FillPath($pinBrush, $b); $b.Dispose()
            $l = New-RoundedRectPath (10*$s) ($p*$s) (16*$s) (12*$s) (4*$s)
            $g.FillPath($pinBrush, $l); $l.Dispose()
            $r = New-RoundedRectPath (230*$s) ($p*$s) (16*$s) (12*$s) (4*$s)
            $g.FillPath($pinBrush, $r); $r.Dispose()
        }
        $pinBrush.Dispose()
    }

    # Outer substrate
    $pad = if ($Size -le 16) { 8 * $s } else { 24 * $s }
    $boxW = 256 * $s - 2 * $pad
    $subPath = New-RoundedRectPath $pad $pad $boxW $boxW (28 * $s)
    $subX2 = [float]($pad + $boxW)
    $subBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF([float]$pad, [float]$pad)),
        (New-Object System.Drawing.PointF($subX2, $subX2)),
        [System.Drawing.Color]::FromArgb(255, 35, 39, 48),
        [System.Drawing.Color]::FromArgb(255, 20, 23, 29)
    )
    $g.FillPath($subBrush, $subPath)
    $borderWidth = [Math]::Max(1.0, 6.0 * $s)
    $subPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 92, 102, 118), $borderWidth)
    $g.DrawPath($subPen, $subPath)
    $subBrush.Dispose(); $subPen.Dispose(); $subPath.Dispose()

    # Inner IHS frame
    if ($Size -ge 24) {
        $ihsPath = New-RoundedRectPath (44*$s) (44*$s) (168*$s) (168*$s) (18*$s)
        $ihsBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 15, 18, 23))
        $ihsPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 47, 54, 67), [Math]::Max(1.0, 3.0*$s))
        $g.FillPath($ihsBrush, $ihsPath)
        $g.DrawPath($ihsPen, $ihsPath)
        $ihsBrush.Dispose(); $ihsPen.Dispose(); $ihsPath.Dispose()
    }

    # CCD0 (Orange / Amber)
    $ccd0X = if ($Size -le 16) { 38 * $s } else { 58 * $s }
    $ccd0Y = if ($Size -le 16) { 42 * $s } else { 58 * $s }
    $ccdW  = if ($Size -le 16) { 82 * $s } else { 64 * $s }
    $ccdH  = if ($Size -le 16) { 132 * $s } else { 106 * $s }
    $ccd1X = if ($Size -le 16) { 136 * $s } else { 134 * $s }

    $ccd0Path = New-RoundedRectPath $ccd0X $ccd0Y $ccdW $ccdH (10*$s)
    $ccd0Brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF([float]$ccd0X, [float]$ccd0Y)),
        (New-Object System.Drawing.PointF([float]($ccd0X + $ccdW), [float]($ccd0Y + $ccdH))),
        [System.Drawing.Color]::FromArgb(255, 255, 122, 41),
        [System.Drawing.Color]::FromArgb(255, 245, 158, 11)
    )
    $g.FillPath($ccd0Brush, $ccd0Path)
    $ccd0Brush.Dispose(); $ccd0Path.Dispose()

    # CCD1 (Cool Slate / Blue)
    $ccd1Path = New-RoundedRectPath $ccd1X $ccd0Y $ccdW $ccdH (10*$s)
    $ccd1Brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF([float]$ccd1X, [float]$ccd0Y)),
        (New-Object System.Drawing.PointF([float]($ccd1X + $ccdW), [float]($ccd0Y + $ccdH))),
        [System.Drawing.Color]::FromArgb(255, 56, 189, 248),
        [System.Drawing.Color]::FromArgb(255, 59, 130, 246)
    )
    $g.FillPath($ccd1Brush, $ccd1Path)
    $ccd1Brush.Dispose(); $ccd1Path.Dispose()

    # Subtle core grid on CCD0 & CCD1 (when legible)
    if ($Size -ge 48) {
        $coreBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(62, 255, 255, 255))
        $ys = @(68, 91, 114, 137)
        foreach ($yy in $ys) {
            foreach ($xx in @(66, 94, 142, 170)) {
                $cp = New-RoundedRectPath ($xx*$s) ($yy*$s) (20*$s) (16*$s) (3*$s)
                $g.FillPath($coreBrush, $cp); $cp.Dispose()
            }
        }
        $coreBrush.Dispose()
    }

    # I/O Die bar
    $iodX = if ($Size -le 16) { 38 * $s } else { 58 * $s }
    $iodY = if ($Size -le 16) { 188 * $s } else { 176 * $s }
    $iodW = if ($Size -le 16) { 180 * $s } else { 140 * $s }
    $iodH = if ($Size -le 16) { 28 * $s } else { 22 * $s }

    $iodPath = New-RoundedRectPath $iodX $iodY $iodW $iodH (7*$s)
    $iodBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF([float]$iodX, [float]$iodY)),
        (New-Object System.Drawing.PointF([float]($iodX + $iodW), [float]$iodY)),
        [System.Drawing.Color]::FromArgb(255, 71, 85, 105),
        [System.Drawing.Color]::FromArgb(255, 100, 116, 139)
    )
    $g.FillPath($iodBrush, $iodPath)
    $iodBrush.Dispose(); $iodPath.Dispose()

    if ($Size -ge 32) {
        $dot0 = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 245, 158, 11))
        $dot1 = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 56, 189, 248))
        $bar  = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(140, 203, 213, 225))
        $g.FillEllipse($dot0, (72*$s), (183*$s), (8*$s), (8*$s))
        $g.FillEllipse($dot1, (176*$s), (183*$s), (8*$s), (8*$s))
        $bp = New-RoundedRectPath (94*$s) (184*$s) (68*$s) (6*$s) (3*$s)
        $g.FillPath($bar, $bp); $bp.Dispose()
        $dot0.Dispose(); $dot1.Dispose(); $bar.Dispose()
    }

    $g.Dispose()
    return $bmp
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$pngBytesList = New-Object System.Collections.Generic.List[byte[]]

foreach ($sz in $sizes) {
    $bmp = Render-IconBitmap -Size $sz
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngBytesList.Add($ms.ToArray())
    $ms.Dispose()

    if ($sz -eq 256) {
        $bmp.Save((Join-Path $OutputDir "app.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    }
    if ($sz -eq 48) {
        $bmp.Save((Join-Path $OutputDir "Square44x44Logo.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    }
    $bmp.Dispose()
}

# Write multi-resolution PNG-encoded ICO
$icoPath = Join-Path $OutputDir "app.ico"
$fs = [System.IO.File]::Open($icoPath, [System.IO.FileMode]::Create)
$bw = New-Object System.IO.BinaryWriter($fs)

# ICONDIR header
$bw.Write([uint16]0)                    # Reserved
$bw.Write([uint16]1)                    # Type = 1 (icon)
$bw.Write([uint16]$sizes.Count)         # Image count

$offset = 6 + (16 * $sizes.Count)
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]
    $data = $pngBytesList[$i]
    $dimByte = if ($sz -ge 256) { [byte]0 } else { [byte]$sz }
    $bw.Write($dimByte)                 # Width
    $bw.Write($dimByte)                 # Height
    $bw.Write([byte]0)                  # Color count
    $bw.Write([byte]0)                  # Reserved
    $bw.Write([uint16]1)                # Planes
    $bw.Write([uint16]32)               # Bit count
    $bw.Write([uint32]$data.Length)     # Size in bytes
    $bw.Write([uint32]$offset)          # Image offset
    $offset += $data.Length
}

foreach ($data in $pngBytesList) {
    $bw.Write($data)
}

$bw.Flush()
$bw.Dispose()
$fs.Dispose()

Write-Host "Generated $icoPath ($((Get-Item $icoPath).Length) bytes) with $($sizes.Count) resolutions."
