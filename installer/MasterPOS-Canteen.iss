; MasterPOS-Canteen-Setup.exe -- Inno Setup script for the CANTEEN (MPOS CMS) edition.
;
; Same script as MasterPOS.iss, with three differences: the product is branded
; MPOS CMS, the output file is MasterPOS-Canteen-Setup.exe so both installers
; coexist in Output\, and stage\api\wwwroot holds the CANTEEN frontend instead
; of the POS one.
;
; TO REBUILD THIS INSTALLER -- in order:
;   1. cd installer ; .\publish.ps1              stages API, migrator, tools
;   2. cd frontend  ; npx vite build --mode canteen
;   3. copy frontend\dist\* over installer\stage\api\wwwroot\   (replace it)
;   4. in installer\stage\api\appsettings.json set FeedLinesBeforeCut to 6
;      AND BuzzerCommandHex to 1B40 (the SHARED template stays at 2 / "" so
;       restaurant installs are unaffected; 6 + 1B40 are the canteen counter's
;       printer settings, validated on site). provision.ps1 ALSO writes the
;       buzzer into appsettings.Local.json via -BuzzerHex 1B40 below -- Local
;       outranks this file, so keep the two in sync or the client drifts.
;   5. ISCC.exe MasterPOS-Canteen.iss
;
;   Rebuild MasterPOS.iss FIRST if both are due: step 3 replaces the staged
;   wwwroot with the canteen UI, which the POS script must never bundle.
;
; Compiles installer\stage\ into a single offline installer for a client's
; Windows PC. Requires Inno Setup 6 (free -- jrsoftware.org/isinfo.php). Open
; it in the Inno Setup Compiler and Build (Ctrl+F9). See installer\README.md.
;
;
; What this version does (no Windows Service -- the API runs as a hidden
; process kept alive by a mutex-guarded watchdog):
;   1. Collects the SQL Server connection string (auto-detects SQLEXPRESS
;      and pre-fills the matching default).
;   2. Copies published files to C:\MasterPOS.
;   3. Runs tools\provision.ps1 -- generates masterpos-lan.pfx (self-signed,
;      SANs = LAN IPs + hostname + localhost), writes appsettings.Local.json
;      (conn string, random JWT key, LAN-bound http://0.0.0.0:5285 +
;      https://0.0.0.0:443, CORS origins per LAN IP, PrintJobs, Backups),
;      grants the SQL service account Modify on Backups (BACKUP DATABASE
;      runs as SQL, not as us -- without it Backup Now dies with OS error 5),
;      opens Windows Firewall for 5285/443, registers a single hidden logon
;      task "MasterPOS API Watchdog" + a Startup-folder vbs launcher.
;      NOTE: Local config outranks the shipped appsettings.json, so this
;      script's -BuzzerHex (1B40 here) is what the client's slips actually
;      carry -- keep it in sync with the printer test, not the template.
;   4. Creates/updates the database schema via MasterPOS.Migrator.exe.
;   5. Removes the maintenance.flag and starts the watchdog, which starts
;      the API and keeps it alive (no flashing 2-minute scheduler task.
;
; During an upgrade the installer writes C:\MasterPOS\maintenance.flag and
; taskkills MasterPOS.Api.exe in PrepareToInstall -- that keeps the (already
; running) watchdog from reviving the API mid file-copy; tools\start-
; watchdog.ps1 clears the flag and relaunches at the end.

#define MyAppName "MPOS CMS"
#define MyAppVersion "1.0.0"
#define MyAppURL "http://localhost:5285/"

[Setup]
AppId={{6C9F5C2E-6E4B-4C6A-9E9E-3C6B7E6B9C6A}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher=MasterPOS
AppPublisherURL={#MyAppURL}
; C:\MasterPOS -- shop-PC install location, user-writable so backups, logs,
; the pfx and Local config all live with the app without UAC interference.
DefaultDirName=C:\MasterPOS
DisableProgramGroupPage=yes
OutputDir=Output
OutputBaseFilename=MasterPOS-Canteen-Setup
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
UninstallDisplayIcon={app}\MasterPOS.Api.exe
WizardStyle=modern

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "stage\api\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "stage\migrator\*"; DestDir: "{app}\migrator"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "stage\tools\*"; DestDir: "{app}\tools"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "stage\CONFIGURATION-GUIDE.md"; DestDir: "{app}\docs"; Flags: ignoreversion

[Icons]
; The app is a browser UI -- shortcut opens the running server (port 5285).
Name: "{group}\{#MyAppName}"; Filename: "{#MyAppURL}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{#MyAppURL}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"

[Code]
var
  DbPage: TInputQueryWizardPage;

// Probe for a local SQL Server instance and pre-fill the matching default
// connection string. RegQueryStringValue looks up HKLM\SOFTWARE\Microsoft\
// Microsoft SQL Server\Instance Names\SQL\<instance> -> its version dir.
function GetSqlInstanceName(): String;
var
  Path: String;
begin
  Result := '';
  if RegQueryStringValue(HKLM,
       'SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL',
       'SQLEXPRESS', Path) then
    Result := 'SQLEXPRESS'
  else if RegQueryStringValue(HKLM,
       'SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL',
       'MSSQLSERVER', Path) then
    Result := 'MSSQLSERVER';
end;

procedure InitializeWizard;
var
  Instance: String;
  InstanceLabel: String;
begin
  Instance := GetSqlInstanceName();
  if Instance = '' then
    InstanceLabel := 'none found'
  else
    InstanceLabel := Instance;
  DbPage := CreateInputQueryPage(wpSelectDir,
    'Database Connection',
    'Where is this machine''s SQL Server?',
    'MasterPOS stores its data in a SQL Server instance on this machine' +
    ' (or reachable over the network). ' +
    'Machine''s detected instance: ' + InstanceLabel + '.' + #13#10 +
    'If no SQL Server is installed, install SQL Server Express first' +
    ' (free -- search "SQL Server Express download" on microsoft.com, use' +
    ' the default SQLEXPRESS instance), THEN re-run this installer. The' +
    ' value below is pre-filled to match that default; change it if your' +
    ' setup differs (different instance name, or SQL logins instead of' +
    ' Windows auth).');
  DbPage.Add('SQL Server connection string:', False);
  if Instance = 'SQLEXPRESS' then
    DbPage.Values[0] := 'Server=localhost\SQLEXPRESS;Database=MasterPOS;Trusted_Connection=True;TrustServerCertificate=True;'
  else
    DbPage.Values[0] := 'Server=localhost;Database=MasterPOS;Trusted_Connection=True;TrustServerCertificate=True;';
end;

function GetConnString(Param: String): String;
begin
  Result := DbPage.Values[0];
end;

// Upgrades/reinstalls run over a possibly-live install. Drop the
// maintenance.flag FIRST (the watchdog holds off while it exists and this
// app can't revive itself mid-copy), then stop the API so its files unlock.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Result := '';
  NeedsRestart := False;
  ForceDirectories(ExpandConstant('{app}'));
  // Paste-in-place safety for the watchdog.
  SaveStringToFile(ExpandConstant('{app}\maintenance.flag'), 'installing',
                   False);
  Exec('taskkill.exe', '/F /IM MasterPOS.Api.exe', '',
       SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

[Run]
; Re-provision config, cert, firewall, watchdog task (idempotent -- safe on
; every reinstall). The API exe won't self-revive yet: maintenance.flag is
; still set from PrepareToInstall and the watchdog honors it.
; NOTE -- PowerShell path is System32\WindowsPowerShell\v1.0\powershell.exe
; (NOT the System32\powershell.exe stub): some client machines (this one!)
; have had that root stub removed, and CreateProcess on a missing path fails
; with code 2. The v1.0 canonical path always exists wherever PowerShell 5.1
; is installed.
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\tools\provision.ps1"" -AppDir ""{app}"" -ConnString ""{code:GetConnString}"" -BuzzerHex ""1B40"""; WorkingDir: "{app}"; Flags: runhidden waituntilterminated; StatusMsg: "Configuring your install..."

; Create/update the database schema -- the same job `dotnet ef database
; update` does in dev, but as a plain exe so the client needs no .NET SDK.
Filename: "{app}\migrator\MasterPOS.Migrator.exe"; Parameters: """{code:GetConnString}"""; Flags: runhidden waituntilterminated; StatusMsg: "Setting up the database (this can take a minute)..."

; Clear the maintenance flag and launch the watchdog, which starts the API
; on 5285/443 and keeps it alive. No service, no 2-minute scheduler task.
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\tools\start-watchdog.ps1"" -AppDir ""{app}"""; WorkingDir: "{app}"; Flags: runhidden waituntilterminated; StatusMsg: "Starting MasterPOS..."

; Offered on the Finish page.
Filename: "{#MyAppURL}"; Description: "Launch MPOS CMS in your browser"; Flags: postinstall shellexec skipifsilent

[UninstallRun]
; Stop the API + watchdog loop FIRST (else the watchdog revives the API
; while the uninstaller deletes locked files), then drop task/firewall/
; startup copies. uninstall.ps1 is shipped in {app}\tools -- it exists here
; because [UninstallRun] runs before files are removed. RunOnceId: retrying
; a failed uninstall won't double-run these.
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\tools\uninstall.ps1"" -AppDir ""{app}"""; Flags: runhidden waituntilterminated; RunOnceId: "StopAndCleanup"

[UninstallDelete]
; Generated at install time -- not in [Files], so Inno removes them here.
Type: files; Name: "{app}\appsettings.Local.json"
Type: files; Name: "{app}\masterpos-lan.pfx"
Type: files; Name: "{app}\san-record.txt"
Type: files; Name: "{app}\maintenance.flag"
Type: files; Name: "{app}\watchdog.log"
Type: files; Name: "{app}\api-out.log"
Type: files; Name: "{app}\api-err.log"
Type: files; Name: "{app}\install.log"
Type: filesandordirs; Name: "{app}\tools"
; Start-watchdog vbs copied into the user's Startup folder -- remove it too.
Type: files; Name: "{userstartup}\MasterPOS-API.vbs"
