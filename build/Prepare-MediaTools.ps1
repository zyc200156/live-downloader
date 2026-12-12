#requires -Version 7.2
# Input must be the output of build/ffmpeg.sh from the pinned FFmpeg source.
param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference = 'Stop'
$cache = Join-Path (Split-Path $PSScriptRoot -Parent) '.build-cache'
New-Item -ItemType Directory -Path $cache -Force | Out-Null
$digests = [ordered]@{ version = '9.1' }
foreach ($name in 'ffmpeg.exe', 'ffprobe.exe') {
    $source = Join-Path $Directory $name
    $target = Join-Path $cache $name
    $message = & $source -version 2>&1
    if ($LASTEXITCODE -ne 0 -or $message[0] -notmatch '^ff(mpeg|probe) version 9\.1 ') {
        throw "Unexpected version of $name"
    }
    # Test recordings hold the verified executables open. Do not replace identical files.
    $hash = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
    if (!(Test-Path -LiteralPath $target) -or (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $hash) {
        Copy-Item -LiteralPath $source -Destination $target -Force
        if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $hash) {
            throw "Copy verification failed for $name"
        }
    }
    $digests[$name] = $hash.ToLowerInvariant()
}
$digests | ConvertTo-Json | Set-Content -LiteralPath "$cache/media-tools.json" -Encoding utf8NoBOM
