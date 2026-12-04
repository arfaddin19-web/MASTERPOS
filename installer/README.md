# Building and using the MasterPOS offline installer

This turns the source in `../backend` and `../frontend` into one file —
`MasterPOS-Setup.exe` — that installs and runs MasterPOS on a client's
Windows PC. The client's PC needs **SQL Server Express installed first**
(see below), but nothing else: the install carries its own .NET runtime,
its own TLS certificate, runs as a hidden watchdog-supervised process (no
service, no flashing scheduler tasks), and the built-in web UI ships inside
the API binary.

Architecture this installer targets (find it in the root `AGENTS.md`):
API listens on **http://0.0.0.0:5285** (LAN app) + **https://0.0.0.0:443**
(PWA/HTTPS) from a hidden `MasterPOS.Api.exe`, kept alive by a mutex-guarded
watchdog (`tools\watchdog.ps1`) launched through a single hidden logon task
plus a Startup-folder vbs. Everything else — certificates, firewall, CORS,
per-client config — is generated at install time by `tools\provision.ps1`.

---

## What you need to build a release (your machine, not the client's)

- **.NET 8 SDK** — https://dotnet.microsoft.com/download/dotnet/8.0
- **Node.js 18+** — https://nodejs.org
- **Inno Setup 6** — https://jrsoftware.org/isinfo.php (free)

## Building `MasterPOS-Setup.exe`

```powershell
cd installer
.\publish.ps1
```

This (1) builds the frontend with `npx vite build` — **deliberately NOT
`npm run build`**, whose `tsc -b` fails on pre-existing report-tab baseline
errors — and copies it into the API's `wwwroot`; (2) publishes
`MasterPOS.Api` and `MasterPOS.Migrator` self-contained `win-x64` under
`installer\stage\`; (3) copies `tools\*` and `CONFIGURATION-GUIDE.md` into
`stage\`. Then:

1. Open `installer\MasterPOS.iss` in the Inno Setup Compiler.
2. Build it (Ctrl+F9, or Build → Compile).
3. `installer\Output\MasterPOS-Setup.exe` is the file you hand to a client
   — or run yourself, to test, first.

## What `MasterPOS-Setup.exe` does

1. Asks for the SQL Server connection string, **auto-detecting the
   machine's SQL instance** (SQLEXPRESS/MSSQLSERVER) and pre-filling a
   matching default.
2. Copies files to `C:\MasterPOS` (API + migrator + tools + docs).
3. Runs `provision.ps1`: writes `appsettings.Local.json` (connection
   string, fresh random JWT key — reused on reinstall so terminals don't
   get signed out, LAN-bound `Server:Url`/`HttpsUrl`, CORS origins for
   every detected LAN IP, PrintJobs, backup dir); generates the self-signed
   **masterpos-lan.pfx** (10y, SANs = LAN IPs + hostname + localhost,
   regenerated only when the IP set changes); opens firewall rules for
   5285 and 443; registers one hidden logon task **"MasterPOS API
   Watchdog"** + a Startup-folder vbs.
4. Runs `MasterPOS.Migrator.exe` to create/update the schema.
5. Clears the maintenance flag and starts the watchdog → API up on
   `http://localhost:5285/`.

**Optional print agent** (Phase 3, `docs/PRINT-AGENT-PROTOCOL.md`): an
unchecked installer task *"Install the MasterPOS Print Agent"* — only for
shops whose printers must be driven by a MasterPOS server **elsewhere**
(cloud brain / separate print box; a normal same-box install drains
in-process and needs none). Selecting it reveals one extra page (server
URL + one-time enrollment code, both optional) and installs the tray app
under `C:\MasterPOS\agent`, configures it in
`%ProgramData%\MasterPOS\PrintAgent\agentsettings.json`, and registers the
logon task **"MasterPOS Print Agent"**. Leave the page blank and the
agent's own first-run wizard asks instead; a failed code exchange only
logs (`install.log`) and the wizard retries.

During an **upgrade**, `PrepareToInstall` drops `maintenance.flag` and
`taskkill`s the API first, so the already-running watchdog can't revive the
exe mid file-copy; `start-watchdog.ps1` clears the flag and relaunches at
the end. Re-running the installer is safe and idempotent.

## What it deliberately does **not** automate: installing SQL Server itself

The wizard tells the operator to install SQL Server first (and pinpoints
the detected instance), but never silently downloads it — that's a ~250MB
Microsoft download. Before running the installer on a client's PC:

1. Install **SQL Server Express** (free) or Developer edition: search
   "SQL Server Express download" on microsoft.com; accept the defaults
   (instance `SQLEXPRESS`, Windows Auth).
2. *Then* run `MasterPOS-Setup.exe`.

If the Migrator step fails, the usual cause is step 1 skipped or the
connection string not matching — re-run the installer with the corrected
string; it's safe.

## Testing on your own PC first

Do this before any client sees it:

1. Install SQL Server Express on your own PC (a dev instance is fine).
2. Build `MasterPOS-Setup.exe` per the steps above; run it and accept the
   pre-filled connection string.
3. Open `http://localhost:5285/` — you should see the First-Time Setup
   wizard on a fresh database.
4. Confirm `C:\MasterPOS` contents match section 5 of
   `CONFIGURATION-GUIDE.md`; confirm firewall rules "MasterPOS API 5285" /
   "MasterPOS HTTPS 443" exist (`netsh advfirewall firewall show rule
   name="MasterPOS API 5285"`).
5. `schtasks /Query /TN "MasterPOS API Watchdog"` → registered. Kill the
   API (`taskkill /F /IM MasterPOS.Api.exe`) and confirm the watchdog
   brings it back within ~10s (`watchdog.log`).
6. Reboot the PC (no login needed state is fine) and confirm the app comes
   back after logon with nothing run manually.
7. From a second device on the same LAN, load `http://<this-pc-IP>:5285/`
   — the "other terminals" path — and, from a phone,
   `https://<this-pc-IP>` (accept the self-signed warning) to confirm the
   PWA install prompt.
8. Uninstall via Settings → Apps → MasterPOS; confirm the process, task,
   firewall rules, and `C:\MasterPOS` are gone (Backups folder preserved
   by design).

## Everyday operations

See `installer\CONFIGURATION-GUIDE.md` (it ships to the client under
`C:\MasterPOS\docs`) — configuration reference, troubleshooting, printing,
backups, uninstall notes.

## Upgrading

Re-run a freshly built `MasterPOS-Setup.exe`. It reinstalls files, re-runs
the Migrator (applies only new migrations), re-provisions (reusing JWT key
and cert password), and restarts the API. No data is lost.