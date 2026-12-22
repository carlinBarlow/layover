; Layover installer. Build it with installer\build.ps1, which publishes the app into ..\publish and passes the
; version in. Compiling this file by hand works too, after a publish; it then uses the fallback version below.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#define AppExe "Layover.exe"

[Setup]
; The AppId ties upgrades and the uninstaller together. Never change it once an installer has been shared.
AppId={{17645E3C-806C-477B-9134-EE5456B42517}
AppName=Layover
AppVersion={#AppVersion}
AppVerName=Layover {#AppVersion}
AppPublisher=Layover
VersionInfoVersion={#AppVersion}
; Installs for the current user by default (no admin prompt); the first page offers "all users" instead
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
DefaultDirName={autopf}\Layover
DefaultGroupName=Layover
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 1809, the oldest Windows that .NET 10 runs on
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=Layover-Setup-{#AppVersion}
SetupIconFile=..\src\Layover.App\Assets\layover.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName=Layover
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
; The app creates this mutex while it runs (App.xaml.cs, RunningMutexName), so setup and uninstall ask to close it
AppMutex=Layover.Running
CloseApplications=yes
RestartApplications=no

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[InstallDelete]
; An upgrade replaces the player's plugins wholesale, so ones a newer version leaves out don't linger
Type: filesandordirs; Name: "{app}\libvlc"

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{group}\Layover"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\Layover"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "Launch Layover"; Flags: nowait postinstall skipifsilent

[Code]
// The library, watch progress, settings and downloaded artwork live in %LOCALAPPDATA%\Layover, apart from the
// program. They are kept by default, so reinstalling picks up where it left off; the user can choose to remove them.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep <> usPostUninstall then Exit;
  DataDir := ExpandConstant('{localappdata}\Layover');
  if UninstallSilent or not DirExists(DataDir) then Exit;
  if MsgBox('Also delete your Layover library, watch progress, settings and downloaded artwork?' + #13#10#13#10 +
            'Your video files are not touched either way. Choose No to keep everything for a later reinstall.',
            mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    DelTree(DataDir, True, True, True);
end;
