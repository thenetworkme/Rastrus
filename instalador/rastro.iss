; Instalador de Rastro. No se compila a mano: lo hace crear.ps1, que le pasa Version, Origen y Salida.

[Setup]
AppId={{6B0C5B0E-7D0B-4C57-9A53-2F6E1D1B8A41}
AppName=Rastro
AppVersion={#Version}
AppPublisher=Rastro
AppPublisherURL=https://github.com/thenetworkme/Rastrus
VersionInfoVersion={#Version}
; Solo para tu usuario: no pide permisos de administrador.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\Rastro
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
SetupIconFile=..\src\rastro.ico
UninstallDisplayIcon={app}\Rastro.exe
UninstallDisplayName=Rastro
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
; Lo cierra el propio Rastro (--quit), para que guarde la sesión.
CloseApplications=no
OutputDir={#Salida}
OutputBaseFilename=Rastro-{#Version}-instalador

[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
; Al actualizar no se pregunta: manda lo que hayas elegido en el menú de Rastro.
Name: "inicio"; Description: "Iniciar Rastro con Windows"; Check: PrimeraVez
Name: "escritorio"; Description: "Crear un acceso directo en el escritorio"; Flags: unchecked

[InstallDelete]
Type: files; Name: "{app}\*.dll"

[Files]
Source: "{#Origen}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{userprograms}\Rastro"; Filename: "{app}\Rastro.exe"; Parameters: "--open"
Name: "{userdesktop}\Rastro"; Filename: "{app}\Rastro.exe"; Parameters: "--open"; Tasks: escritorio

[Registry]
; El mismo valor que escribe "Iniciar con Windows". Al desinstalar lo quita Rastro, y solo si es el suyo.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Rastro"; ValueData: """{app}\Rastro.exe"""; Tasks: inicio

[Run]
Filename: "{app}\Rastro.exe"; Parameters: "--open"; Description: "Abrir Rastro"; Flags: nowait postinstall skipifsilent
; Actualización pedida desde Rastro: es silenciosa y lo vuelve a abrir.
Filename: "{app}\Rastro.exe"; Parameters: "--open"; Flags: nowait; Check: Actualizando

[UninstallRun]
Filename: "{app}\Rastro.exe"; Parameters: "--uninstall"; RunOnceId: "Cerrar"

[Code]
function Actualizando: Boolean;
begin
  Result := ExpandConstant('{param:ACTUALIZAR|0}') = '1';
end;

function PrimeraVez: Boolean;
begin
  Result := not FileExists(AddBackslash(WizardDirValue) + 'Rastro.exe');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Codigo: Integer;
begin
  Result := '';
  if FileExists(ExpandConstant('{app}\Rastro.exe')) then
    if not Exec(ExpandConstant('{app}\Rastro.exe'), '--quit', '', SW_HIDE, ewWaitUntilTerminated, Codigo) or (Codigo <> 0) then
      Result := 'No se pudo cerrar Rastro. Ciérralo desde su ícono, junto al reloj, y vuelve a intentarlo.';
end;
