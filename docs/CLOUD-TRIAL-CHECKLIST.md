# Cloud Trial — Test Checklist

*Evaluate the cloud deployment before purchasing the VPS. Everything below
runs against the live trial server; tick what passes. (~20 minutes total.)*

**URL:** `https://163.47.151.148.sslip.io`
**Org:** `vps-trial-traders` · **User:** `vps-owner` · **Pass:** `VpsOwner!2026`

## 1. Access & security (2 min)
- [ ] URL opens with the **padlock** (valid certificate, no warnings)
- [ ] Plain `http://…` redirects to **https**
- [ ] Wrong org code / wrong password → "Invalid username or password"
      (never "company not found")
- [ ] 31 rapid failed logins (from the browser console or a script) →
      eventually **429 "Too many attempts"** *(rate limiting — if you don't
      want to hammer it, skip; it's covered by tests)*

## 2. Core POS flow (8 min)
- [ ] Create a **category, unit, product** (with price) in Settings → Masters
- [ ] Open **POS**, add the product, take **Cash** payment → bill closes
- [ ] The bill appears in **Reports → Sales book** with the right totals
- [ ] **Day End** shows the session and closes cleanly
- [ ] Create a **second user** (Settings → Users), log in as them in a
      second browser/incognito → they see only what their role allows
- [ ] Log back in as owner

## 3. Devices & multi-terminal (3 min)
- [ ] On a **phone or second machine**, open the URL → POS asks the device
      to register to a terminal (the device-lock works from the internet)
- [ ] Settings → Terminals shows the registered device; **Release** makes
      it re-register

## 4. Mobile PWA (2 min)
- [ ] On Android Chrome: menu → **"Install app"** / Add to Home screen
      (HTTPS makes this possible) → launches full-screen

## 5. Printing — the cloud topology (5 min, needs the printer back)
- [ ] Settings → Terminals → **"Create enrollment code"** (code shows once)
- [ ] On the shop PC: run the agent (installer task, or
      `installer\stage\agent\MasterPOS.PrintAgent.exe`) → enter server URL
      `https://163.47.151.148.sslip.io` + the code in the wizard
- [ ] The **Print agents card** shows it **● Online**
- [ ] Sell from the POS → the slip **prints**; card still Online
- [ ] Quit the agent → sell again → slip waits; restart agent → it prints
      (offline recovery)
- [ ] **Release** the agent device in Settings → card drops it, agent
      reports revoked

## 6. Ops sanity (2 min)
- [ ] `C:\MASTERPOS\.deploy\monitor.log` — no FAIL lines (task runs every
      5 min); `monitor.ALERT` absent
- [ ] `C:\MASTERPOS\.deploy\vps-backups\` — tonight's pull adds a fresh
      `.bak` (first 3 already pulled)
- [ ] Server side per `docs/CLOUD-RUNBOOK.md`: `sudo systemctl status
      masterpos-api` active; `journalctl -u masterpos-api` quiet

## 7. Feel test
- [ ] POS stays responsive on **two devices at once**
- [ ] Login page feels instant on a normal connection (p50 ≈ 30 ms from
      the load test)

---

**If the above passes → the VPS purchase keeps everything as-is** (same
IP/host; data, services and tasks all live on this server). If you later
move to a NEW server, `docs/CLOUD-RUNBOOK.md` §"First-boot sequence"
recreates the whole stack in ~30 minutes.

**Before it expires:** the nightly backups now live on TWO disks (VPS +
this machine) — a purchase decision can be made without data-loss anxiety.
