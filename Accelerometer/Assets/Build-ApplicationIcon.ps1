param(
    [string]$Source = (Join-Path $PSScriptRoot 'Accelerometer.png'),
    [string]$Destination = (Join-Path $PSScriptRoot 'Accelerometer.ico')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function Draw-SourceImage {
    param([string]$Path)

    function New-RoundedRectPath {
        param(
            [int]$X,
            [int]$Y,
            [int]$Width,
            [int]$Height,
            [int]$Radius
        )
        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $diameter = $Radius * 2
        $arc = New-Object System.Drawing.Rectangle($X, $Y, $diameter, $diameter)
        $path.AddArc($arc, 180, 90)
        $arc.X = $X + $Width - $diameter
        $path.AddArc($arc, 270, 90)
        $arc.Y = $Y + $Height - $diameter
        $path.AddArc($arc, 0, 90)
        $arc.X = $X
        $path.AddArc($arc, 90, 90)
        $path.CloseFigure()
        return $path
    }

    $size = 256
    $bitmap = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $graphics.Clear([System.Drawing.Color]::Transparent)

    $badge = New-Object System.Drawing.Drawing2D.GraphicsPath
    $badgeRect = New-Object System.Drawing.Rectangle(10, 10, 236, 236)
    $badge.AddArc($badgeRect.X, $badgeRect.Y, 54, 54, 180, 90)
    $badge.AddArc($badgeRect.Right - 54, $badgeRect.Y, 54, 54, 270, 90)
    $badge.AddArc($badgeRect.Right - 54, $badgeRect.Bottom - 54, 54, 54, 0, 90)
    $badge.AddArc($badgeRect.X, $badgeRect.Bottom - 54, 54, 54, 90, 90)
    $badge.CloseFigure()
    $gradient = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.Point(10, 10)),
        (New-Object System.Drawing.Point(246, 246)),
        [System.Drawing.Color]::FromArgb(255, 31, 52, 75),
        [System.Drawing.Color]::FromArgb(255, 8, 24, 42))
    $graphics.FillPath($gradient, $badge)
    $outline = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 54, 201, 224), 5)
    $graphics.DrawPath($outline, $badge)

    $cyan = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 73, 214, 238), 10)
    $cyan.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $cyan.EndCap = [System.Drawing.Drawing2D.LineCap]::ArrowAnchor
    $blue = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 104, 159, 205), 10)
    $blue.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $blue.EndCap = [System.Drawing.Drawing2D.LineCap]::ArrowAnchor
    $white = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 231, 242, 248), 10)
    $white.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $white.EndCap = [System.Drawing.Drawing2D.LineCap]::ArrowAnchor

    $graphics.DrawLine($cyan, 128, 128, 128, 62)
    $graphics.DrawLine($blue, 128, 128, 73, 169)
    $graphics.DrawLine($white, 128, 128, 188, 169)

    $chip = New-Object System.Drawing.Rectangle(101, 101, 54, 54)
    $chipBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 13, 34, 53))
    $chipPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 196, 222, 232), 4)
    $chipPath = New-RoundedRectPath -X $chip.X -Y $chip.Y -Width $chip.Width -Height $chip.Height -Radius 12
    $graphics.FillPath($chipBrush, $chipPath)
    $graphics.DrawPath($chipPen, $chipPath)

    $hubBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 73, 214, 238))
    $graphics.FillEllipse($hubBrush, 116, 116, 24, 24)

    $tickBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 165, 199, 215))
    foreach ($point in @(
        (New-Object System.Drawing.Rectangle(126, 91, 4, 10)),
        (New-Object System.Drawing.Rectangle(126, 155, 4, 10)),
        (New-Object System.Drawing.Rectangle(91, 126, 10, 4)),
        (New-Object System.Drawing.Rectangle(155, 126, 10, 4)))) {
        $graphics.FillRectangle($tickBrush, $point)
    }

    $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)

    $tickBrush.Dispose()
    $hubBrush.Dispose()
    $chipPath.Dispose()
    $chipPen.Dispose()
    $chipBrush.Dispose()
    $white.Dispose()
    $blue.Dispose()
    $cyan.Dispose()
    $outline.Dispose()
    $gradient.Dispose()
    $badge.Dispose()
    $graphics.Dispose()
    $bitmap.Dispose()
}

$sizes = @(16, 20, 24, 32, 40, 48, 64, 96, 128, 256)

Draw-SourceImage -Path $Source

$frames = New-Object 'System.Collections.Generic.List[byte[]]'
$sourceImage = [System.Drawing.Image]::FromFile([System.IO.Path]::GetFullPath($Source))
try {
    foreach ($size in $sizes) {
        $bitmap = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        $stream = New-Object System.IO.MemoryStream
        try {
            $graphics.Clear([System.Drawing.Color]::Transparent)
            $graphics.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
            $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $graphics.DrawImage($sourceImage, (New-Object System.Drawing.Rectangle(0, 0, $size, $size)))
            $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Bmp)
            $bmp = $stream.ToArray()
            $pixelOffset = [BitConverter]::ToInt32($bmp, 10)
            if ([BitConverter]::ToInt32($bmp, 14) -ne 40 -or [BitConverter]::ToInt16($bmp, 28) -ne 32) {
                throw 'Expected a 32-bit BITMAPINFOHEADER image.'
            }
            $pixelBytes = $size * $size * 4
            $maskStride = [int]([Math]::Ceiling($size / 32.0) * 4)
            $maskBytes = $maskStride * $size
            $frame = New-Object byte[] (40 + $pixelBytes + $maskBytes)
            [Buffer]::BlockCopy($bmp, 14, $frame, 0, 40)
            [Buffer]::BlockCopy([BitConverter]::GetBytes([int]($size * 2)), 0, $frame, 8, 4)
            [Buffer]::BlockCopy([BitConverter]::GetBytes([int]($pixelBytes + $maskBytes)), 0, $frame, 20, 4)
            [Buffer]::BlockCopy($bmp, $pixelOffset, $frame, 40, $pixelBytes)
            for ($y = 0; $y -lt $size; $y++) {
                for ($x = 0; $x -lt $size; $x++) {
                    if ($frame[40 + ($y * $size + $x) * 4 + 3] -eq 0) {
                        $maskIndex = 40 + $pixelBytes + $y * $maskStride + [int][Math]::Floor($x / 8.0)
                        $frame[$maskIndex] = $frame[$maskIndex] -bor (128 -shr ($x % 8))
                    }
                }
            }
            $frames.Add($frame)
        } finally { $stream.Dispose(); $graphics.Dispose(); $bitmap.Dispose() }
    }
} finally { $sourceImage.Dispose() }

$file = [System.IO.File]::Create([System.IO.Path]::GetFullPath($Destination))
$writer = New-Object System.IO.BinaryWriter($file)
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $dimension = if ($sizes[$i] -eq 256) { 0 } else { $sizes[$i] }
        $writer.Write([byte]$dimension)
        $writer.Write([byte]$dimension)
        $writer.Write([byte]0)
        $writer.Write([byte]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$frames[$i].Length)
        $writer.Write([uint32]$offset)
        $offset += $frames[$i].Length
    }
    foreach ($frame in $frames) { $writer.Write([byte[]]$frame) }
} finally { $writer.Dispose(); $file.Dispose() }
Write-Host "Application icon created: $Destination"
