# Hotel installer — QA checklist (test PC)

**Rule: never run the installer on the dev machine** — it stops/repoints the
live API on 5285/443 (AGENTS.md). Run it on a test PC or a clean VM.

## Build under test

| | |
|---|---|
| File | `installer\Output\MasterPOS-Hotel-Setup.exe` |
| Built | 12/15/2026 15:36 (local) |
| Size | 117,246,483 bytes |
| SHA256 | `69463CEBB189188B8EF52F9FCD5824F8AE5D5B2108C9BACE5BA8AC0CAFAA40D5` |
| Source commit | `4d1d615` (master folio, guest-category presets, housekeeping bell, audit double-run guard, filtered soft-delete indexes — all bundled) |

Verify the hash on the test PC before starting:
`Get-FileHash <path>\MasterPOS-Hotel-Setup.exe -Algorithm SHA256`

**Rebuild (if the artifact must be refreshed):**
```
powershell -ExecutionPolicy Bypass -File installer\publish.ps1 -Edition hotel
"C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer\MasterPOS-Hotel.iss
```

**Prerequisite:** SQL Server Express already installed (the installer detects
instances and pre-fills the connection string; it never bundles SQL).

---

## A. Fresh install (clean PC / VM snapshot)

- [ ] **Hash matches** the table above.
- [ ] Right-click → **Run as administrator**; wizard completes with no error
      dialogs. Install log ends without a failed `[Run]` step.
- [ ] `C:\MasterPOS\` contains: `MasterPOS.Api.exe`, `appsettings.json`,
      `migrator\`, `tools\`, `agent\`, `docs\CONFIGURATION-GUIDE.md`.
- [ ] `appsettings.Local.json` exists (connection string + **random** JWT
      key — not the `CHANGE_ME` placeholder) and `masterpos-lan.pfx` exists.
- [ ] `install.log` (in `C:\MasterPOS\`) shows, in order: provision →
      **"Setting up the database"** (Migrator) → watchdog start → print
      cutover. The Migrator step MUST be present — it is what creates the
      schema; the API never does it itself.
- [ ] **Schema:** with SQL Management/`sqlcmd` against the provisioned
      database: `Hotel.MasterFolios` table exists,
      `Hotel.GuestCategories.Code` column exists, and
      `__EFMigrationsHistory` has a row per migration (fresh DB is
      baselined, not partially migrated).
- [ ] Firewall rules exist: `netsh advfirewall firewall show rule
      name="MasterPOS API 5285"` and `name="MasterPOS HTTPS 443"`.
- [ ] Scheduled task `MasterPOS API Watchdog` exists
      (`schtasks /query /tn "MasterPOS API Watchdog"`), and the
      `start-watchdog.vbs` copy landed in the **installing user's** Startup
      folder. ⚠ ISCC emits a known warning here (`PrivilegesRequired=admin`
      vs per-user `userstartup`) — if the vbs landed in the *admin
      account's* folder instead, note it: that is exactly what the warning
      predicts and it must be recorded, not ignored.
- [ ] API answers: `http://localhost:5285/api/health` →
      `{"status":"ok","database":"ok",...}`. HTTPS `https://localhost/`
      shows the self-signed warning (expected).
- [ ] **First-run wizard** (`http://localhost:5285`): create company + admin
      (VAT 13%, Cafe) → **Hotel → Setup → Currencies** shows the seeded
      **NPR** base currency, Guest Categories shows **Standard**, Rate Plans
      shows **Standard Plan** (setup seeding ran).
- [ ] **Hotel edition proof:** the sidebar has the **Hotel** nav section and
      `/hotel/guests` loads (a POS-edition build would not serve these).

## B. Hotel smoke — includes the 12/15 features

- [ ] **Presets:** `Hotel → Guest Categories → Add presets` → DOMESTIC (NPR),
      SAARC (NPR), INTERNATIONAL (USD) with code badges; pressing it again
      creates nothing new.
- [ ] **Nationality mapping:** new guest with nationality `Indian`, book a
      reservation **without** picking a category → the booking comes back
      with **SAARC**; nationality blank → category stays blank.
- [ ] **Group bills:** Front Desk → Group Bills → create with two open bills
      → one tender settles them in room order; each bill keeps its own
      payments.
- [ ] **Housekeeping bell:** check a guest out → the 🔔 shows
      **"Room … needs cleaning"**, clicking it opens the Housekeeping screen.
- [ ] **Night audit (today's fix):** run it once → business date advances and
      the room night posts; **run it again immediately → refused** with
      `The night audit has already been run for … has not started yet.`
- [ ] **Exchange rate (today's fix):** create a rate → **delete it → enter
      the same date again** (this used to 500).
- [ ] **Phone width (≤760px):** open Housekeeping / a Guest Bill on a phone
      or a narrow window → panes stack, no sideways scrolling, row buttons
      wrap to their own line.
- [ ] **LAN device:** `http://<server-ip>:5285` opens from another machine;
      a test slip prints (Printers master → test) via the local drainer.

## C. Reinstall / upgrade (run the SAME installer a second time)

- [ ] Completes cleanly (all steps are idempotent by design).
- [ ] **JWT key + cert password reused** → an already-signed-in terminal
      stays signed in after the upgrade; company data intact.
- [ ] Watchdog task not duplicated; firewall rules not duplicated.
- [ ] Migrator applies any pending migrations (e.g. an install made from
      the 12/13 build gains `AddMasterFolios`, `AddGuestCategoryCode`,
      `FilterHotelSoftDeleteUniqueIndexes`) — verify by re-checking the
      schema items in A.
- [ ] After the upgrade, **reload** browser tabs (stale-JS gotcha): decisive
      check is `http://localhost:5285/assets/index-<current-hash>.js`
      returning 200, and the running app showing the new features.

## D. Reboot + uninstall

- [ ] **Reboot the PC** → within ~2 minutes the API answers again on 5285
      (logon task + watchdog loop; check `watchdog.log`).
- [ ] **Uninstall** (Apps & features) → API stops, files removed, watchdog
      task + firewall rules + startup copy gone; the **database is kept**
      (reinstall sees the same company data).

## E. Record results

Put the outcome (pass/fail per section, plus anything the warnings above
flagged) in `docs/HOTEL-KNOWN-ISSUES.md` next to the "install QA" line.
