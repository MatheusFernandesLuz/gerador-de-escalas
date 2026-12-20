; Script do Inno Setup (gratuito) - https://jrsoftware.org/isinfo.php
; Rode antes o publicar.bat. Depois abra este arquivo no Inno Setup e clique em Compile.
; O instalador sera criado na pasta "instalador".

[Setup]
; AppId fixo (o nome antigo): mantem a mesma instalacao ao atualizar, mesmo com o novo nome do programa.
AppId=Gerador de Rodizio
AppName=Gerador de Escalas
AppVersion=1.2.0
DefaultDirName={autopf}\GeradorEscalas
DefaultGroupName=Gerador de Escalas
OutputDir=instalador
OutputBaseFilename=Setup_GeradorEscalas
Compression=lzma
SolidCompression=yes
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
SetupIconFile=app.ico
UninstallDisplayIcon={app}\GeradorEscalas.exe

[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "desktopicon"; Description: "Criar atalho na area de trabalho"; Flags: unchecked

[Files]
Source: "publish\GeradorEscalas.exe"; DestDir: "{app}"; Flags: ignoreversion

[InstallDelete]
; Remove o executavel e os atalhos com o nome antigo (versoes ate 1.1.0)
Type: files; Name: "{app}\GeradorRodizio.exe"
Type: files; Name: "{autoprograms}\Gerador de Rodizio.lnk"
Type: files; Name: "{autodesktop}\Gerador de Rodizio.lnk"

[Icons]
Name: "{autoprograms}\Gerador de Escalas"; Filename: "{app}\GeradorEscalas.exe"
Name: "{autodesktop}\Gerador de Escalas"; Filename: "{app}\GeradorEscalas.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\GeradorEscalas.exe"; Description: "Abrir o Gerador de Escalas"; Flags: nowait postinstall skipifsilent
