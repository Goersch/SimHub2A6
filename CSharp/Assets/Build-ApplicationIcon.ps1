param(
    [string]$Source = (Join-Path $PSScriptRoot 'SimHub2SimRig.png'),
    [string]$Destination = (Join-Path $PSScriptRoot 'SimHub2SimRig.ico')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# Supply Explorer, window captions and scaled taskbars without requiring
# an image-processing package. Classic 32-bit DIB frames preserve alpha and
# remain compatible with System.Drawing.Icon in .NET Framework.
$sizes = @(16, 20, 24, 32, 40, 48, 64, 96, 128, 256)
$frames = New-Object 'System.Collections.Generic.List[byte[]]'
$sourceImage = [System.Drawing.Image]::FromFile([System.IO.Path]::GetFullPath($Source))
try {
    foreach ($size in $sizes) {
        $bitmap = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        $stream = New-Object System.IO.MemoryStream
        try {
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
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $dimension = if ($sizes[$i] -eq 256) { 0 } else { $sizes[$i] }
        $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
        $writer.Write([byte]0); $writer.Write([byte]0)
        $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([uint32]$frames[$i].Length); $writer.Write([uint32]$offset)
        $offset += $frames[$i].Length
    }
    foreach ($frame in $frames) { $writer.Write([byte[]]$frame) }
} finally { $writer.Dispose(); $file.Dispose() }
Write-Host "Application icon created: $Destination"
