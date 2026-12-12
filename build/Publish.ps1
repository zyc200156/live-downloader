#requires -Version 7.2
# Run from any folder on Windows x64. Only the build machine needs a .NET SDK.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not $IsWindows -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
    throw 'Build on Windows x64.'
}
$root = Split-Path $PSScriptRoot -Parent
$cache = Join-Path $root '.build-cache'
$artifacts = Join-Path $root '.artifacts'
$stage = Join-Path $artifacts ("publish-" + [Guid]::NewGuid().ToString('N'))
$licenses = Join-Path $stage 'licenses'
$desktopVersion = '10.0.16'
$tool = Get-Content -LiteralPath "$root/src/LiveDownloader.Core/yt-dlp.json" -Raw | ConvertFrom-Json
$version = ([xml](Get-Content -LiteralPath "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version

function Get-VerifiedAsset([string]$Name, [string]$Url, [string]$Hash) {
    $dest = Join-Path $cache $Name
    if (!(Test-Path -LiteralPath $dest)) {
        $temp = "$dest.$([Guid]::NewGuid().ToString('N')).tmp"
        try {
            Invoke-WebRequest -Uri $Url -OutFile $temp -MaximumRetryCount 3 -RetryIntervalSec 3
            if ((Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ne $Hash) {
                throw "Unexpected checksum for $Name"
            }
            Move-Item -LiteralPath $temp -Destination $dest
        } finally {
            if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
        }
    }
    if ((Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash -ne $Hash) {
        throw "Cached $Name failed verification. Inspect the file in .build-cache."
    }
}

function Invoke-DotNetBuildStep {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) failed ($LASTEXITCODE)" }
}

Push-Location -LiteralPath $root
try {
    New-Item -ItemType Directory -Force -Path $cache, $stage | Out-Null
    if (!$env:NUGET_PACKAGES) { $env:NUGET_PACKAGES = Join-Path $cache 'packages' }
    $ytSource = "https://raw.githubusercontent.com/yt-dlp/yt-dlp/$($tool.version)"
    $ytRelease = "https://github.com/yt-dlp/yt-dlp/releases/download/$($tool.version)"
    Get-VerifiedAsset 'yt-dlp.exe' "$ytRelease/yt-dlp.exe" $tool.sha256
    Get-VerifiedAsset 'yt-dlp-LICENSE' "$ytSource/LICENSE" $tool.licenseSha256
    Get-VerifiedAsset 'yt-dlp-THIRD_PARTY_LICENSES.txt' "$ytSource/THIRD_PARTY_LICENSES.txt" $tool.noticesSha256
    Get-VerifiedAsset 'wpf-notices.txt' "https://raw.githubusercontent.com/dotnet/wpf/v$desktopVersion/THIRD-PARTY-NOTICES.TXT" `
        'D23DBA2FEE20C6B59D8F7088EE9ED372459C952A319B7CA90F3EEC370CC76EB9'
    Get-VerifiedAsset 'winforms-notices.txt' "https://raw.githubusercontent.com/dotnet/winforms/v$desktopVersion/THIRD-PARTY-NOTICES.TXT" `
        '5A412B38EFAE0B162DC0893B319023F4CD14A8985A0F9F9AE01AC052B37A36EB'

    Invoke-DotNetBuildStep build LiveDownloader.slnx -c Release --nologo
    Invoke-DotNetBuildStep run --project tests/LiveDownloader.Tests -c Release --no-build -- --tool "$cache/yt-dlp.exe"
    Invoke-DotNetBuildStep publish src/LiveDownloader.App/LiveDownloader.App.csproj -c Release -r win-x64 `
        --self-contained true -o $stage "-p:RuntimeFrameworkVersion=$desktopVersion" `
        '-p:PublishSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' '-p:EnableCompressionInSingleFile=true' `
        '-p:DebugType=None' '-p:DebugSymbols=false' '-p:SatelliteResourceLanguages=zh-Hans%3Bzh-Hant%3Ben'

    if (!(Test-Path -LiteralPath "$stage/LiveDownloader.exe") -or
        (Get-FileHash -LiteralPath "$stage/tools/yt-dlp.exe").Hash -ne $tool.sha256) {
        throw 'Missing application or incorrect parser in published folder.'
    }
    New-Item -ItemType Directory -Path $licenses | Out-Null
    $runtime = Join-Path $env:NUGET_PACKAGES "microsoft.netcore.app.runtime.win-x64/$desktopVersion"
    $desktop = Join-Path $env:NUGET_PACKAGES "microsoft.windowsdesktop.app.runtime.win-x64/$desktopVersion"
    Copy-Item -LiteralPath "$runtime/LICENSE.TXT" -Destination "$licenses/dotnet-LICENSE.txt"
    Copy-Item -LiteralPath "$runtime/THIRD-PARTY-NOTICES.TXT" -Destination "$licenses/dotnet-NOTICES.txt"
    Copy-Item -LiteralPath "$desktop/LICENSE" -Destination "$licenses/windowsdesktop-LICENSE.txt"
    Copy-Item -LiteralPath "$cache/wpf-notices.txt", "$cache/winforms-notices.txt", "$cache/yt-dlp-THIRD_PARTY_LICENSES.txt" -Destination $licenses
    Copy-Item -LiteralPath "$cache/yt-dlp-LICENSE" -Destination "$licenses/yt-dlp-LICENSE.txt"
    Copy-Item -LiteralPath "$root/design/review/LICENSE-lucide.txt", "$PSScriptRoot/SOURCES.txt" -Destination $licenses
    Copy-Item -LiteralPath "$PSScriptRoot/Readme.txt" -Destination $stage

    $name = "LiveDownloader-$version-win-x64.zip"
    $zip = Join-Path $artifacts $name
    $tempZip = "$stage.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $tempZip, [IO.Compression.CompressionLevel]::Optimal, $false)
    Move-Item -LiteralPath $tempZip -Destination $zip -Force
    $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText("$zip.sha256", "$hash  $name`n", [Text.UTF8Encoding]::new($false))
    Write-Host "$hash  $zip"
} finally {
    Pop-Location
}
