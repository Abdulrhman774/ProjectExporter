; ============================================================================
; Project Exporter — Inno Setup 6 Installer Script
; Publisher: ByteCore
; Version is passed from ProjectExporter.csproj via /DMyAppVersion=X.Y.Z
; ============================================================================

#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif

#define MyAppName "Project Exporter"
#define MyAppPublisher "ByteCore"
#define MyAppURL "https://github.com/Abdulrhman774/ProjectExporter"
#define MyAppExeName "ProjectExporter.exe"

[Setup]
; Fixed GUID — NEVER change this across releases so in-place upgrades work cleanly
AppId={{B7E4A9C2-5F31-4D8A-9C1E-8A2F4E6D3B10}}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={autopf}\ByteCore\ProjectExporter
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE.md
InfoBeforeFile=..\README.md
OutputDir=..\dist
OutputBaseFilename=ProjectExporter-Setup-{#MyAppVersion}
SetupIconFile=..\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
WizardStyle=modern
WizardImageFile=wizard-banner.bmp
WizardSmallImageFile=wizard-small.bmp
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Minimum supported OS: Windows 10 version 1809 (build 17763)
MinVersion=10.0.17763
; Per-user install by default with dialog option to install for all users
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
; Arabic language support (uses Inno Setup's built-in Arabic.isl when available)
#ifexist ReadReg(HKEY_LOCAL_MACHINE, "SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1", "InstallLocation") + "Languages\Arabic.isl"
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"
#elifexist "C:\Program Files (x86)\Inno Setup 6\Languages\Arabic.isl"
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"
#elifexist "C:\Program Files\Inno Setup 6\Languages\Arabic.isl"
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"
#endif

[CustomMessages]
english.ContextMenuTask=Add "Export with Project Exporter" to Windows Explorer right-click menu
english.LaunchProgram=Launch {#MyAppName}
english.KeepDataQuestion=Do you want to delete your Project Exporter settings, profiles, and export history in:%n%n%1%n%nChoose No (recommended) to keep your settings for future installs.
english.DocsShortcutEn=User Guide (English)
english.DocsShortcutAr=User Guide (Arabic)
#ifexist "C:\Program Files (x86)\Inno Setup 6\Languages\Arabic.isl"
arabic.ContextMenuTask=إضافة "Export with Project Exporter" إلى قائمة الزر الأيمن في مستكشف Windows
arabic.LaunchProgram=تشغيل {#MyAppName}
arabic.KeepDataQuestion=هل تريد حذف الإعدادات وملفات التعريف وسجل التصدير في:%n%n%1%n%nاختر لا (موصى به) للاحتفاظ بإعداداتك للتثبيتات المستقبلية.
arabic.DocsShortcutEn=دليل الاستخدام (English)
arabic.DocsShortcutAr=دليل الاستخدام (العربية)
#endif

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "contextmenu"; Description: "{cm:ContextMenuTask}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\publish\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\docs\USER_GUIDE.en.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\docs\USER_GUIDE.ar.md"; DestDir: "{app}\docs"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autoprograms}\{#MyAppName}\{cm:DocsShortcutEn}"; Filename: "{app}\docs\USER_GUIDE.en.md"
Name: "{autoprograms}\{#MyAppName}\{cm:DocsShortcutAr}"; Filename: "{app}\docs\USER_GUIDE.ar.md"
Name: "{autoprograms}\{#MyAppName}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
; Optional Explorer right-click menu integration (calls the app's existing HKCU implementation)
Filename: "{app}\{#MyAppExeName}"; Parameters: "--install-context-menu"; Tasks: contextmenu; Flags: runhidden waituntilterminated
; Optional launch at the end of setup
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Always clean up HKCU Explorer right-click menu entries on uninstall
Filename: "{app}\{#MyAppExeName}"; Parameters: "--uninstall-context-menu"; RunOnceId: "RemoveContextMenu"; Flags: runhidden waituntilterminated

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: string;
  CustomDir: string;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    CustomDir := GetEnv('PROJECTEXPORTER_DATA_DIR');
    if CustomDir <> '' then
      DataDir := CustomDir
    else
      DataDir := ExpandConstant('{userappdata}\ProjectExporter');

    if DirExists(DataDir) and (not UninstallSilent) then
    begin
      { Default button is MB_DEFBUTTON2 (No) — keep user settings, profiles, and history by default }
      if MsgBox(FmtMessage(CustomMessage('KeepDataQuestion'), [DataDir]),
                mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        DelTree(DataDir, True, True, True);
      end;
    end;
  end;
end;
