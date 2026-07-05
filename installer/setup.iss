﻿; =====================================================================
; Task Island 安装脚本 (Inno Setup 6)
; =====================================================================
; 用法:
;   1. 先运行 ..\publish.ps1 生成 publish\output\ 目录
;   2. 用 Inno Setup Compiler (ISCC.exe) 编译此脚本生成 setup.exe
;
; 自包含发布:无需用户安装 .NET 10 runtime
; 环境检测:自动检测并安装 VC++ Redistributable x64
; =====================================================================

#define TaskIslandName       "Task Island"
#define TaskIslandExeName    "TaskIsland.exe"
#define TaskIslandVersion     "1.0.0.0"
#define TaskIslandPublisher  "Task Island"
#define TaskIslandURL        "https://github.com/"
#define TaskIslandExeURL     "https://github.com/"

[Setup]
; 应用基本信息
AppId={{8B7A3F2E-1C4D-4E5F-9A6B-3D2E1F0A9B8C}
AppName={#TaskIslandName}
AppVersion={#TaskIslandVersion}
AppVerName={#TaskIslandName} {#TaskIslandVersion}
AppPublisher={#TaskIslandPublisher}
AppPublisherURL={#TaskIslandURL}
AppSupportURL={#TaskIslandURL}
AppUpdatesURL={#TaskIslandURL}
DefaultDirName={autopf}\{#TaskIslandName}
DefaultGroupName={#TaskIslandName}
DisableProgramGroupPage=yes
OutputDir=..\publish
OutputBaseFilename=TaskIsland-Setup-{#TaskIslandVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesInstallIn64BitMode=x64compatible
ArchitecturesAllowed=x64compatible

; 最低系统要求:Windows 10 1903 (10.0.18362) - SkiaSharp/native 库兼容性
MinVersion=10.0.18362

; 提升权限:写入 Program Files 需要管理员权限
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog

; 卸载时允许用户保留用户数据
UninstallDisplayIcon={app}\app-icon.ico
UninstallDisplayName={#TaskIslandName}

; 安装程序图标(由 publish.ps1 生成)
SetupIconFile=app-icon.ico
; 禁用安装完成后启动应用(我们用任务栏托盘程序)
DisableStartupPrompt=yes

; 压缩优化
LZMAUseSeparateProcess=yes
LZMADictionarySize=1048576
LZMANumFastBytes=273

[Languages]
Name: "chinesesimp"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "english";    MessagesFile: "compiler:Default.isl"

[Tasks]
; 开始菜单快捷方式(默认勾选)
Name: "startmenu";   Description: "创建开始菜单快捷方式"; GroupDescription: "附加选项:"
; 桌面快捷方式(默认勾选)
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加选项:"
; 开机自启(默认勾选,可取消)
Name: "autostart";   Description: "开机自动启动 {#TaskIslandName}"; GroupDescription: "附加选项:"
; 文件关联(默认勾选,关联 .tifence 桌面分区文件)
Name: "fileassoc";   Description: "关联 .tifence 文件(双击在 {#TaskIslandName} 中打开)"; GroupDescription: "附加选项:"

[Files]
; 把自包含发布的整个目录复制到安装目录
; Flags 说明:
;   ignoreversion - 不比较版本,直接覆盖
;   recursesubdirs - 递归子目录
;   createallsubdirs - 创建所有子目录(包括空的)
;   solidbreak - SolidCompression 在此处分块,加快首次解压
Source: "..\publish\output\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs solidbreak

; 安装程序图标本身也要包含
Source: "app-icon.ico"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
; 开始菜单快捷方式(Avalonia exe 默认不含 Windows 图标资源,使用 app-icon.ico)
Name: "{group}\{#TaskIslandName}"; Filename: "{app}\{#TaskIslandExeName}"; IconFilename: "{app}\app-icon.ico"; Tasks: startmenu; Comment: "启动 {#TaskIslandName}"
; 开始菜单卸载快捷方式
Name: "{group}\卸载 {#TaskIslandName}"; Filename: "{uninstallexe}"; Tasks: startmenu; Comment: "卸载 {#TaskIslandName}"
; 桌面快捷方式
Name: "{commondesktop}\{#TaskIslandName}"; Filename: "{app}\{#TaskIslandExeName}"; IconFilename: "{app}\app-icon.ico"; Tasks: desktopicon; Comment: "启动 {#TaskIslandName}"

[Registry]
; 开机自启:写入 HKLM Run 键(对所有用户生效)
Root: HKLM; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "TaskIsland"; ValueData: """{app}\{#TaskIslandExeName}"""; Flags: uninsdeletevalue; Tasks: autostart

; 文件关联:.tifence 扩展名 → TaskIsland.exe
; 1) 注册扩展名
Root: HKLM; Subkey: "Software\Classes\.tifence"; ValueType: string; ValueName: ""; ValueData: "TaskIsland.FenceFile"; Flags: uninsdeletevalue; Tasks: fileassoc
; 2) 注册 ProgID
Root: HKLM; Subkey: "Software\Classes\TaskIsland.FenceFile"; ValueType: string; ValueName: ""; ValueData: "Task Island 桌面分区文件"; Flags: uninsdeletekey; Tasks: fileassoc
Root: HKLM; Subkey: "Software\Classes\TaskIsland.FenceFile\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#TaskIslandExeName},0"; Flags: uninsdeletevalue; Tasks: fileassoc
Root: HKLM; Subkey: "Software\Classes\TaskIsland.FenceFile\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#TaskIslandExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: fileassoc

[Run]
; 安装完成后(可选)启动应用
Filename: "{app}\{#TaskIslandExeName}"; Description: "{cm:LaunchProgram,{#TaskIslandName}}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; 卸载时清理应用目录中的运行时生成文件(用户数据默认保留)
Type: filesandordirs; Name: "{app}\logs"
Type: filesandordirs; Name: "{app}\cache"

[Code]
// ===================================================================
// 环境检测:Visual C++ Redistributable x64 与 Npcap
// ===================================================================
// whisper.net、SkiaSharp、NAudio 等 native 库依赖 VC++ 运行时
// 端口扫描检测依赖 Npcap 抓包驱动
// 通过检查注册表判断是否已安装,未安装则自动下载并静默安装

const
  // VC++ Redistributable x64 官方下载地址(最新版本)
  VCRedistURL = 'https://aka.ms/vs/17/release/vc_redist.x64.exe';
  VCRedistTempName = 'vc_redist.x64.exe';
  // Npcap 官方下载地址(最新稳定版)——支持静默安装
  NpcapURL = 'https://npcap.com/dist/npcap-1.80.exe';
  NpcapTempName = 'npcap-1.80.exe';

/// 检测 VC++ Redistributable x64 是否已安装
/// 通过查找注册表 HKLM\SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64
function IsVCRedistInstalled: Boolean;
var
  installed: string;
begin
  Result := False;
  // 64位系统在 WOW6432Node 下查看
  if RegQueryStringValue(HKLM, 'SOFTWARE\WOW6432Node\Microsoft\VisualStudio\14.0\VC\Runtimes\x64', 'Installed', installed) then
    Result := (installed = '1')
  else if RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64', 'Installed', installed) then
    Result := (installed = '1');
end;

/// 下载进度回调:返回 True 表示继续下载
function OnVCRedistProgress(const Url, BaseName: String; const Progress, Max: Int64): Boolean;
begin
  // 不需要显示自定义进度,Inno Setup 会自动显示下载进度对话框
  Result := True;
end;

/// 下载 VC++ Redistributable 到临时目录
function DownloadVCRedist(var FilePath: string): Boolean;
var
  tempPath: string;
begin
  tempPath := ExpandConstant('{tmp}\') + VCRedistTempName;
  try
    // 临时下载到磁盘,显示下载进度
    DownloadTemporaryFile(VCRedistURL, VCRedistTempName, '', @OnVCRedistProgress);
    FilePath := tempPath;
    Result := FileExists(FilePath);
  except
    Result := False;
  end;
end;

/// 静默安装 VC++ Redistributable
/// 返回退出码:0=成功,1638=已安装同版本,其他=失败
function InstallVCRedist(const InstallerPath: string): Integer;
var
  ResultCode: Integer;
begin
  Result := -1;
  if not FileExists(InstallerPath) then
    Exit;
  // /install /quiet /norestart 为微软官方静默安装参数
  if Exec(InstallerPath, '/install /quiet /norestart', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    Result := ResultCode;
end;

// ===================================================================
// 环境检测:Npcap 抓包驱动
// ===================================================================
// 端口扫描检测器使用 SharpPcap + Npcap 监听入站 SYN
// Npcap 安装后需要重启应用才能生效,但不需要重启系统

/// 检测 Npcap 是否已安装(通过检查注册表项)
/// Npcap 安装后会在 HKLM\SOFTWARE\Npcap 留下记录
function IsNpcapInstalled: Boolean;
var
  version: string;
  winpcapVersion: string;
begin
  Result := False;
  // Npcap 自身注册表
  if RegQueryStringValue(HKLM, 'SOFTWARE\Npcap', 'Version', version) then
    Result := (version <> '')
  else if RegQueryStringValue(HKLM64, 'SOFTWARE\Npcap', 'Version', version) then
    Result := (version <> '')
  // 兼容旧版 WinPcap(极少见)
  else if RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\WinPcapInst', 'DisplayVersion', winpcapVersion) then
    Result := (winpcapVersion <> '');
end;

/// 下载 Npcap 安装程序
function DownloadNpcap(var FilePath: string): Boolean;
var
  tempPath: string;
begin
  tempPath := ExpandConstant('{tmp}\') + NpcapTempName;
  try
    DownloadTemporaryFile(NpcapURL, NpcapTempName, '', @OnVCRedistProgress);
    FilePath := tempPath;
    Result := FileExists(FilePath);
  except
    Result := False;
  end;
end;

/// 静默安装 Npcap
/// Npcap 静默参数: /S /winpcap_mode=yes(同时兼容 WinPcap 模式)
function InstallNpcap(const InstallerPath: string): Integer;
var
  ResultCode: Integer;
begin
  Result := -1;
  if not FileExists(InstallerPath) then
    Exit;
  // /S 为大写静默参数, /winpcap_mode=yes 让 Npcap 同时提供 WinPcap API 兼容
  if Exec(InstallerPath, '/S /winpcap_mode=yes', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    Result := ResultCode;
end;

// ===================================================================
// 安装前准备:确保 VC++ Redistributable 与 Npcap 已安装
// ===================================================================
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  redistPath: string;
  installResult: Integer;
begin
  Result := '';
  if not IsVCRedistInstalled then
  begin
    Log('检测到未安装 VC++ Redistributable x64,开始下载...');
    if not DownloadVCRedist(redistPath) then
    begin
      Result := '无法下载 Visual C++ Redistributable x64。' + #13#10 +
                '请检查网络连接后重试,或手动从以下地址下载安装:' + #13#10 +
                VCRedistURL;
      Exit;
    end;

    Log('VC++ Redistributable 下载完成,开始静默安装: ' + redistPath);
    installResult := InstallVCRedist(redistPath);
    case installResult of
      0:    Log('VC++ Redistributable 安装成功');
      1638: Log('VC++ Redistributable 已安装同等或更高版本,跳过');
      else
      begin
        Result := 'Visual C++ Redistributable 安装失败(退出码:' + IntToStr(installResult) + ')。' + #13#10 +
                  '请手动从以下地址下载安装后重试:' + #13#10 +
                  VCRedistURL;
        Exit;
      end;
    end;

    // 安装 VCRedist 后部分系统需要重启才能让环境变量生效
    // 但通常 native 库不需要重启,这里不强制重启
    NeedsRestart := False;
  end
  else
    Log('VC++ Redistributable x64 已安装,跳过');

  // ------------------------------------------------------------------
  // 检测并安装 Npcap(端口扫描抓包依赖)
  // ------------------------------------------------------------------
  if not IsNpcapInstalled then
  begin
    Log('检测到未安装 Npcap,开始下载...');
    if not DownloadNpcap(redistPath) then
    begin
      Result := '无法下载 Npcap 抓包驱动。' + #13#10 +
                '请检查网络连接后重试,或手动从以下地址下载安装:' + #13#10 +
                NpcapURL + #13#10 +
                '安装后端口扫描检测功能才能正常工作。';
      Exit;
    end;

    Log('Npcap 下载完成,开始静默安装: ' + redistPath);
    installResult := InstallNpcap(redistPath);
    if installResult = 0 then
    begin
      Log('Npcap 安装成功');
      // Npcap 安装后建议重启应用,但安装程序即将结束,无需系统重启
      NeedsRestart := False;
    end
    else
    begin
      Result := 'Npcap 安装失败(退出码:' + IntToStr(installResult) + ')。' + #13#10 +
                '请手动从以下地址下载安装后重试:' + #13#10 +
                NpcapURL + #13#10 +
                '安装后端口扫描检测功能才能正常工作。';
      Exit;
    end;
  end
  else
    Log('Npcap 已安装,跳过');
end;

// ===================================================================
// 卸载时清理用户数据(询问用户)
// ===================================================================
function InitializeUninstall(): Boolean;
begin
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  userConfigDir: string;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    // 提示用户是否清理用户数据
    // 用户数据位于 %APPDATA%\TaskIsland
    userConfigDir := ExpandConstant('{userappdata}\TaskIsland');
    if DirExists(userConfigDir) then
    begin
      if MsgBox('是否同时清理用户数据(设置、桌面分区配置、小组件配置)?',
                mbConfirmation, MB_YESNO) = IDYES then
      begin
        DelTree(userConfigDir, True, True, True);
      end;
    end;
  end;
end;
