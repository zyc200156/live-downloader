#ifndef AppVersion
  #error AppVersion and Payload are set by Publish.ps1
#endif

[Setup]
AppId=LiveDownloader.zyc200156
AppName=Live Downloader
AppVersion={#AppVersion}
AppVerName=Live Downloader {#AppVersion}
VersionInfoVersion={#AppVersion}.0
AppPublisher=zyc200156
AppPublisherURL=https://github.com/zyc200156/live-downloader
AppSupportURL=https://github.com/zyc200156/live-downloader/issues
SetupArchitecture=x64
ArchitecturesAllowed=x64compatible and not arm64
MinVersion=10.0.22000
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\Live Downloader
AllowUNCPath=no
AllowRootDirectory=no
DisableDirPage=auto
DisableProgramGroupPage=yes
DisableReadyPage=no
DisableWelcomePage=yes
UsePreviousAppDir=yes
UsePreviousTasks=yes
CloseApplications=no
RestartApplications=no
AppMutex=LiveDownloader.zyc200156.Running
SetupMutex=LiveDownloader.zyc200156.Installing
WizardStyle=modern dark polar includetitlebar
WizardImageFile={#BrandImage}
WizardSmallImageFile=..\design\icon\live-downloader.png
SetupIconFile=..\design\icon\live-downloader.ico
UninstallDisplayIcon={app}\LiveDownloader.exe
UninstallDisplayName=Live Downloader
OutputBaseFilename=LiveDownloader-{#AppVersion}-Setup-x64
Compression=lzma2/fast
SolidCompression=yes
CompressionThreads=2
ChangesAssociations=no

[Languages]
Name: "zhcn"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Messages]
SelectDirDesc=选择安装 Live Downloader 的位置
SelectDirLabel3=离线安装，仅供当前 Windows 用户使用。首次安装请选择空文件夹。
FinishedLabel=安装完成。可从开始菜单启动 Live Downloader。更新和卸载时会保留录制文件、历史与个人设置。

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式"

[Files]
Source: "{#Payload}\LiveDownloader.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\Readme.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\tools\*"; DestDir: "{app}\tools"; Flags: ignoreversion
Source: "{#Payload}\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\Live Downloader"; Filename: "{app}\LiveDownloader.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\Live Downloader"; Filename: "{app}\LiveDownloader.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\LiveDownloader.exe"; Description: "启动 Live Downloader"; Flags: postinstall nowait skipifsilent unchecked

[UninstallDelete]
Type: files; Name: "{app}\tools\updates\parser-a.exe"
Type: files; Name: "{app}\tools\updates\parser-b.exe"
Type: files; Name: "{app}\tools\updates\active.json"
Type: files; Name: "{app}\tools\updates\incoming.tmp"
Type: files; Name: "{app}\tools\updates\selection.tmp"
Type: dirifempty; Name: "{app}\tools\updates"
Type: dirifempty; Name: "{app}\tools"

[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\LiveDownloader.zyc200156_is1';

function HasFiles(const Dir: String): Boolean;
var
  Entry: TFindRec;
begin
  Result := False;
  if FindFirst(AddBackslash(Dir) + '*', Entry) then
  try
    repeat
      if (Entry.Name <> '.') and (Entry.Name <> '..') then
      begin
        Result := True;
        Exit;
      end;
    until not FindNext(Entry);
  finally
    FindClose(Entry);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  OldDir, Dir: String;
begin
  Result := '';
  Dir := RemoveBackslashUnlessRoot(ExpandConstant('{app}'));
  if RegQueryStringValue(HKCU, UninstallKey, 'InstallLocation', OldDir) and (OldDir <> '') then
  begin
    if CompareText(RemoveBackslashUnlessRoot(OldDir), Dir) <> 0 then
      Result := '升级时请沿用原安装位置。要更换目录，请先卸载旧版。';
  end
  else if HasFiles(Dir) then
    Result := '该文件夹已有其他文件。请选择新的空文件夹，避免覆盖原有内容。';
end;
