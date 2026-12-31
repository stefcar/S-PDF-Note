; ==========================================================================
;  S-PDF Note - script dell'installer (Inno Setup 6)
;  Compilato da build.bat:  ISCC.exe /DAppVersion=0.6.0.12 /DSourceDir=... /DOutputDir=... installer\S-PDF.iss
;  - installazione in Programmi (per tutti gli utenti, chiede la conferma di amministratore);
;    dalla finestra iniziale si può scegliere "solo per me" in %LocalAppData%\Programs
;  - .NET 10 Desktop Runtime NON incluso: se manca viene scaricato da Microsoft e installato
;  - cinque lingue: propone quella di Windows (altrimenti inglese) e la passa al programma nel registro
;  - sostituisce le versioni precedenti chiamate "S-PDF" (stesso AppId): la vecchia cartella e i
;    vecchi collegamenti vengono tolti; impostazioni e firme passano al primo avvio
; ==========================================================================

#ifndef AppVersion
  #define AppVersion "0.0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\dist\S-PDF Note"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

#define AppName "S-PDF Note"
#define AppExe "S-PDF-Note.exe"
#define OldName "S-PDF"
#define OldExe "S-PDF.exe"
#define DotNetMajor "10"
; link sempre aggiornato all'ultima versione 10.0.x del Desktop Runtime x64
#define DotNetUrl "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe"
; riserva, versione fissa
#define DotNetUrlFallback "https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/10.0.16/windowsdesktop-runtime-10.0.16-win-x64.exe"
#define DotNetPage "https://dotnet.microsoft.com/download/dotnet/10.0"

[Setup]
AppId={{6E3B2F5A-8C41-4D7B-9A0E-5F1C2D9B7A31}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Stefano C.
AppCopyright=© Stefano C.
VersionInfoCompany=Stefano C.
VersionInfoCopyright=© Stefano C.
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
DefaultDirName={autopf}\{#AppName}
UsePreviousAppDir=no
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#OutputDir}
OutputBaseFilename=S-PDF-Note-Setup-{#AppVersion}
SetupIconFile=..\src\SPdf.App\Assets\spdf.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
ChangesAssociations=yes
ShowLanguageDialog=yes
LanguageDetectionMethod=uilanguage

[Languages]
; la prima vale quando la lingua di Windows non è tra queste
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[CustomMessages]
en.DlTitolo=.NET download
it.DlTitolo=Download di .NET
es.DlTitolo=Descarga de .NET
fr.DlTitolo=Téléchargement de .NET
de.DlTitolo=.NET-Download
en.DlTesto=S-PDF Note needs the Microsoft .NET 10 Desktop Runtime, which is not on this PC.
it.DlTesto=S-PDF Note richiede il .NET 10 Desktop Runtime di Microsoft, che non è presente su questo PC.
es.DlTesto=S-PDF Note necesita .NET 10 Desktop Runtime de Microsoft, que no está en este PC.
fr.DlTesto=S-PDF Note nécessite le .NET 10 Desktop Runtime de Microsoft, absent de ce PC.
de.DlTesto=S-PDF Note benötigt die .NET 10 Desktop Runtime von Microsoft, die auf diesem PC fehlt.
en.DotNetInst=Installing .NET 10 Desktop Runtime...
it.DotNetInst=Installazione di .NET 10 Desktop Runtime...
es.DotNetInst=Instalando .NET 10 Desktop Runtime...
fr.DotNetInst=Installation de .NET 10 Desktop Runtime...
de.DotNetInst=.NET 10 Desktop Runtime wird installiert...
en.DlErrore=.NET 10 Desktop Runtime could not be downloaded (an Internet connection is required).%n%nOpen the Microsoft page to download it by hand? S-PDF Note setup continues anyway.
it.DlErrore=Non è stato possibile scaricare .NET 10 Desktop Runtime (serve una connessione a Internet).%n%nVuoi aprire la pagina di Microsoft per scaricarlo a mano? L'installazione di S-PDF Note continua comunque.
es.DlErrore=No se ha podido descargar .NET 10 Desktop Runtime (hace falta conexión a Internet).%n%n¿Quieres abrir la página de Microsoft para descargarlo a mano? La instalación de S-PDF Note continúa igualmente.
fr.DlErrore=Impossible de télécharger .NET 10 Desktop Runtime (une connexion Internet est nécessaire).%n%nOuvrir la page de Microsoft pour le télécharger manuellement ? L'installation de S-PDF Note continue dans tous les cas.
de.DlErrore=.NET 10 Desktop Runtime konnte nicht heruntergeladen werden (Internetverbindung erforderlich).%n%nMicrosoft-Seite für den manuellen Download öffnen? Die Installation von S-PDF Note wird trotzdem fortgesetzt.
en.DotNetErrore=.NET 10 Desktop Runtime was not installed (confirmation denied or error).%nS-PDF Note will be installed, but it needs .NET to start: Windows will offer to download it the first time.
it.DotNetErrore=.NET 10 Desktop Runtime non è stato installato (conferma negata o errore).%nS-PDF Note verrà installato, ma per avviarlo serve .NET: al primo avvio Windows proporrà di scaricarlo.
es.DotNetErrore=.NET 10 Desktop Runtime no se ha instalado (confirmación denegada o error).%nS-PDF Note se instalará, pero necesita .NET para iniciarse: la primera vez Windows propondrá descargarlo.
fr.DotNetErrore=.NET 10 Desktop Runtime n'a pas été installé (confirmation refusée ou erreur).%nS-PDF Note sera installé, mais il a besoin de .NET pour démarrer : Windows proposera de le télécharger au premier lancement.
de.DotNetErrore=.NET 10 Desktop Runtime wurde nicht installiert (Bestätigung verweigert oder Fehler).%nS-PDF Note wird installiert, benötigt aber .NET zum Starten: Windows bietet den Download beim ersten Start an.
en.EliminaDati=Also delete the S-PDF Note settings, graphic signatures and recovery files?%n(%1)%n%nYour PDFs and notebooks are not touched.
it.EliminaDati=Vuoi eliminare anche impostazioni, firme grafiche e file di recupero di S-PDF Note?%n(%1)%n%nI tuoi PDF e blocchi appunti non vengono toccati.
es.EliminaDati=¿Quieres eliminar también los ajustes, las firmas gráficas y los archivos de recuperación de S-PDF Note?%n(%1)%n%nTus PDF y cuadernos no se tocan.
fr.EliminaDati=Supprimer aussi les paramètres, les signatures graphiques et les fichiers de récupération de S-PDF Note ?%n(%1)%n%nVos PDF et carnets ne sont pas modifiés.
de.EliminaDati=Auch Einstellungen, grafische Unterschriften und Wiederherstellungsdateien von S-PDF Note löschen?%n(%1)%n%nIhre PDFs und Notizbücher bleiben unverändert.
en.Assoc=Add S-PDF Note to "Open with" for .pdf and .p7m files
it.Assoc=Aggiungi S-PDF Note ad "Apri con" per i file .pdf e .p7m
es.Assoc=Añadir S-PDF Note a "Abrir con" para los archivos .pdf y .p7m
fr.Assoc=Ajouter S-PDF Note à « Ouvrir avec » pour les fichiers .pdf et .p7m
de.Assoc=S-PDF Note zu „Öffnen mit“ für .pdf- und .p7m-Dateien hinzufügen
en.FileTypes=File types:
it.FileTypes=Tipi di file:
es.FileTypes=Tipos de archivo:
fr.FileTypes=Types de fichiers :
de.FileTypes=Dateitypen:
en.DocPdf=PDF document (S-PDF Note)
it.DocPdf=Documento PDF (S-PDF Note)
es.DocPdf=Documento PDF (S-PDF Note)
fr.DocPdf=Document PDF (S-PDF Note)
de.DocPdf=PDF-Dokument (S-PDF Note)
en.DocP7m=Signed document (S-PDF Note)
it.DocP7m=Documento firmato (S-PDF Note)
es.DocP7m=Documento firmado (S-PDF Note)
fr.DocP7m=Document signé (S-PDF Note)
de.DocP7m=Signiertes Dokument (S-PDF Note)

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "assoc"; Description: "{cm:Assoc}"; GroupDescription: "{cm:FileTypes}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "Data\*,portable.txt"

[InstallDelete]
; dalla versione precedente: file che non servono più
Type: files; Name: "{app}\portable.txt"
; versioni precedenti chiamate S-PDF: cartella del programma e collegamenti
Type: filesandordirs; Name: "{autopf}\{#OldName}"
Type: files; Name: "{autoprograms}\{#OldName}.lnk"
Type: files; Name: "{autodesktop}\{#OldName}.lnk"

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; lingua confermata qui: il programma la legge al primo avvio, poi vale quella scelta nelle impostazioni
Root: HKA; Subkey: "Software\S-PDF Note"; ValueType: string; ValueName: "Lingua"; ValueData: "{language}"; Flags: uninsdeletekey
; registrazioni della versione chiamata S-PDF (puntavano al vecchio eseguibile)
Root: HKA; Subkey: "Software\Classes\Applications\{#OldExe}"; Flags: deletekey dontcreatekey
Root: HKA; Subkey: "Software\Classes\SPDF.Document"; Flags: deletekey dontcreatekey
Root: HKA; Subkey: "Software\Classes\SPDF.Signed"; Flags: deletekey dontcreatekey
; "Apri con": HKA = tutti gli utenti (HKLM) se installato in Programmi, altrimenti solo utente corrente (HKCU).
Root: HKA; Subkey: "Software\Classes\SPDF.Document"; ValueType: string; ValueName: ""; ValueData: "{cm:DocPdf}"; Flags: uninsdeletekey; Tasks: assoc
Root: HKA; Subkey: "Software\Classes\SPDF.Document\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"",0"; Tasks: assoc
Root: HKA; Subkey: "Software\Classes\SPDF.Document\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Tasks: assoc
Root: HKA; Subkey: "Software\Classes\SPDF.Signed"; ValueType: string; ValueName: ""; ValueData: "{cm:DocP7m}"; Flags: uninsdeletekey; Tasks: assoc
Root: HKA; Subkey: "Software\Classes\SPDF.Signed\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"",0"; Tasks: assoc
Root: HKA; Subkey: "Software\Classes\SPDF.Signed\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Tasks: assoc
Root: HKA; Subkey: "Software\Classes\.pdf\OpenWithProgids"; ValueType: none; ValueName: "SPDF.Document"; Flags: uninsdeletevalue; Tasks: assoc
Root: HKA; Subkey: "Software\Classes\.p7m\OpenWithProgids"; ValueType: none; ValueName: "SPDF.Signed"; Flags: uninsdeletevalue; Tasks: assoc
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "{#AppName}"; Flags: uninsdeletekey; Tasks: assoc
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Tasks: assoc
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".pdf"; ValueData: ""; Tasks: assoc
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".p7m"; ValueData: ""; Tasks: assoc

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; i dati personali (impostazioni, firme) in %LocalAppData%\S-PDF Note restano: si chiede in [Code]
Type: filesandordirs; Name: "{localappdata}\S-PDF Note\Temp"

[Code]
var
  DownloadPage: TDownloadWizardPage;

{ Il .NET Desktop Runtime 10 è già installato? Si cerca nelle cartelle standard di dotnet (x64). }
function DotNetDesktopInstalled(): Boolean;
var
  FindRec: TFindRec;
  Roots: array of String;
  I: Integer;
begin
  Result := False;
  SetArrayLength(Roots, 2);
  Roots[0] := ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\');
  Roots[1] := ExpandConstant('{localappdata}\Microsoft\dotnet\shared\Microsoft.WindowsDesktop.App\');
  for I := 0 to GetArrayLength(Roots) - 1 do
  begin
    if FindFirst(Roots[I] + '{#DotNetMajor}.*', FindRec) then
    begin
      try
        repeat
          if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
          begin
            Result := True;
            Exit;
          end;
        until not FindNext(FindRec);
      finally
        FindClose(FindRec);
      end;
    end;
  end;
end;

function OnDownloadProgress(const Url, FileName: String; const Progress, ProgressMax: Int64): Boolean;
begin
  Result := True;
end;

procedure InitializeWizard;
begin
  DownloadPage := CreateDownloadPage(CustomMessage('DlTitolo'), CustomMessage('DlTesto'),
    @OnDownloadProgress);
end;

function DownloadRuntime(): Boolean;
begin
  Result := False;
  DownloadPage.Clear;
  DownloadPage.Add('{#DotNetUrl}', 'dotnet-desktop-runtime.exe', '');
  DownloadPage.Show;
  try
    try
      DownloadPage.Download;
      Result := True;
    except
      Log('Download dal link principale non riuscito: ' + GetExceptionMessage);
      DownloadPage.Clear;
      DownloadPage.Add('{#DotNetUrlFallback}', 'dotnet-desktop-runtime.exe', '');
      try
        DownloadPage.Download;
        Result := True;
      except
        Log('Download di riserva non riuscito: ' + GetExceptionMessage);
      end;
    end;
  finally
    DownloadPage.Hide;
  end;
end;

function InstallRuntime(): Boolean;
var
  ResultCode: Integer;
  Installer: String;
begin
  Result := False;
  Installer := ExpandConstant('{tmp}\dotnet-desktop-runtime.exe');
  WizardForm.StatusLabel.Caption := CustomMessage('DotNetInst');
  { il runtime si installa per tutto il PC: se l'installer non è già amministratore, Windows chiede la conferma }
  if IsAdminInstallMode then
  begin
    if not Exec(Installer, '/install /quiet /norestart', '', SW_SHOW, ewWaitUntilTerminated, ResultCode) then
    begin
      Log('Avvio dell''installazione di .NET non riuscito: ' + SysErrorMessage(ResultCode));
      Exit;
    end;
    Result := (ResultCode = 0) or (ResultCode = 3010) or (ResultCode = 1638) or DotNetDesktopInstalled();
  end
  else if ShellExec('runas', Installer, '/install /quiet /norestart', '', SW_SHOW, ewWaitUntilTerminated, ResultCode) then
    Result := (ResultCode = 0) or (ResultCode = 3010) or (ResultCode = 1638) or DotNetDesktopInstalled()
  else
    Log('Avvio dell''installazione di .NET non riuscito: ' + SysErrorMessage(ResultCode));
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  ResultCodeDummy: Integer;
begin
  Result := True;
  if (CurPageID = wpReady) and not DotNetDesktopInstalled() then
  begin
    if not DownloadRuntime() then
    begin
      if MsgBox(CustomMessage('DlErrore'), mbConfirmation, MB_YESNO) = IDYES then
        ShellExecAsOriginalUser('open', '{#DotNetPage}', '', '', SW_SHOWNORMAL, ewNoWait, ResultCodeDummy);
      Exit;
    end;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssInstall) and not DotNetDesktopInstalled() and FileExists(ExpandConstant('{tmp}\dotnet-desktop-runtime.exe')) then
  begin
    if not InstallRuntime() then
      MsgBox(CustomMessage('DotNetErrore'), mbError, MB_OK);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{localappdata}\S-PDF Note');
    if DirExists(DataDir) and not UninstallSilent then
      if MsgBox(FmtMessage(CustomMessage('EliminaDati'), [DataDir]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(DataDir, True, True, True);
  end;
end;
