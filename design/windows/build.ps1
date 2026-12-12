#requires -version 5.1
# Build on Windows x64 using the .NET Framework compiler shipped with Windows.
# Pass -SdkArchive for offline rebuilds with a cached Microsoft.Web.WebView2 nupkg.
param(
    [string] $OutputDirectory = (Join-Path $PSScriptRoot 'out'),
    [string] $SdkArchive = ''
)
$ErrorActionPreference = 'Stop'
$version = '1.0.4370.26'
$expected = '1C0DACAC84B70109B3FD42F90C53A0BA942ABC3A87590D7A4E0CCD86E4A06CF4'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$design = Split-Path $PSScriptRoot -Parent
$review = Join-Path $design 'review'
$icon = Join-Path $design 'icon\live-downloader.ico'
$work = (New-Item -ItemType Directory -Path $OutputDirectory -Force).FullName
$dist = Join-Path $work 'LiveDownloader-Preview'
$package = Join-Path $work 'WebView2.zip'
$utf8 = [Text.UTF8Encoding]::new($false)

if ($SdkArchive) {
    Copy-Item -LiteralPath $SdkArchive -Destination $package -Force
} elseif (!(Test-Path -LiteralPath $package)) {
    $uri = "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$version/microsoft.web.webview2.$version.nupkg"
    Invoke-WebRequest -Uri $uri -OutFile $package -UseBasicParsing
}
if ((Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash -ne $expected) {
    throw 'WebView2 SDK checksum mismatch'
}

# Extract only the redistributable assemblies and notices used by this preview.
New-Item -ItemType Directory -Path $dist -Force | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($package)
try {
    $items = @{
        'lib/net462/Microsoft.Web.WebView2.Core.dll' = 'Microsoft.Web.WebView2.Core.dll'
        'lib/net462/Microsoft.Web.WebView2.WinForms.dll' = 'Microsoft.Web.WebView2.WinForms.dll'
        'runtimes/win-x64/native/WebView2Loader.dll' = 'WebView2Loader.dll'
        'LICENSE.txt' = 'LICENSE-WebView2.txt'
        'NOTICE.txt' = 'NOTICE-WebView2.txt'
    }
    foreach ($key in $items.Keys) {
        $entry = $zip.GetEntry($key)
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,(Join-Path $dist $items[$key]),$true)
    }
} finally {
    $zip.Dispose()
}

function Read-ReviewAsset([string] $Name) {
    return [IO.File]::ReadAllText((Join-Path $review $Name),[Text.Encoding]::UTF8)
}
function Get-InlineImage([string] $Name, [string] $Mime) {
    $bytes = [IO.File]::ReadAllBytes((Join-Path $design $Name))
    return "data:image/$Mime;base64," + [Convert]::ToBase64String($bytes)
}

# The EXE and standalone browser file share exactly the same embedded interface.
$html = Read-ReviewAsset 'index.html'
$html = [regex]::Replace($html,'<link rel="stylesheet" href="([\w.-]+)">',{
    param($match)
    '<style>' + (Read-ReviewAsset $match.Groups[1].Value) + '</style>'
})
$html = [regex]::Replace($html,'<script src="([\w.-]+)"></script>',{
    param($match)
    '<script>' + (Read-ReviewAsset $match.Groups[1].Value) + '</script>'
})
$html = $html.Replace('../icon/live-downloader.svg',(Get-InlineImage 'icon/live-downloader.svg' 'svg+xml'))
$html = $html.Replace('covers.webp',(Get-InlineImage 'review/covers.webp' 'webp'))
$notice = (Read-ReviewAsset 'LICENSE-lucide.txt').Replace('---','***')
$html = $html.Replace('</head>',"<!-- $notice --></head>")
$page = Join-Path $dist 'Preview.html'
[IO.File]::WriteAllText($page,$html,$utf8)
Copy-Item -LiteralPath (Join-Path $review 'LICENSE-lucide.txt') -Destination $dist -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Readme.txt') -Destination $dist -Force

$exe = Join-Path $dist 'LiveDownloader.Preview.exe'
$arguments = @(
    '/nologo', '/target:winexe', '/platform:x64', '/codepage:65001', '/optimize+',
    "/out:$exe", "/win32icon:$icon", "/win32manifest:$PSScriptRoot\preview.manifest",
    "/resource:$page,Preview.html", '/r:System.Web.Extensions.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
    "/r:$dist\Microsoft.Web.WebView2.Core.dll", "/r:$dist\Microsoft.Web.WebView2.WinForms.dll",
    "$PSScriptRoot\Preview.cs"
)
& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw 'Preview compilation failed' }

# An explicit file list keeps local profiles, test output and old builds out of the archive.
$files = @($items.Values) + @('Preview.html','Readme.txt','LICENSE-lucide.txt','LiveDownloader.Preview.exe')
$bundle = Join-Path $work 'LiveDownloader-Preview-win-x64.zip'
Compress-Archive -LiteralPath ($files | ForEach-Object { Join-Path $dist $_ }) -DestinationPath $bundle -Force
Get-FileHash -LiteralPath $bundle -Algorithm SHA256
