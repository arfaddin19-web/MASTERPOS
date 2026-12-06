# MPOS Staff Mobile App (Step 2)

> **Status:** Android build working end-to-end on this machine — a signed
> `.aab` and an installable `.apk` are produced by one command. **Not yet
> submitted anywhere**: no Play Console account exists yet (owner decision,
> 2026-12-06), and no device QA has been run. iOS is deliberately not started.
>
> Read `docs/PARITY-PLAN.md` first — D6 is the route decision and D8 records
> what was actually built.

## 1. What this is

A **Capacitor wrapper around the existing React build**. Not a second
codebase: the same `frontend/dist` that the browser PWA and the installer
ship goes inside the APK.

| | Browser PWA (today) | Staff app (this) |
|---|---|---|
| UI comes from | the server it was opened on | bundled inside the APK |
| API calls | same-origin `/api` | the server the operator picks |
| Install | "Add to home screen" | Play Store |
| Works against cloud | yes (public cert) | yes |
| Works against a local LAN install | yes | **yes** — the point of choosing Capacitor |

## 2. Why Capacitor and not a TWA (D6 → D8)

D6 already flagged it: *an Android app targeting API 30+ does not trust
user-installed CAs by default — a Capacitor wrapper can opt in explicitly via
`network_securityConfig`; a plain TWA cannot.*

That is decisive for MPOS, because **most clients are local installs**:

* a local phone reaches the app over `http://<lan>:5285` (cleartext), or
* over `https://<lan>` with a self-signed / private-CA certificate.

A TWA renders in Chrome and inherits Chrome's network policy — there is no
app-level escape hatch. Capacitor's `network_security_config.xml` is that
hatch, and it is written and shipped (see §5).

Capacitor also gives us **CapacitorHttp**: every axios call leaves through the
native HTTP stack instead of the WebView's, so WebView CORS rules never apply
to the app's API traffic. One build therefore reaches a public HTTPS host and
a plain-HTTP LAN host with no origin allow-listing.

**Chosen over a remote-URL shell** because the UI must be reachable before a
server is known (first run has no server), and because keeping the picker as a
route in our own SPA is far simpler than juggling WebView navigations between
origins.

## 3. Build prerequisites

| Thing | Needed | Where on this machine |
|---|---|---|
| **JDK 21** | Capacitor 9 compiles with source/release 21 | `C:\MASTERPOS\.tools\jdk-21.0.13.1+2` (gitignored; download from Adoptium) |
| Android SDK | platform 37, build-tools 36, platform-tools, accepted licenses | `%LOCALAPPDATA%\Android\Sdk` |
| Node + npm | `@capacitor/*` are regular deps | system |
| Release keystore | only for `-Mode release` | `C:\MASTERPOS-keys\android\` (**outside the repo**, like the licence keypair) |

> **JDK 21 is not optional.** With the machine's system JDK 17 the build dies
> with `error: invalid source release: 21` inside `:capacitor-android`.

## 4. Building

```powershell
# installable APK (debug signing, no keystore needed)
powershell -ExecutionPolicy Bypass -File frontend\build-android.ps1

# the signed .aab Play wants
powershell -ExecutionPolicy Bypass -File frontend\build-android.ps1 -Mode release
```

The script does four things **in this order**, each with a trap behind it:

1. **guard** — refuses to build if any `res/**.xml` comment contains `--`
   (AAPT2 rejects it and names the *line*, not the cause);
2. **`npx vite build`** — *not* `npm run build`, because the `tsc -b`
   baseline still fails on five pre-existing files (same reason CI and
   `installer\publish.ps1` use vite);
3. **`npx cap sync android`** — copies `dist/` + `capacitor.config.ts` into
   `android/`. Skipping this silently ships the *previous* web build;
4. **gradle** — `assembleDebug` or `bundleRelease`.

Outputs:

```
frontend/android/app/build/outputs/apk/debug/app-debug.apk        ~6.7 MB
frontend/android/app/build/outputs/bundle/release/app-release.aab  ~3.4 MB
```

Install on a device: `adb install -r <apk>`.

### Versioning

`versionCode` defaults to `yyMMddHH` (8 digits, well under Android's
2 100 000 000 limit) so every build is automatically newer than the last —
Play requires a *strictly increasing* code and nobody should have to remember
to bump a number. Override with `-VersionCode`. `versionName` is `-VersionName`
(default `1.0.0`).

### Signing

`build-android.ps1 -Mode release` needs `frontend/android/key.properties`,
which is **gitignored** and holds only a path + passwords. The keystore itself
lives at `C:\MASTERPOS-keys\android\masterpos-release.keystore`, next to the
licence keypair — outside the repo, backed up with it.

> **Trap:** `java.util.Properties` treats a lone backslash as an escape, so a
> Windows path must be written with **forward slashes**
> (`C:/MASTERPOS-keys/...`). With backslashes Gradle dies with
> `IOException: The filename, directory name, or volume label syntax is
> incorrect` during `validateSigningRelease` — a message that points nowhere
> near the real cause.

## 5. The network config (`network_security_config.xml`)

```xml
<base-config cleartextTrafficPermitted="true">
    <trust-anchors>
        <certificates src="system" />
        <certificates src="user" />
    </trust-anchors>
</base-config>
```

* **`cleartextTrafficPermitted`** — a local install's phones are told to open
  `http://<server-ip>:5285`. A `<domain-config>` cannot express "any private
  LAN" (it takes a literal host, not a CIDR, and the LAN is unknown at build
  time), so cleartext is app-wide. It does not weaken HTTPS: the flag only
  governs `http://`, and the *operator* chooses which server to talk to.
* **`certificates src="user"`** — makes a phone that installed the site's
  `.cer` (D5's `-UsePrivateCa` path) actually trust it **for this app only**;
  every other app on the phone stays on the system store.
* The cloud VPS needs neither: publicly trusted Let's Encrypt over HTTPS.

This file is the single biggest reason the wrapper is Capacitor rather than a
TWA. **Note:** XML comments must never contain `--`; this file has now broken
the build three times for exactly that.

## 6. Runtime server selection

Nothing is baked into the build. `frontend/src/lib/serverOrigin.ts` resolves
the API base at load:

* **browser** → `/api`, byte-for-byte the same relative call as before, so
  the PWA and installer are unaffected;
* **app** → `<chosen server>/api`, read from the existing
  `localStorage['masterpos.server']`.

First run of the app has no server chosen, so `LoginPage` opens the server
picker immediately (prefilled with the cloud address as a *suggestion*, never
applied silently). Picking one stores it and reloads; in the app that is a
store + reload, **not** a navigation — the app's own origin must stay put.

## 7. Play Console submission checklist

No account exists yet. When one is created:

- [ ] **Create the Play Console account** ($25 one-time) and complete identity
      verification (can take days — start early).
- [ ] **App identity:** package `com.masterpos.app` (cannot change later),
      title `MasterPOS`, category *Business*.
- [ ] **Store listing assets** (all already exist in `frontend/public/`):
      - 512×512 icon → `pwa-512x512.png`
      - 512×512 adaptive foreground → `android/.../mipmap-xxxhdpi/ic_launcher_foreground.png`
      - at least 2 phone screenshots (≥1080×1920) — **not taken yet**
      - short description (≤80 chars) + full description (≤4000) — **not written**
      - feature graphic 1024×500 — **not created**
- [ ] **Privacy policy URL** — *required by Play, not written yet*. Needs a
      public URL describing what the app collects (it collects what the
      server already collects: no extra permissions are requested — only
      `INTERNET`).
- [ ] **Data safety form** — declare no data collected by the app itself.
- [ ] **Content rating questionnaire** — business/POS, no restricted content.
- [ ] **Target audience** — 18+.
- [ ] **Upload** `app-release.aab` to an **internal testing** track first.
- [ ] **Device QA** on a real phone before any wider track:
      - first run shows the server picker;
      - cloud origin logs in;
      - a local LAN origin (`http://<ip>:5285`) logs in — this is the check
        that proves the network config;
      - background/foreground, rotation, and a cold start after changing the
        server.
- [ ] Then closed → production tracks.

### Deliberately not done

* **iOS** — deferred until Android proves the concept (owner decision).
  It will need Xcode/macOS (not available on this machine), an Apple
  Developer account ($99/yr), and a much harder review: Apple's guideline
  4.2 rejects apps that are thin wrappers without added functionality.
* **Any store submission** — no accounts exist yet.

## 8. Traps hit while building this (all avoided by the script/guards)

| Symptom | Cause | Guard |
|---|---|---|
| `The string "--" is not permitted within comments` | a `--` inside an XML comment | step 1 of `build-android.ps1` scans `res/` |
| `invalid source release: 21` | JDK 17 where Capacitor 9 needs 21 | `-JavaHome` defaults to the `.tools` JDK 21 |
| `IOException: filename, directory name, or volume label syntax is incorrect` | backslashes escaped by `java.util.Properties` | forward slashes in `key.properties` |
| `Value is null` at a line that looks fine | `versionCode (x) as Integer` parsed the cast against the setter's *return* | values resolved to locals before `android {}` |
| App ships old UI after a source change | forgot `cap sync` | always build via `build-android.ps1`, never by hand |
| Teal placeholder launcher icon | Capacitor's default art | `Temp\opencode\gen-android-icons.ps1` regenerates from the gold "M" |
