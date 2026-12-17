; Retro Mania installer with a choice of install folder.
; Velopack's own Setup.exe does the install (so updates keep working); this wizard only asks where.
; Built by the release workflow:  ISCC /DAppVersion=1.2.3 /DVeloSetup=<path to RetroMania-win-Setup.exe> /O<out dir> RetroMania.iss

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef VeloSetup
  #define VeloSetup "..\..\Releases\RetroMania-win-Setup.exe"
#endif

[Setup]
AppId={{6C1F2B9A-6E4D-4C1B-9F5E-2A7D3B8C4E10}
AppName=Retro Mania
AppVersion={#AppVersion}
AppPublisher=Mark
AppPublisherURL=https://github.com/mdoggett76/retro-mania
DefaultDirName={localappdata}\RetroMania
DisableDirPage=no
DisableProgramGroupPage=yes
DisableReadyPage=no
; Per-user install: no administrator prompt. Velopack can't update inside Program Files.
PrivilegesRequired=lowest
; Velopack starts Retro Mania when it finishes, registers it in Settings > Apps and uninstalls it;
; this wizard leaves nothing of its own.
Uninstallable=no
CreateUninstallRegKey=no
UsePreviousAppDir=no
OutputBaseFilename=RetroMania-Install
SetupIconFile=..\..\src\RetroMania.App\Assets\retro-mania.ico
WizardStyle=modern
Compression=none

[Messages]
SelectDirDesc=Where should Retro Mania be installed?
SelectDirLabel3=Retro Mania will be installed in the folder below. Your game library and settings are kept separately in your AppData folder, wherever the app goes.

[Files]
Source: "{#VeloSetup}"; DestDir: "{tmp}"; DestName: "VelopackSetup.exe"; Flags: deleteafterinstall

[Run]
Filename: "{tmp}\VelopackSetup.exe"; Parameters: "--silent --installto ""{app}"""; StatusMsg: "Installing Retro Mania..."; Flags: waituntilterminated

[Code]
function IsProtected(Dir: String): Boolean;
var
  D: String;
begin
  D := Lowercase(AddBackslash(Dir));
  Result := (Pos(Lowercase(AddBackslash(ExpandConstant('{commonpf64}'))), D) = 1) or
            (Pos(Lowercase(AddBackslash(ExpandConstant('{commonpf32}'))), D) = 1) or
            (Pos(Lowercase(AddBackslash(ExpandConstant('{win}'))), D) = 1);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = wpSelectDir) and IsProtected(WizardDirValue) then
  begin
    MsgBox('Retro Mania updates itself, which Windows does not allow inside Program Files or Windows. ' +
           'Please choose another folder, for example D:\Games\Retro Mania.', mbError, MB_OK);
    Result := False;
  end;
end;
