# MasterPOS — Client Installation & Configuration Guide

This guide is for whoever sets up **MasterPOS** on a client's PC (the shop
server) using the installer, and for the admin who manages the machine
afterwards. It covers what the installer does automatically, what you must
do before/after, the files you'll see on disk, and how to change settings
later.

Filename this install lives in: `C:\MasterPOS`

---

## 1. What is this machine? (Read this first)

MasterPOS is a **local-server-per-client** system. One Windows PC plays
three roles at once:

1. **SQL Server** — where all transaction/data lives. Must be installed
   FIRST (see section 3).
2. **The MasterPOS API** — a hidden background program
   (`MasterPOS.Api.exe`) that serves the whole application.
3. **The built-in web app** — the POS + ERP interface, served by the API
   itself over the shop's local network. Terminals are just browsers.

There is **no internet dependency**: once installed, everything runs on the
shop's own network.

### Ports & URLs

| Port | Purpose | Typical URL |
|------|---------|-------------|
| **5285** | Main app (plain HTTP) | `http://<server-ip>:5285` |
| **443**  | Same app (HTTPS — lets phones install the PWA) | `https://<server-ip>` |

On this machine itself: **http://localhost:5285/** (or use the Start Menu
shortcut). On other devices in the shop: replace `localhost` with this PC's
LAN IP address, e.g. `http://192.168.1.40:5285`.

---

## 2. What MasterPOS-Setup.exe does

The installer:

1. **Asks for the SQL Server connection string** — it auto-detects the
   machine's SQL instance and pre-fills a matching default. Edit if yours
   differs (different instance name, SQL login creds, etc.).
2. **Copies the program files to `C:\MasterPOS`** (API + migrator + tools
   + this guide under `C:\MasterPOS\docs`).
3. **Provisioning** (script `C:\MasterPOS\tools\provision.ps1`):
   - writes `appsettings.Local.json` (this machine's real configuration —
     see section 6),
   - generates the HTTPS certificate `masterpos-lan.pfx` (10-year, valid for
     this PC's LAN IPs + hostname + localhost) — **self-signed by default**.
     Nothing has to be installed on any phone: it accepts the certificate with
     one tap-through. Passing `-UsePrivateCa` signs it with an
     installer-managed private root instead and exports
     `masterpos-root-ca.cer` for hand-out to phones that should see **no**
     warning at all — see §4.5 and §9,
   - opens the Windows Firewall for ports 5285 and 443,
   - registers the **MasterPOS API Watchdog** — a single invisible
     scheduled task that starts at logon, plus a copy in the Startup
     folder. The watchdog starts the API and *restarts it automatically if
     it ever stops answering* (the API can die silently — no crash window —
     and this is the recovery).
4. **Creates the database schema** (runs `MasterPOS.Migrator.exe`).
5. **Starts the API** (via the watchdog).

**No Windows Service is used.** The API runs as a hidden process supervised
by the watchdog. There is no periodically-flashing scheduler task; the
watchdog is one long-running quiet background process.

### Re-running the installer

Safe and intentional: run `MasterPOS-Setup.exe` again to **upgrade** or to
**repair** a broken install. It is fully idempotent — existing config values
(JWT key, cert password) are reused, files are overwritten, the DB is only
migrated with any new schema changes, and no data is lost. Install/uninstall
won't touch your database's data.

---

## 3. BEFORE installing: SQL Server

The installer does **not** install SQL Server (that's a ~250 MB Microsoft
download you shouldn't get silently). Before running the setup:

1. On this PC, install **SQL Server Express** (free) or Developer edition:
   search *"SQL Server Express download"* on microsoft.com.
2. Accept the defaults — instance name **`SQLEXPRESS`**, Windows
   authentication. (The installer's pre-filled connection string matches
   exactly that.)
3. Run `MasterPOS-Setup.exe`.

> If the installer's "Setting up the database…" step fails, the most common
> cause is that SQL Server is missing or the connection string doesn't match
> what's actually installed. Fix and re-run the installer — it's safe.

---

## 4. AFTER installing — first-time setup & check list

1. Open **http://localhost:5285/** on this PC (or use the shortcut). You
   should land on the **First-Time Setup** wizard (on a fresh database).
2. Create the owner/admin account the wizard asks for.
3. From a **second device on the same network** (another till/terminal PC,
   the owner's phone), open `http://<this-pc's-LAN-IP>:5285/` and confirm
   it loads — that proves LAN + firewall are OK. Find the LAN IP with
   `ipconfig` (the IPv4 address, e.g. `192.168.1.40`).
4. **Test a terminal reboot**: reboot the server PC and confirm MasterPOS
   comes back up by itself after login (watchdog), without anyone starting
   anything.
5. **Phones (PWA install)**: open `https://<server-ip>` (note the `https`).

   **Default (self-signed):** your browser will warn about the certificate —
   tap *Advanced → Proceed* once. Nothing gets installed on the phone, and
   Chrome should then offer "Install app".

   **Only if you ran provisioning with `-UsePrivateCa`** (warning-free
   LAN): install `C:\MasterPOS\masterpos-root-ca.cer` as a **CA certificate**
   on each device instead:
   - **Android** → Settings → *Security & encryption → Install a certificate →
     CA certificate* → pick the file.
   - **iOS** → open the `.cer`, then *Settings → General → About →
     Certificate Trust Settings* → enable full trust for
     **MasterPOS Local Root CA**.

   After that `https://<server-ip>` opens with no warning at all.

6. **Phones (PWA install)**: with the certificate trusted, open
   `https://<server-ip>` (note the `https`) — Chrome should offer
   "Install app". The HTTPS + certificate exist exactly so this works.

---

## 5. The install folder — what is what

```
C:\MasterPOS\
├── MasterPOS.Api.exe            the whole application (hidden process)
├── appsettings.json             committed defaults (template — do NOT edit)
├── appsettings.Local.json       THIS machine's real overrides (edit here)
├── masterpos-lan.pfx            HTTPS certificate (regenerated by installer
│                                when the machine's LAN IPs change)
├── masterpos-root-ca.cer        root CA public cert — only when installed
│                                with `-UsePrivateCa`; send it to every phone
├── ca-record.txt                root CA thumbprint — never rotate by hand;
│                                changing it breaks trust on every device
├── cert-issuer.txt              which CA signed the current pfx
├── san-record.txt               which IPs/hostname the cert is valid for
├── maintenance.flag             present ONLY during an upgrade; nothing to do
├── watchdog.log                 watchdog activity log
├── api-out.log / api-err.log    API stdout/stderr (crash forensics)
├── install.log                  installer provisioning log
├── Backups\                     database backup .bak files (via the app's
│                                Settings → Utilities → Database Backup)
├── migrator\MasterPOS.Migrator.exe   offline DB schema tool
├── tools\                       provision.ps1, watchdog.ps1,
│                                start-watchdog.ps1, uninstall.ps1, vbs
└── docs\CONFIGURATION-GUIDE.md  this file
```

---

## 6. Configuration reference (`appsettings.Local.json`)

This file is the single place to change this machine's settings. The API
reads it at startup only — **restart the app after editing** (see
section 8). The installer writes it; edit only when you know why.

| Setting | Meaning | Typical value |
|---|---|---|
| `ConnectionStrings:Default` | Where the data lives | `Server=localhost\SQLEXPRESS;Database=MasterPOS;Trusted_Connection=True;TrustServerCertificate=True;` |
| `Jwt:SigningKey` | Signs login tokens. **Random per install — never share two machines' keys.** 64 chars. | (generated) |
| `Backup:Directory` | Where the in-app backup writes `.bak` files | `C:\MasterPOS\Backups` |
| `Server:Url` | LAN bind for the main app | `http://0.0.0.0:5285` |
| `Server:HttpsUrl` | LAN bind for HTTPS/PWA | `https://0.0.0.0:443` |
| `Server:CertPath` | Certificate filename (relative to install dir) | `masterpos-lan.pfx` |
| `Server:CertPassword` | Password of the pfx (generated per install, reused on reinstall) | (generated) |
| `Cors:AllowedOrigins` | URLs allowed to call the API — includes `localhost` + every detected LAN IP (both schemes) | (generated) |
| `PrintJobs:RetentionDays` | How long printed-slip history is kept (Success/Failed rows) | `30` |
| `PrintJobs:BuzzerCommandHex` | ESC/POS cash-drawer/open-buzzer command (Xprinter) | `1B420300` |

> If the server's **LAN IP changes** (office moved, DHCP changed), re-run
> `MasterPOS-Setup.exe`: it regenerates the certificate for the new IPs and
> updates CORS automatically. You don't touch files by hand.

---

## 7. Printing

Each terminal/till has a printer on its own Windows. When a slip is
printed, the POS posts plain text to the server's **print queue**
(`PrintJobs` in SQL), and the server's background print service sends it as
a raw ESC/POS stream to the configured printer. Nothing is lost if the
server restarts mid-print — the queue survives and drains when it's back.

The cash drawer / order buzzer uses `PrintJobs:BuzzerCommandHex`
(`1B 42 03 00` hex = open-drawer pulse). If a printer model needs a
different drawer command, change it in `appsettings.Local.json`.

---

## 8. Everyday operations

- **Restart the app / apply config changes**: kill the API, watchdog
  restarts it (or run the watchdog directly):
  ```powershell
  taskkill /F /IM MasterPOS.Api.exe
  ```
  The watchdog brings it back within ~10 seconds. To (re)start everything
  cleanly without killing the watchdog: run the hidden launcher
  `C:\MasterPOS\tools\start-watchdog.vbs`.
- **Check health**: browse `http://localhost:5285/`; watch
  `C:\MasterPOS\watchdog.log` and `api-out.log`/`api-err.log` for incidents.
- **Re-run the DB migration** after a schema-changing release (normally
  done by the installer, but possible by hand):
  ```powershell
  cd C:\MasterPOS
  .\migrator\MasterPOS.Migrator.exe "Server=localhost\SQLEXPRESS;Database=MasterPOS;Trusted_Connection=True;TrustServerCertificate=True;"
  ```
- **Back up the database**: in the app, Settings → Utilities → **Database
  Backup**. `.bak` files land in `C:\MasterPOS\Backups`. Restore with
  standard SQL Server tooling.
- **Where other terminals point**: their browsers just hit
  `http://<server-ip>:5285` — no per-terminal install, no config on the
  terminal; the app is served by the server each visit.

---

## 9. Troubleshooting

| Symptom | Likely cause / fix |
|---|---|
| Other PCs can't open the app | Firewall rules missing → re-run installer; or they use the wrong IP (`ipconfig`, use IPv4); or the API is down → `watchdog.log`. |
| Fresh install reaches the Finish page but nothing loads | DB didn't exist — check the Migrator step failed earlier; install SQL Server Express, re-run installer. |
| API silently down | The watchdog handles this; confirm the watchdog task exists (`schtasks /Query /TN "MasterPOS API Watchdog"`). If Watchdog itself is gone, re-run the installer. |
| Phone reports a certificate error | Default self-signed: tap *Advanced → Proceed* once (§4.5). If you installed with `-UsePrivateCa`, that phone is missing `masterpos-root-ca.cer` — install it as a **CA certificate** (§4.5) and the error clears. |
| Want no warning on phones at all | Re-run provisioning with `-UsePrivateCa`, then give every device the `.cer` (§4.5). Note this does **not** unlock a Play Store build — that needs a publicly trusted certificate. |
| PWA install prompt not offered | Certificate must be trusted first (above) **and** the URL must be `https://`, not `http://`. Server IP changed → re-run the installer to regenerate the cert + CORS. |
| Printed slips don't arrive | Check `PrintJobs` rows in the DB and the printer name on that terminal; verify `PrintJobs:RetentionDays`/`BuzzerCommandHex`. |
| Forgot the cert password | It's in `appsettings.Local.json` (`Server:CertPassword`). |

---

## 10. Uninstall

Control Panel → Programs → **MasterPOS**. The uninstaller stops the API and
the watchdog, removes the scheduled task, firewall rules, generated files
(pfx, `appsettings.Local.json`, logs), and the install folder.

- **`Backups\` is intentionally preserved** — an uninstall shouldn't
  destroy your `.bak` files. Remove that folder yourself if you truly want
  everything gone.
- The **database itself** (in SQL Server) is left intact — it contains the
  client's data. Removing the whole product = uninstall the app *and*
  delete the `MasterPOS` database in SQL Server Management Studio.

---

## 11. Build & release notes (for whoever produces the installer)

This section is for **builders**, not for the on-site install. Files you'll
need: `installer\publish.ps1` (stages API + migrator + tools + this guide),
then compile `installer\MasterPOS.iss` with **Inno Setup 6** to get
`installer\Output\MasterPOS-Setup.exe`. See `installer\README.md`.

Notes for builders:

- The frontend must be built with `npx vite build` (NOT `npm run build`,
  whose `tsc -b` step fails on pre-existing report-tab baseline errors).
  `publish.ps1` already does the right thing.
- The API publishes self-contained `win-x64` — the client PC does **not**
  need a .NET runtime.
- The client PC DOES need SQL Server Express pre-installed (section 3).
- When the server's LAN IP changes at a client, **re-running the installer**
  refreshes cert SANs + CORS — no manual cert work.