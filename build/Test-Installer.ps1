#requires -Version 7.2
# Only on a fresh, disposable Windows runner. No system-wide installation or privilege changes.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Payload,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$Artifacts,
    [Parameter(Mandatory)][string]$CompilerPackage
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or !$env:RUNNER_TEMP) {
    throw 'Installer integration tests require a fresh GitHub-hosted Windows VM.'
}
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\LiveDownloader.zyc200156_is1'
$desktop = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Live Downloader.lnk'
$start = Join-Path ([Environment]::GetFolderPath('Programs')) 'Live Downloader.lnk'
foreach ($item in $key, $desktop, $start) {
    if (Test-Path -LiteralPath $item) { throw 'Expected a clean user profile.' }
}

$root = (New-Item -ItemType Directory -Path (Join-Path $env:RUNNER_TEMP ('ld-' + [Guid]::NewGuid().ToString('N')))).FullName
$target = Join-Path $root '自选目录 Live Downloader'
$exe = Join-Path $target 'LiveDownloader.exe'
$setup = Join-Path $Artifacts "LiveDownloader-$Version-Setup-x64.exe"
$setupHash = (Get-FileHash -LiteralPath $setup).Hash.ToLowerInvariant()
if ((Get-Content -LiteralPath "$setup.sha256" -Raw).Trim() -cne "$setupHash  $(Split-Path $setup -Leaf)") {
    throw 'Installer checksum mismatch.'
}

function Invoke-SetupProbe([string]$File, [string]$Arguments, [bool]$ExpectSuccess = $true) {
    $options = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- ' + $Arguments
    $process = Start-Process -FilePath $File -ArgumentList $options -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(90000)) { throw 'Installer did not exit in time.' }
    if (($process.ExitCode -eq 0) -ne $ExpectSuccess) {
        throw "Unexpected installer exit code $($process.ExitCode) from $(Split-Path $File -Leaf)."
    }
}
function Assert-InstalledFiles {
    foreach ($file in (Get-ChildItem -LiteralPath $Payload -Recurse -File)) {
        $relative = [IO.Path]::GetRelativePath($Payload, $file.FullName)
        $installed = Join-Path $target $relative
        if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $installed).Hash) {
            throw "Installed file differs from portable package: $relative"
        }
    }
    if ((Get-ItemProperty -LiteralPath $key).DisplayVersion -ne $Version) { throw 'Unexpected registered version.' }
}

# Reject an unrelated populated folder, even during a silent installation.
$other = (New-Item -ItemType Directory -Path "$root/unrelated").FullName
Set-Content -LiteralPath "$other/Readme.txt" -Value 'owner data' -NoNewline
Invoke-SetupProbe $setup "/DIR=`"$other`"" $false
if ((Get-Content -Raw -LiteralPath "$other/Readme.txt") -cne 'owner data' -or (Test-Path $key)) {
    throw 'Existing folder was modified.'
}

# Simulate a previous installer with a lower version and the same AppId, never published.
& "$PSScriptRoot/New-Installer.ps1" -Payload $Payload -Version 0.6.99 -Destination $root -CompilerPackage $CompilerPackage
$baseline = Join-Path $root 'LiveDownloader-0.6.99-Setup-x64.exe'
Invoke-SetupProbe $baseline "/DIR=`"$target`" /TASKS=`"`""
if ((Test-Path $desktop) -or !(Test-Path $exe) -or (Get-ItemProperty $key).DisplayVersion -ne '0.6.99') {
    throw 'Custom location, version or shortcut opt-out failed.'
}
$recordings = (New-Item -ItemType Directory -Path "$target/我的录像").FullName
$media = Join-Path $recordings '保留我.mkv'
$otherFile = Join-Path $target 'personal.txt'
& "$target/tools/ffmpeg.exe" -v error -nostdin -f lavfi -i 'testsrc2=size=320x180:rate=25' `
    -f lavfi -i 'sine=frequency=440:sample_rate=48000' -t 2 -c:v mpeg4 -c:a aac $media
if ($LASTEXITCODE -ne 0) { throw 'Could not create the recording for the preservation check.' }
Set-Content -LiteralPath $otherFile -Value 'retain' -NoNewline
$originalHash = (Get-FileHash -LiteralPath $media).Hash
$profile = Join-Path $env:LOCALAPPDATA 'LiveDownloader'
$null = New-Item -ItemType Directory -Path "$profile/history" -Force
$sentinel = "$profile/history/preserve.txt"
Set-Content -LiteralPath $sentinel -Value 'history' -NoNewline
$preferences = Join-Path $profile 'preferences.json'
@{DirectoryPath=$recordings;DefaultHeight=720;RecordingLimit=3} | ConvertTo-Json | Set-Content -LiteralPath $preferences -Encoding UTF8
$preferencesHash = (Get-FileHash -LiteralPath $preferences).Hash
Set-Content -LiteralPath "$target/Readme.txt" -Value 'superseded'
Invoke-SetupProbe $setup '/TASKS="desktopicon"'
Assert-InstalledFiles
# WScript.Shell can replace non-ANSI characters in TargetPath with question marks.
$shell = New-Object -ComObject Shell.Application
foreach ($path in $desktop, $start) {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing shortcut: $path" }
    $folder = $shell.NameSpace((Split-Path $path -Parent))
    $actual = $folder.ParseName((Split-Path $path -Leaf)).GetLink.Path
    if ($actual -ne $exe) { throw "Unexpected shortcut destination for ${path}: $actual" }
}
Invoke-SetupProbe $setup '/TASKS="desktopicon"'
Assert-InstalledFiles
Write-Host 'PASS offline install, populated folder refusal, shortcuts, version upgrade and repair'

# Process.MainWindowHandle skips hidden windows. Match the actual WPF window by PID and title.
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class InstallerWindow {
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr window, out uint id);
    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    public static IntPtr Find(int processId) {
        var handle = IntPtr.Zero;
        while ((handle = FindWindowEx(IntPtr.Zero, handle, null, "Live Downloader")) != IntPtr.Zero)
            if (GetWindowThreadProcessId(handle, out uint id) != 0 && id == processId) return handle;
        return IntPtr.Zero;
    }
    public static bool Close(int processId) {
        var window = Find(processId);
        return window != IntPtr.Zero && PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
    }
}
'@
# Launch the installed EXE, protect open tasks and exit through the actual window.
$app = Start-Process -FilePath $exe -WorkingDirectory $target -WindowStyle Hidden -PassThru
try {
    for ($i = 0; $i -lt 180; $i++) {
        $app.Refresh()
        if ($app.HasExited) { throw 'App exited early.' }
        if ([InstallerWindow]::Find($app.Id) -ne 0) { break }
        Start-Sleep -Milliseconds 200
    }
    if ([InstallerWindow]::Find($app.Id) -eq 0) { throw 'No application window.' }
    $mutex = [Threading.Mutex]::OpenExisting('LiveDownloader.zyc200156.Running')
    $mutex.Dispose()
    Invoke-SetupProbe $setup '' $false
    if ($app.HasExited) { throw 'Installer closed the running application.' }
}
finally {
    if (!$app.HasExited) {
        if (![InstallerWindow]::Close($app.Id)) { throw 'Could not close the installed application window.' }
        if (!$app.WaitForExit(30000)) { throw 'Graceful close failed.' }
    }
}
$cache = New-Item -ItemType Directory -Path "$target/tools/updates" -Force
Set-Content -LiteralPath "$($cache.FullName)/active.json" -Value '{}'
Set-Content -LiteralPath "$($cache.FullName)/parser-a.exe" -Value 'unused'
Set-Content -LiteralPath "$($cache.FullName)/keep.txt" -Value 'retain'
$uninstall = (Get-ItemProperty -LiteralPath $key).UninstallString.Trim('"')
if ((Split-Path $uninstall -Parent) -ne $target -or (Split-Path $uninstall -Leaf) -notmatch '^unins\d+\.exe$') {
    throw 'Unexpected uninstall command.'
}
Invoke-SetupProbe $uninstall ''
for ($i = 0; $i -lt 60 -and (Test-Path -LiteralPath $key); $i++) { Start-Sleep -Milliseconds 250 }
foreach ($removed in $key, $desktop, $start, $exe, "$target/tools/ffmpeg.exe", "$target/tools/yt-dlp.exe",
    "$target/tools/updates/active.json", "$target/tools/updates/parser-a.exe") {
    if (Test-Path -LiteralPath $removed) { throw "Uninstall left an application file or registration: $removed" }
}
if ((Get-FileHash -LiteralPath $media).Hash -ne $originalHash -or (Get-Content -LiteralPath $otherFile -Raw) -cne 'retain') {
    throw 'Uninstall affected user data.'
}
if ((Get-FileHash -LiteralPath $preferences).Hash -ne $preferencesHash -or (Get-Content -Raw $sentinel) -cne 'history' -or
    !(Test-Path -LiteralPath "$target/tools/updates/keep.txt")) { throw 'User settings, history or unrelated files affected.' }
& "$Payload/tools/ffmpeg.exe" -v error -nostdin -i $media -f null -
if ($LASTEXITCODE -ne 0) { throw 'Preserved MKV no longer decodes.' }
Write-Host 'PASS installed EXE launch, running-app protection, uninstall, retained preferences, history and playable MKV'
