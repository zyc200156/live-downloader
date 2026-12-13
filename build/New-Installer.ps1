#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Payload,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$Destination,
    [Parameter(Mandatory)][string]$CompilerPackage
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw 'Expected a three-part version.' }
$packageHash = '116CC1548C861F2F9BB9AEF9B3017ED834E49804B6435853A8B6BA2E8F76BA67'
if ((Get-FileHash -LiteralPath $CompilerPackage).Hash -ne $packageHash) {
    throw 'Unexpected Tools.InnoSetup 7.1.1 package.'
}
$payload = (Resolve-Path -LiteralPath $Payload).Path
$output = (Resolve-Path -LiteralPath $Destination).Path
# Compile with the exact packaged tool set. Do not install a compiler or read IDE signing settings.
$work = Join-Path $output ('iscc-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $work
try {
    [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $CompilerPackage).Path, $work)
    $compiler = Join-Path $work 'tools\ISCC.exe'
    $signature = Get-AuthenticodeSignature -LiteralPath $compiler
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Thumbprint -ne
        'E0AB19C8D38CBF9C44709925122A7A02F8C70CB7') { throw 'Inno Setup compiler signature verification failed.' }
    $art = Join-Path $work 'brand.png'
    & "$PSScriptRoot/New-WizardArt.ps1" -Destination $art
    & $compiler --quiet --no-ide-signtools "--define=BrandImage=$art" "--define=AppVersion=$Version" "--define=Payload=$payload" `
        "--output-dir=$output" "$PSScriptRoot/Installer.iss"
    if ($LASTEXITCODE -ne 0) { throw "ISCC failed with $LASTEXITCODE." }
    $name = "LiveDownloader-$Version-Setup-x64.exe"
    $installer = Join-Path $output $name
    $info = (Get-Item -LiteralPath $installer).VersionInfo
    if ($info.FileVersionRaw -ne [Version]"$Version.0") { throw "Unexpected installer version: $($info.FileVersion)" }
    $hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText("$installer.sha256", "$hash  $name`n", [Text.UTF8Encoding]::new($false))
    Write-Host "$hash  $installer"
}
finally {
    $folder = Get-Item -LiteralPath $work
    if ($folder.Parent.FullName -eq $output -and $folder.Name -match '^iscc-[0-9a-f]{32}$' -and
        !($folder.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $folder.FullName -Recurse -Force
    }
}
