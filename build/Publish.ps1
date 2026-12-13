#requires -Version 7.2
# Run from any folder on Windows x64. The end user needs neither the SDK nor MSYS2.
[CmdletBinding()]
param(
    [string]$MsysBash = 'C:\msys64\usr\bin\bash.exe',
    [string]$MediaDirectory,
    [switch]$TestClipboard,
    [switch]$TestInstaller
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not $IsWindows -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
    throw 'Build on Windows x64.'
}
$root = Split-Path $PSScriptRoot -Parent
if ($MediaDirectory) { $MediaDirectory = (Resolve-Path -LiteralPath $MediaDirectory).Path }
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
    $compiler = 'tools.innosetup.7.1.1.nupkg'
    Get-VerifiedAsset $compiler "https://api.nuget.org/v3-flatcontainer/tools.innosetup/7.1.1/$compiler" `
        '116CC1548C861F2F9BB9AEF9B3017ED834E49804B6435853A8B6BA2E8F76BA67'
    Get-VerifiedAsset 'yt-dlp.exe' "$ytRelease/yt-dlp.exe" $tool.sha256
    # A separately pinned, real upstream binary for update tests only. It must never enter the payload.
    $reference = Get-Content -LiteralPath "$root/tests/LiveDownloader.Tests/Fixtures/yt-dlp-release.json" -Raw | ConvertFrom-Json
    $testParser = "yt-dlp-$($reference.Version)-test.exe"
    Get-VerifiedAsset $testParser "https://github.com/yt-dlp/yt-dlp/releases/download/$($reference.Version)/yt-dlp.exe" $reference.Sha256
    Get-VerifiedAsset 'yt-dlp-LICENSE' "$ytSource/LICENSE" $tool.licenseSha256
    Get-VerifiedAsset 'yt-dlp-THIRD_PARTY_LICENSES.txt' "$ytSource/THIRD_PARTY_LICENSES.txt" $tool.noticesSha256
    Get-VerifiedAsset 'wpf-notices.txt' "https://raw.githubusercontent.com/dotnet/wpf/v$desktopVersion/THIRD-PARTY-NOTICES.TXT" `
        'D23DBA2FEE20C6B59D8F7088EE9ED372459C952A319B7CA90F3EEC370CC76EB9'
    Get-VerifiedAsset 'winforms-notices.txt' "https://raw.githubusercontent.com/dotnet/winforms/v$desktopVersion/THIRD-PARTY-NOTICES.TXT" `
        '5A412B38EFAE0B162DC0893B319023F4CD14A8985A0F9F9AE01AC052B37A36EB'
    Get-VerifiedAsset 'ffmpeg-9.1.tar.xz' 'https://ffmpeg.org/releases/ffmpeg-9.1.tar.xz' `
        '1A4D394AE63D190A526CD052EB4415C156B5C5E2DF37EFAB41A7DE0B8FDE2433'

    if (!$MediaDirectory) {
        if (!(Test-Path -LiteralPath $MsysBash)) { throw 'Install MSYS2 with UCRT64 GCC, NASM and make. See docs/windows.md.' }
        $source = Join-Path $cache ("source-" + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $source | Out-Null
        & tar.exe -xf "$cache/ffmpeg-9.1.tar.xz" -C $source
        if ($LASTEXITCODE -ne 0) { throw 'FFmpeg extraction failed.' }
        $MediaDirectory = Join-Path $source 'ffmpeg-9.1'
        Push-Location -LiteralPath $MediaDirectory
        try {
            & $MsysBash --noprofile --norc -c 'export PATH="/ucrt64/bin:/usr/bin:$PATH"; bash ../../../build/ffmpeg.sh'
            if ($LASTEXITCODE -ne 0) { throw 'FFmpeg build failed.' }
        } finally { Pop-Location }
    }
    & "$PSScriptRoot/Prepare-MediaTools.ps1" -Directory $MediaDirectory
    & "$PSScriptRoot/New-TestSignal.ps1"

    Invoke-DotNetBuildStep build LiveDownloader.slnx -c Release --nologo
    # Only opt into overwriting the clipboard on a disposable test desktop.
    $extraChecks = @()
    if ($TestClipboard) { $extraChecks += '--test-clipboard' }
    Invoke-DotNetBuildStep run --project tests/LiveDownloader.Tests -c Release --no-build -- `
        --tool "$cache/yt-dlp.exe" --media-tools "$cache" --new-parser "$cache/$testParser" @extraChecks
    Invoke-DotNetBuildStep publish src/LiveDownloader.App/LiveDownloader.App.csproj -c Release -r win-x64 `
        --self-contained true -o $stage "-p:RuntimeFrameworkVersion=$desktopVersion" `
        '-p:PublishSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' '-p:EnableCompressionInSingleFile=true' `
        '-p:DebugType=None' '-p:DebugSymbols=false' '-p:SatelliteResourceLanguages=zh-Hans%3Bzh-Hant%3Ben'

    if (!(Test-Path -LiteralPath "$stage/LiveDownloader.exe") -or
        (Get-FileHash -LiteralPath "$stage/tools/yt-dlp.exe").Hash -ne $tool.sha256) {
        throw 'Missing application or incorrect parser in published folder.'
    }
    New-Item -ItemType Directory -Path $licenses | Out-Null
    $media = Get-Content -LiteralPath "$cache/media-tools.json" -Raw | ConvertFrom-Json
    foreach ($program in 'ffmpeg.exe', 'ffprobe.exe') {
        if ((Get-FileHash -LiteralPath "$stage/tools/$program").Hash -ne $media.$program) {
            throw "Incorrect $program in the published folder."
        }
    }
    if ((Get-FileHash -LiteralPath "$stage/tools/test-signal.zip").Hash -ne
        (Get-FileHash -LiteralPath "$cache/test-signal.zip").Hash) { throw 'Missing or corrupt test signal.' }
    Copy-Item -LiteralPath "$cache/ffmpeg-9.1.tar.xz", "$cache/media-tools.json", "$PSScriptRoot/ffmpeg.sh" -Destination $licenses
    Copy-Item -LiteralPath "$MediaDirectory/COPYING.LGPLv2.1" -Destination "$licenses/FFmpeg-COPYING.LGPLv2.1.txt"
    Copy-Item -LiteralPath "$MediaDirectory/LICENSE.md" -Destination "$licenses/FFmpeg-LICENSE.md"
    $runtime = Join-Path $env:NUGET_PACKAGES "microsoft.netcore.app.runtime.win-x64/$desktopVersion"
    $desktop = Join-Path $env:NUGET_PACKAGES "microsoft.windowsdesktop.app.runtime.win-x64/$desktopVersion"
    Copy-Item -LiteralPath "$runtime/LICENSE.TXT" -Destination "$licenses/dotnet-LICENSE.txt"
    Copy-Item -LiteralPath "$runtime/THIRD-PARTY-NOTICES.TXT" -Destination "$licenses/dotnet-NOTICES.txt"
    Copy-Item -LiteralPath "$desktop/LICENSE" -Destination "$licenses/windowsdesktop-LICENSE.txt"
    Copy-Item -LiteralPath "$cache/wpf-notices.txt", "$cache/winforms-notices.txt", "$cache/yt-dlp-THIRD_PARTY_LICENSES.txt" -Destination $licenses
    Copy-Item -LiteralPath "$cache/yt-dlp-LICENSE" -Destination "$licenses/yt-dlp-LICENSE.txt"
    $web = Join-Path $env:NUGET_PACKAGES "microsoft.web.webview2/1.0.4370.26"
    Copy-Item -LiteralPath "$web/LICENSE.txt" -Destination "$licenses/WebView2-LICENSE.txt"
    Copy-Item -LiteralPath "$web/NOTICE.txt" -Destination "$licenses/WebView2-NOTICE.txt"
    Copy-Item -LiteralPath "$root/src/LiveDownloader.Core/Accounts/Suffixes/MPL-2.0.txt" -Destination "$licenses/public-suffix-list-MPL-2.0.txt"
    Copy-Item -LiteralPath "$root/design/review/LICENSE-lucide.txt", "$PSScriptRoot/SOURCES.txt" -Destination $licenses
    Copy-Item -LiteralPath "$env:NUGET_PACKAGES/bouncycastle.cryptography/2.7.0/LICENSE.md" -Destination "$licenses/BouncyCastle-LICENSE.md"
    Copy-Item -LiteralPath "$PSScriptRoot/Readme.txt" -Destination $stage

    $name = "LiveDownloader-$version-win-x64.zip"
    $zip = Join-Path $artifacts $name
    $tempZip = "$stage.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $tempZip, [IO.Compression.CompressionLevel]::Optimal, $false)
    Move-Item -LiteralPath $tempZip -Destination $zip -Force
    $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText("$zip.sha256", "$hash  $name`n", [Text.UTF8Encoding]::new($false))
    Write-Host "$hash  $zip"

    & "$PSScriptRoot/New-Installer.ps1" -Payload $stage -Version $version -Destination $artifacts -CompilerPackage "$cache/$compiler"
    if ($TestInstaller) {
        & "$PSScriptRoot/Test-Installer.ps1" -Payload $stage -Version $version -Artifacts $artifacts -CompilerPackage "$cache/$compiler"
    }
} finally {
    Pop-Location
}
