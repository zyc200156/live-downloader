#requires -Version 7.2
# Each rendition has a timecode and one audible pulse per second.
param()
$ErrorActionPreference = 'Stop'
$cache = Join-Path (Split-Path $PSScriptRoot -Parent) '.build-cache'
$folder = Join-Path $cache ("signal-" + [guid]::NewGuid().ToString('N'))
$large = Join-Path $folder 'large'

function New-SignalRendition([string]$Path, [string]$Size, [int]$Rate, [int]$Quality, [int]$Tone) {
    Push-Location -LiteralPath $Path
    try {
        & "$cache/ffmpeg.exe" -v error -nostdin -f lavfi -i "testsrc2=size=$Size`:rate=$Rate" `
            -f lavfi -i "sine=frequency=$Tone`:beep_factor=3:sample_rate=48000" `
            -t 90 -c:v mpeg4 -q:v $Quality -g $Rate -bf 0 -sc_threshold 1000000000 -c:a aac -b:a 80k `
            -f hls -hls_time 1 -hls_list_size 0 -hls_segment_type fmp4 -hls_fmp4_init_filename init.mp4 `
            -hls_segment_filename 's%03d.m4s' signal.m3u8
        if ($LASTEXITCODE -ne 0 -or @(Get-ChildItem -File -Filter '*.m4s').Count -ne 90) {
            throw "Could not create the local clock sample ($Size)."
        }
    } finally {
        Pop-Location
    }
}

New-Item -ItemType Directory -Path $large | Out-Null
try {
    New-SignalRendition $folder '320x180' 25 7 330
    New-SignalRendition $large '640x360' 30 10 440
    [IO.Compression.ZipFile]::CreateFromDirectory($folder, "$folder.zip", [IO.Compression.CompressionLevel]::Fastest, $false)
    Move-Item -LiteralPath "$folder.zip" -Destination "$cache/test-signal.zip" -Force
} finally {
    # These two folders were created for this invocation only.
    foreach ($path in @($large, $folder)) {
        Get-ChildItem -LiteralPath $path -File | Remove-Item
        Remove-Item -LiteralPath $path
    }
}
