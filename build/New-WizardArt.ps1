#requires -Version 7.2
# Render the project logo and the signal curves from design/review/setup.js at 4x wizard resolution.
using namespace System.Drawing
using namespace System.Drawing.Drawing2D
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'
$surface = [Bitmap]::new(656, 1256)
$canvas = [Graphics]::FromImage($surface)
$icon = [Image]::FromFile((Resolve-Path -LiteralPath "$PSScriptRoot/../design/icon/live-downloader.png").Path)
$background = [LinearGradientBrush]::new([Point]::new(0, 0), [Point]::new(656, 1256),
    [Color]::FromArgb(21, 56, 53), [Color]::FromArgb(11, 29, 34))
$dot = [SolidBrush]::new([Color]::FromArgb(44, 109, 237, 198))
$ink = [SolidBrush]::new([Color]::FromArgb(242, 249, 250))
$muted = [SolidBrush]::new([Color]::FromArgb(173, 209, 204))
$brand = [Font]::new('Segoe UI', 89, [FontStyle]::Bold, [GraphicsUnit]::Pixel)
$caption = [Font]::new('Segoe UI', 41, [FontStyle]::Regular, [GraphicsUnit]::Pixel)
try {
    $canvas.SmoothingMode = [SmoothingMode]::AntiAlias
    $canvas.InterpolationMode = [InterpolationMode]::HighQualityBicubic
    $canvas.TextRenderingHint = [Text.TextRenderingHint]::AntiAliasGridFit
    $canvas.FillRectangle($background, 0, 0, 656, 1256)
    for ($y = 26; $y -lt 1256; $y += 42) {
        for ($x = 30; $x -lt 656; $x += 42) {
            if ($y + 0.67 * $x -gt 760) { $canvas.FillEllipse($dot, $x, $y, 4, 4) }
        }
    }
    $canvas.DrawImage($icon, 75, 130, 196, 196)
    $canvas.DrawString('Live', $brand, $ink, 62, 362)
    $canvas.DrawString('Downloader', $brand, $ink, 62, 462)
    $canvas.DrawString('Windows  ·  x64', $caption, $muted, 70, 608)
    $canvas.TranslateTransform(0, 716)
    $canvas.ScaleTransform(2.54, 2.54)
    foreach ($i in 0..27) {
        $t = $i / 27.0
        $wave = [Pen]::new([Color]::FromArgb([int](225-180*$t), 110, 240, 207), 0.95)
        try {
            $canvas.DrawBeziers($wave, [PointF[]]@(
                [PointF]::new(-8, (65+90*$t)), [PointF]::new(55, (60+140*$t)),
                [PointF]::new(60, (235-166*$t)), [PointF]::new(129, (116-24*$t)),
                [PointF]::new(198, (-3+118*$t)), [PointF]::new(213, (24+195*$t)), [PointF]::new(269, (81-56*$t))
            ))
        } finally { $wave.Dispose() }
    }
    $surface.Save($Destination, [Imaging.ImageFormat]::Png)
}
finally {
    foreach ($part in $caption, $brand, $muted, $ink, $dot, $background, $icon, $canvas, $surface) { $part.Dispose() }
}
