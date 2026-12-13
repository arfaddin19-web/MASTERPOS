; MasterPOS-Hotel-Setup.exe -- Inno Setup script for the MPOS HOTEL edition.
;
; Byte-for-byte the same as MasterPOS.iss except the product identity
; (name/output file) -- the edition lives ONLY in the frontend build, so
; compile stage\ produced by: installer\publish.ps1 -Edition hotel.
; Compiles installer\stage\ into a single offline installer for a client's
; Windows PC. Requires Inno Setup 6 (free -- jrsoftware.org/isinfo.php).
; See installer\README.md for the full flow.
;
; What this version does (no Windows Service -- the API runs as a hidden
; process kept alive by a mutex-guarded watchdog):
;   1. Collects the SQL Server connection string (auto-detects SQLEXPRESS
;      and pre-fills the matching default).
;   2. Copies published files to C:\MasterPOS.
;   3. Runs tools\provision.ps1 -- generates masterpos-lan.pfx (self-signed,
;      SANs = LAN IPs + hostname + localhost), writes appsettings.Local.json
;      (conn string, random JWT key, LAN-bound http://0.0.0.0:5285 +
;      https://0.0.0.0:443, CORS origins per LAN IP, PrintJobs -- carrying
;      forward any existing PrintJobs:Mode -- Backups), opens Windows
;      Firewall for 5285/443, registers a single hidden logon task
;      "MasterPOS API Watchdog" + a Startup-folder vbs launcher. With the
;      optional "print agent" task it also writes the Phase 3 agent's
;      agentsettings.json (%ProgramData%) and registers the "MasterPOS Print
;      Agent" logon task (see docs/PRINT-AGENT-PROTOCOL.md).
;      It does NOT exchange the enrollment code: by the time it runs the API
;      is deliberately stopped (see below), so there is nothing to call.
;   4. Creates/updates the database schema via MasterPOS.Migrator.exe.
;   5. Removes the maintenance.flag and starts the watchdog, which starts
;      the API and keeps it alive (no flashing 2-minute scheduler task).
;   6. Runs tools\cutover-print.ps1 -- now that the API IS up: enrolls the
;      agent (or reuses its stored token), proves the lease channel, and
;      only then writes PrintJobs:Mode = CloudRelay. Any failure leaves the
;      in-process drainer alone (D3 in docs/PARITY-PLAN.md -- an installer
;      must never stop a client's printers with nobody on site to notice).
;
; During an upgrade the installer writes C:\MasterPOS\maintenance.flag and
; taskkills MasterPOS.Api.exe in PrepareToInstall -- that keeps the (already
; running) watchdog from reviving the API mid file-copy; tools\start-
; watchdog.ps1 clears the flag and relaunches at the end.

#define MyAppName "MPOS Hotel"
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
OutputBaseFilename=MasterPOS-Hotel-Setup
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
; Phase 3 print agent (protocol 10.1) -- self-contained tray app; its
; config is written to %ProgramData% by provision.ps1, never from here.
Source: "stage\agent\*"; DestDir: "{app}\agent"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "stage\CONFIGURATION-GUIDE.md"; DestDir: "{app}\docs"; Flags: ignoreversion

[Icons]
; The app is a browser UI -- shortcut opens the running server (port 5285).
Name: "{group}\{#MyAppName}"; Filename: "{#MyAppURL}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{#MyAppURL}"; Tasks: desktopicon
; Launch the agent tray immediately (enrollment wizard / status) without
; waiting for the next logon. Only when the agent task was selected.
Name: "{group}\MasterPOS Print Agent"; Filename: "{app}\agent\MasterPOS.PrintAgent.exe"; Tasks: agent

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"
; Phase 3: UNCHECKED by default -- a normal install drains the print queue
; in-process (PrintJobs:Mode = LocalQueue) and needs no agent. Select it
; only when these printers must be driven by a MasterPOS server elsewhere
; (cloud brain, or a separate print box); selecting it reveals the server
; URL + enrollment code page (ShouldSkipPage below).
Name: "agent"; Description: "Install the MasterPOS Print Agent (ONLY for printing through a remote/cloud MasterPOS server)"; GroupDescription: "Print agent (optional):"; Flags: unchecked

[Code]
var
  DbPage: TInputQueryWizardPage;
  AgentPage: TInputQueryWizardPage;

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

  // Phase 3 print agent: shown ONLY when the "agent" task is ticked
  // (ShouldSkipPage below), so a normal install never sees it. Blank
  // fields are fine -- the tray's first-run wizard asks instead.
  AgentPage := CreateInputQueryPage(wpSelectTasks,
    'Print Agent (optional)',
    'Print through a REMOTE or cloud MasterPOS server?',
    'Tick the print-agent task on the previous page only when these printers' +
    ' should be driven by a MasterPOS server somewhere ELSE (a cloud install,' +
    ' or a second box hosting the database). On a normal install -- server' +
    ' and printers on this same PC -- leave the task un-ticked: the local' +
    ' queue drains itself and no agent is needed.' + #13#10#13#10 +
    'Server address: the URL the agent should reach. For this machine''s own' +
    ' server use http://<this-machine>:5285 -- plain http on purpose, the' +
    ' self-signed LAN certificate is not trusted by the agent. Cloud installs' +
    ' use their normal https address.' + #13#10 +
    'Enrollment code: mint one from the cloud admin first; leave blank and' +
    ' the agent''s tray wizard will ask on first launch instead.');
  AgentPage.Add('Server address (blank = ask on first launch):', False);
  AgentPage.Add('Enrollment code (optional):', False);
end;

// The agent page exists only for the agent task -- skipping it keeps the
// normal install flow byte-for-byte what it was.
function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  if (AgentPage <> nil) and (PageID = AgentPage.ID) and
     (not WizardIsTaskSelected('agent')) then
    Result := True;
end;

// Quotes/newlines would break both the JSON body and the command line the
// values are spliced into -- strip them rather than escaping.
function SanitizeAgentValue(V: String): String;
var
  I: Integer;
begin
  Result := '';
  for I := 1 to Length(V) do
    if (V[I] <> '"') and (V[I] <> #13) and (V[I] <> #10) then
      Result := Result + V[I];
  Result := Trim(Result);
end;

function GetAgentServerUrl(Param: String): String;
begin
  Result := SanitizeAgentValue(AgentPage.Values[0]);
end;

function GetAgentEnrollmentCode(Param: String): String;
begin
  Result := SanitizeAgentValue(AgentPage.Values[1]);
end;

// Extra arguments appended to provision.ps1: "-Agent" only when the task is
// selected (provision is also run by silent installs where the page never
// appeared -- blank values there mean "leave any existing setup alone").
function GetAgentParams(Param: String): String;
var
  Url, Code: String;
begin
  Result := '';
  if not WizardIsTaskSelected('agent') then
    Exit;
  Result := ' -Agent';
  Url := GetAgentServerUrl('');
  Code := GetAgentEnrollmentCode('');
  if Url <> '' then
    Result := Result + ' -AgentServerUrl "' + Url + '"';
  if Code <> '' then
    Result := Result + ' -AgentEnrollmentCode "' + Code + '"';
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
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\tools\provision.ps1"" -AppDir ""{app}"" -ConnString ""{code:GetConnString}""{code:GetAgentParams}"; WorkingDir: "{app}"; Flags: runhidden waituntilterminated; StatusMsg: "Configuring your install..."

; Create/update the database schema -- the same job `dotnet ef database
; update` does in dev, but as a plain exe so the client needs no .NET SDK.
Filename: "{app}\migrator\MasterPOS.Migrator.exe"; Parameters: """{code:GetConnString}"""; Flags: runhidden waituntilterminated; StatusMsg: "Setting up the database (this can take a minute)..."

; Clear the maintenance flag and launch the watchdog, which starts the API
; on 5285/443 and keeps it alive. No service, no 2-minute scheduler task.
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\tools\start-watchdog.ps1"" -AppDir ""{app}"""; WorkingDir: "{app}"; Flags: runhidden waituntilterminated; StatusMsg: "Starting MasterPOS..."

; D3 print cutover -- runs LAST, once the API is actually answering, because
; enrollment and the lease probe both need it (PrepareToInstall stopped it
; for the whole file-copy). Flips PrintJobs:Mode = CloudRelay only after the
; agent is enrolled AND its lease channel is proven; otherwise it leaves the
; local drainer exactly as it was and says so in install.log. Always passes
; -AppDir; {code:GetAgentParams} only adds -Agent/-AgentServerUrl/
; -AgentEnrollmentCode when the task was selected this run -- an UPGRADE
; still finds a previously-installed agentsettings.json and verifies it.
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\tools\cutover-print.ps1"" -AppDir ""{app}""{code:GetAgentParams}"; WorkingDir: "{app}"; Flags: runhidden waituntilterminated; StatusMsg: "Verifying print agent..."

; Offered on the Finish page.
Filename: "{#MyAppURL}"; Description: "Launch MPOS Hotel in your browser"; Flags: postinstall shellexec skipifsilent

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
; The Phase 3 agent's runtime config (token/device id) lives in
; %ProgramData% -- written by provision.ps1 / the tray wizard, never by
; [Files] -- so it needs its own removal (mirrors appsettings.Local.json).
Type: filesandordirs; Name: "{commonappdata}\MasterPOS\PrintAgent"
; Start-watchdog vbs copied into the user's Startup folder -- remove it too.
Type: files; Name: "{userstartup}\MasterPOS-API.vbs"