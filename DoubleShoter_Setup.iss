; =====================================================================
; Olmerta Cafe - Inno Setup Installer & Upgrader Script
; High Performance POS System for Cafes and Restaurants
; Developed by: Zaid Bashar Daraghmeh (زيد بشار دراغمة)
; =====================================================================

#define MyAppName "Olmerta Cafe"
#define MyAppTitle "Olmerta Cafe POS"
#define MyAppVersion "2.3.0"
#define MyAppPublisher "Zaid Bashar Daraghmeh"
#define MyAppContact "zaidbashardaraghmeh@gmail.com"
#define MyAppPhone "+972598776026"
#define MyAppExeName "DoubleShoter.exe"

[Setup]
; AppId is kept consistent across versions for automatic upgrade detection
AppId={{D3F9E1A2-8B74-4C91-A0E2-581F78D32109}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} v{#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL=mailto:{#MyAppContact}
AppSupportURL=tel:{#MyAppPhone}
AppComments=Olmerta Cafe POS System - Developed by {#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
OutputDir=.\InstallerOutput
OutputBaseFilename=Olmerta_Cafe_Setup_v2.3
SetupIconFile=.\ICON.ico
LicenseFile=.\LICENSE.txt
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
WizardSizePercent=100
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
DisableDirPage=auto
DisableProgramGroupPage=yes
ArchitecturesInstallIn64BitMode=x64compatible

; ---------------------------------------------------------------------
; Automatic Seamless Update & Overwrite Settings:
; When upgrading from an existing install, Inno Setup will:
; 1. Detect previous directory and upgrade in-place (UsePreviousAppDir=yes)
; 2. Update the application name in Windows Installed Programs (UpdateUninstallLogAppName=yes)
; 3. Safely terminate any running DoubleShoter.exe before writing files (CloseApplications=force)
; 4. Keep all databases, sales data, and settings in %LocalAppData% completely safe!
; ---------------------------------------------------------------------
UsePreviousAppDir=yes
UsePreviousGroup=yes
UsePreviousTasks=yes
UsePreviousLanguage=yes
UpdateUninstallLogAppName=yes
CloseApplications=force
RestartApplications=no
AppMutex=DoubleShoterPosMutex,OlmertaCafeMutex

[Languages]
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
arabic.AppTitleInfo=نظام كاشير وإدارة Olmerta Cafe
arabic.UpgradeNotice=تم اكتشاف تثبيت سابق. سيتم تحديث البرنامج تلقائياً وترقية كافة الملفات مع الحفاظ التام على كامل قواعد البيانات والمبيعات والإعدادات بأمان 100%.
english.AppTitleInfo=Olmerta Cafe POS & Management System
english.UpgradeNotice=Previous installation detected. The system will be upgraded cleanly to the latest version while keeping all your databases, sales records, and settings 100% safe.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "quicklaunchicon"; Description: "{cm:CreateQuickLaunchIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked; Check: not IsAdminInstallMode

[InstallDelete]
; Clean up old desktop and start menu shortcuts from earlier versions so only the clean Olmerta Cafe icon remains
Type: files; Name: "{autodesktop}\DoubleShoter.lnk"
Type: files; Name: "{autodesktop}\Olmart Cafe POS.lnk"
Type: files; Name: "{autodesktop}\Olmart Cafe.lnk"
Type: files; Name: "{group}\DoubleShoter.lnk"
Type: files; Name: "{group}\Olmart Cafe POS.lnk"
Type: files; Name: "{group}\Olmart Cafe.lnk"
; Clean up old temporary crash logs from application directory
Type: files; Name: "{app}\crash.log"
Type: files; Name: "{app}\crash.old.log"
Type: filesandordirs; Name: "{app}\WebView2Cache"

[Files]
; Main published binaries and libraries from PublishOutput - ignoreversion ensures all new binaries overwrite old ones
Source: ".\PublishOutput\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; Standalone icon and license file
Source: ".\ICON.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: ".\LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\ICON.ico"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\ICON.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Only delete temporary logs and browser cache during uninstall, never touch user databases in LocalAppData!
Type: files; Name: "{app}\crash.log"
Type: files; Name: "{app}\crash.old.log"
Type: filesandordirs; Name: "{app}\WebView2Cache"

[Code]
// Helper function to safely terminate any running instance of the application before copying new files
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Result := '';
  // Force close any running instance of DoubleShoter.exe so files are not locked during update
  Exec('taskkill.exe', '/f /im DoubleShoter.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

