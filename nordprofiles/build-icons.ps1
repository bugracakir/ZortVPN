param([string]$Directory = (Join-Path $PSScriptRoot 'assets'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$destination = (New-Item -ItemType Directory -Path $Directory -Force).FullName

function Draw-Mark([int]$Size, [string]$Kind) {
    $bitmap = [Drawing.Bitmap]::new($Size, $Size, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $canvas = [Drawing.Graphics]::FromImage($bitmap)
    $canvas.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $canvas.ScaleTransform($Size / 64.0, $Size / 64.0)
    $white = [Drawing.Color]::FromArgb(247, 252, 255)
    $mint = [Drawing.Color]::FromArgb(68, 225, 161)
    $ink = if ($Kind -eq 'online') { $mint } else { $white }
    $pen = [Drawing.Pen]::new($ink, 7)
    $pen.StartCap = $pen.EndCap = [Drawing.Drawing2D.LineCap]::Round
    $pen.LineJoin = [Drawing.Drawing2D.LineJoin]::Round
    $dot = [Drawing.SolidBrush]::new($(if ($Kind -eq 'logo') { $mint } else { $ink }))
    try {
        if ($Kind -eq 'logo') {
            $path = [Drawing.Drawing2D.GraphicsPath]::new()
            $path.AddArc(4, 4, 30, 30, 180, 90)
            $path.AddArc(30, 4, 30, 30, 270, 90)
            $path.AddArc(30, 30, 30, 30, 0, 90)
            $path.AddArc(4, 30, 30, 30, 90, 90)
            $path.CloseFigure()
            $fill = [Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(5, 5), [Drawing.Point]::new(60, 60),
                [Drawing.Color]::FromArgb(35, 58, 128), [Drawing.Color]::FromArgb(15, 23, 48))
            try { $canvas.FillPath($fill, $path) } finally { $fill.Dispose(); $path.Dispose() }
        }
        $points = [Drawing.PointF[]]@([Drawing.PointF]::new(19, 19), [Drawing.PointF]::new(45, 19),
            [Drawing.PointF]::new(19, 45), [Drawing.PointF]::new(45, 45))
        $canvas.DrawLines($pen, $points)
        $canvas.FillEllipse($dot, 13, 13, 12, 12)
        $canvas.FillEllipse($dot, 39, 39, 12, 12)
        return $bitmap
    } finally { $dot.Dispose(); $pen.Dispose(); $canvas.Dispose() }
}

function Write-Icon([string]$Name, [string]$Kind, [int[]]$Sizes) {
    $frames = [Collections.Generic.List[byte[]]]::new()
    foreach ($size in $Sizes) {
        $bitmap = Draw-Mark $size $Kind
        $buffer = [IO.MemoryStream]::new()
        $frameWriter = [IO.BinaryWriter]::new($buffer)
        try {
            $maskStride = [int]([Math]::Ceiling($size / 32.0) * 4)
            $mask = [byte[]]::new($maskStride * $size)
            $frameWriter.Write([int]40)
            $frameWriter.Write([int]$size)
            $frameWriter.Write([int]($size * 2))
            $frameWriter.Write([uint16]1)
            $frameWriter.Write([uint16]32)
            $frameWriter.Write([int]0)
            $frameWriter.Write([int]($size * $size * 4 + $mask.Length))
            for ($header = 0; $header -lt 4; $header++) { $frameWriter.Write([int]0) }
            for ($y = $size - 1; $y -ge 0; $y--) {
                for ($x = 0; $x -lt $size; $x++) {
                    $pixel = $bitmap.GetPixel($x, $y)
                    $frameWriter.Write($pixel.ToArgb())
                    if ($pixel.A -eq 0) {
                        $index = ($size - 1 - $y) * $maskStride + ($x -shr 3)
                        $mask[$index] = $mask[$index] -bor (128 -shr ($x % 8))
                    }
                }
            }
            $frameWriter.Write($mask)
            $frameWriter.Flush()
            $frames.Add($buffer.ToArray())
            if ($Kind -eq 'logo' -and $size -eq 256) {
                $bitmap.Save((Join-Path $destination 'ZortVPN-logo.png'), [Drawing.Imaging.ImageFormat]::Png)
            }
        } finally { $frameWriter.Dispose(); $bitmap.Dispose() }
    }
    $stream = [IO.File]::Create((Join-Path $destination $Name))
    $writer = [IO.BinaryWriter]::new($stream)
    try {
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]$frames.Count)
        $offset = 6 + 16 * $frames.Count
        for ($i = 0; $i -lt $frames.Count; $i++) {
            $dimension = [byte]($Sizes[$i] % 256)
            $writer.Write($dimension)
            $writer.Write($dimension)
            $writer.Write([uint16]0)
            $writer.Write([uint16]1)
            $writer.Write([uint16]32)
            $writer.Write([uint32]$frames[$i].Length)
            $writer.Write([uint32]$offset)
            $offset += $frames[$i].Length
        }
        foreach ($frame in $frames) { $writer.Write($frame) }
    } finally { $writer.Dispose() }
}

Write-Icon 'ZortVPN.ico' 'logo' @(16, 24, 32, 48, 64, 128, 256)
Write-Icon 'TrayOffline.ico' 'offline' @(16, 20, 24, 32, 48)
Write-Icon 'TrayOnline.ico' 'online' @(16, 20, 24, 32, 48)
