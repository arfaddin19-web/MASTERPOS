# PARITY PLAN — one MPOS, two hosts

> **Status:** agreed 2026-12-04 (owner decision). This is the plan of record
> for steps 1–3 below. Read before starting any of that work; it records the
> *why* behind each choice so a later session does not re-litigate them.

## The mandate

MPOS ships **both** local (client's own machine) and cloud (your VPS). A
client picks one. Everything must be **identical** — the only difference
allowed between the two is *where the server runs*.

## The agreed sequence

| Step | What | Why this order |
|---|---|---|
| **1** | **Parity** — local and cloud become one architecture on two hosts | Every later artefact (app, website) has to work against BOTH. Building them against a forked backend means building twice. |
| **2** | **Staff mobile app** → App Store + Play Store | Staff POS on phone/tablet. |
| **3** | **Website + ordering**, built **separately**, integrated into MPOS only for clients who ask | Keeps the customer-facing site out of the core until it has proved itself. |

Step 3's ordering conflicts with work already started — D7 below records that
the website-ordering work was parked on 2026-12-04 and **resumed on
2026-12-06**, so step 3 is partly in flight rather than untouched.

## Decisions (D1–D7)

**D1 — Sequence:** parity → mobile → website+ordering. (See table above.)

**D2 — Parity bar: one architecture, both hosts.** Everything becomes
identical *except* local being single-company. Notably this does **not** allow
keeping local's username-only login or local's in-process printer drainer —
both must match cloud.

**D3 — Printing: enroll first, then flip.** New installs ship
`PrintJobs:Mode = CloudRelay` + the print agent from day one. **Existing
installs keep their working in-process drainer until the installer has
successfully enrolled and verified an agent lease, and only then flips the
mode.** Rationale: an installer upgrade that flips the mode before enrollment
stops a client's printers dead with no one on site to notice — a cutover that
is atomic, not aspirational. The code-side prerequisite (slice 1) is that the
`IPrintDispatcher` fork keys off `PrintQueueMode` instead of
`Deployment:Mode`, which it did not.

**D4 — Login is identical on both: two fields, no org code.** *(REVISED
2026-12-06. The first implementation made the org field appear on BOTH hosts
so the forms matched; the owner rejected that — and the better answer is to
delete the field rather than equalise it.)*

Every cloud client gets their own address — `clienta.mpossoftware.com.np` —
and `CloudTenantResolver.ExtractLabel` reads the **first DNS label** as the
tenant, so **the URL is the org code**. A local install is single-company and
never needed one. Result: **Username + Password, nothing else, on both hosts.**

The *server* contract is deliberately unchanged: `LoginRequest.Org` still
exists and Cloud still answers "Organisation code is required." when a host
names no tenant — so `HostLoginTests` and `LoginOrgCodeTests` keep pinning
that fallback, and an API client still has a way in. What changed is the
**form**: it no longer renders a box nobody can fill.

The one case where a Cloud host names no tenant (apex, bare IP, unknown
label) now shows guidance instead of a dead field — *"Open your own MasterPOS
address — for example clienta.mpossoftware.com.np"* — because the server can
only answer with an error for a field that no longer exists.

`app-info`'s `localOrgName` feeds the same "Signing in to …" line a branded
cloud address gets, so the two screens match in wording as well as shape.
`OnPremTenantResolver` still returns null: local login stays byte-for-byte
username-only, and D2's single-company *capability* gap is untouched.

**Verified live before shipping:** on the VPS the branded host
`vps-trial-traders.163.47.151.148.sslip.io` (cert already issued, valid to
2027) resolves the tenant and answers a bad password with the vague
`Invalid username or password.`, while the bare host still answers
`Organisation code is required.` — i.e. the field was only ever load-bearing
on a host that names nobody.

**D5 — Local TLS: self-signed by default, private CA opt-in.** *(REVISED
2026-12-05 after the first build shipped it the other way round.)*

`provision.ps1` issues a **self-signed** `masterpos-lan.pfx` by default: a phone
sees one tap-through (*Advanced → Proceed*) and **nothing gets installed on any
device**. Passing `-UsePrivateCa` switches to a **persistent** CA per site
(not per reinstall — otherwise every upgrade would invalidate every phone),
installed in the server's Windows Trusted Root, with the leaf issued from it
and `masterpos-root-ca.cer` exported for hand-out.

**Why the default flipped:** the original D5 made the CA automatic, and the
per-device cost of that turned out to be *more* friction than it removed —
every phone needs the profile installed, iOS needs a second Certificate Trust
Settings toggle, and the whole ritual repeats on every device the client ever
buys. Clients objected. A tap-through needs no ceremony at all.

**Also worth recording:** the private CA never solved the real endgame anyway.
Play Store distribution wants a **publicly trusted** certificate, and Android
apps targeting API 30+ ignore user-installed CAs unless the app opts in — so
per-device `.cer` was never the road to the store app. If step 2 needs a
trusted origin, the answer is a client-owned domain + Let's Encrypt (D3-style
"the clean path, not the shortcut"), not this switch.

> **Accepted cost when `-UsePrivateCa` IS used:** trust does not reach the
> network by itself. Every phone/tablet must install the CA profile (Android:
> Settings → Install certificate; iOS: install the profile **and** enable Full
> Trust in Certificate Trust Settings). A forgotten device = certificate error
> on that device only.
> **Step-2 implication:** an Android app targeting API 30+ does not trust
> user-installed CAs by default — a Capacitor wrapper can opt in explicitly via
> `networkSecurityConfig`; a plain TWA cannot. Decide the wrapper *with this in
> mind*.

**D6 — Mobile route: PWA / web wrapper.** The frontend is already an
installable PWA (`manifest.webmanifest` + `sw.js`, HTTPS-gated install prompt).
Wrap that React app (TWA on Android, Capacitor/PWABuilder on iOS) rather than
reimplementing the staff POS natively — a second native codebase would put
permanent pressure on the parity you are buying in step 1. Known risk: Apple's
rules against thin web wrappers make iOS the harder of the two stores.

**D7 — Website ordering: RESUMED 2026-12-06** (was: *parked*, commit
`0a99ce6`; owner confirmed the resume). Active in the working tree again:
`GET /api/web/menu` + `POST /api/web/orders`, a `WebOrders` config block
(`Enabled = false` by default, so an install that never asked for it answers
404 on both routes), `WebOrder`, `WebOrderIngestService`, and the
`AddWebOrdering` migration. **It is not committed yet**, so it rides along in
any deploy of the working tree — which the owner has accepted for the
2026-12-06 deploys.

**D8 — Step 2 build route: Capacitor with BUNDLED assets, Android first.**
*(Settled 2026-12-06, refining D6.)* Owner decisions: Capacitor over a TWA,
a **configurable origin** rather than one hard-coded server, **Play Store
first**, and **no store accounts yet** — so the deliverable is a signed,
installable build plus a submission checklist, not a listing.

Why Capacitor and not a TWA: D6 already noted that an Android app targeting
API 30+ ignores user-installed CAs and *a plain TWA cannot opt back in*. MPOS's
clients are mostly **local installs**, where phones reach the server over
`http://<lan>:5285` or a self-signed `https://<lan>` — exactly the cases a TWA
cannot handle. Capacitor's `network_security_config.xml` can, and
`CapacitorHttp` sends API calls through the native stack so WebView CORS never
applies to them. One build therefore reaches the cloud and a LAN box.

Why **bundled** assets rather than a remote-URL shell: the UI must be usable
*before* any server is known (first run has none), and keeping the server
picker as a route in our own SPA is far simpler than juggling WebView
navigations between origins. The cost — UI updates ship with a store release
instead of a deploy — is accepted for now and recorded in
`docs/MOBILE-APP.md` §2.

**Known consequence:** the APK's UI version and a client's server version can
skew (a local client may run an older API than the app expects). Not yet
guarded; revisit when the API starts changing shape.

Full detail, build commands, prerequisites, the Play checklist and the traps:
**`docs/MOBILE-APP.md`**.

**Open (decide at step 3):** website as a codebase *inside* MPOS
(multi-tenant schema, gated by a `RequireFeature`-style per-client toggle) vs a
**standalone service** talking to MPOS over an API contract. Both viable.
The resumed in-tree work has chosen **inside MPOS** — the routes live in
`MasterPOS.Api` and the order row in the same database — so that fork is
effectively made; confirm it is deliberate before it reaches a paying client.

## Step 1 — parity gap analysis

Every fork already sits behind a strategy interface (§4.2 rule 2), and the
dual CI matrix runs both modes — so this is *shrinking* forks, not new
plumbing.

| Area | State when this doc was written | Verdict |
|---|---|---|
| **Licensing** | `ILicenseSource` does not exist — both modes read `license.dat` + machine fingerprint | ✅ already identical |
| **Print — drain mode** | `PrintQueueMode` already supports OnPrem+CloudRelay via `PrintJobs:Mode` | ✅ config-only |
| **Print — dispatcher** | keyed on `Deployment:Mode`, could disagree with the drain mode | ❌ **slice 1, fixed** |
| **Login** | `CloudTenantResolver` (host/org) vs `OnPremTenantResolver` (null) — different screens | ✅ **slice 3 done** — field deleted, two fields both hosts (D4 rev) |
| **Multi-company** | local is 1-company by construction (setup rejects a 2nd; `/onboarding` Cloud-gated 403) | ✅ **accepted difference (D2)** |
| **TLS** | 10-year `masterpos-lan.pfx`: **self-signed by default** (one tap-through per phone), private CA available via `-UsePrivateCa` (D5) | ⚠️ slice 2 (D5, opt-in) |
| **Deploy / installer** | Inno installer + robocopy vs tar + `app/systemd` | ✅ inherent — *is* "the server differs" |

### The bug slice 1 fixed

`IPrintDispatcher` forked on `Deployment:Mode` while the drainer forked on
`PrintQueueMode`. For an OnPrem install running `PrintJobs:Mode=CloudRelay`
(D3's unified path) those disagreed: the drainer correctly did **not** run, but
the dispatcher still validated printer names against *this* machine — which is
wrong the moment the agent lives elsewhere, and wrong for the printer picker
too (`LocalPrinters()` would list the wrong machine's printers, or the API
host's at all on Linux).

Both forks now read the same `PrintQueueMode` singleton, so they cannot drift:

- `LocalQueue` → this process drains → validate here (today's behaviour, byte-for-byte)
- `CloudRelay` → an agent drains → store the name unvalidated; the printer
  list comes from the **Printers CRUD**, exactly as Cloud works today

The cloud guarantee is untouched: Cloud is forced to `CloudRelay`, so a Cloud
process always gets `CloudEnqueueDispatcher` and still never touches winspool
(roadmap Phase 2).

## Step 1 — build order

Each slice is independently shippable; nothing flips a live client's printers
until slice 4 has proven an enrollment.

1. **Fix the dispatcher fork** — key `IPrintDispatcher` off `PrintQueueMode`. *(code, no behaviour change at defaults)*
2. **Cert provisioning** — self-signed default (no per-device action) with the private-CA path behind `-UsePrivateCa`: persistent CA + issued server cert + Trusted Root install in `provision.ps1`, `masterpos-root-ca.cer` exported for hand-out, guide steps for the devices that use it (D5).
3. **Login unification** — identical screen both modes (D4). **✅ shipped, then REVISED 2026-12-06** — see D4 above. The field was first made to appear on both hosts with `localOrg` pre-filling it; the owner rejected that shape, and the final answer is **the field is gone entirely**: every cloud client has a subdomain (the URL is the org code), a local install is single-company, so both hosts draw **Username + Password**. What remains of the work: `app-info` still returns `localOrg`/`localOrgName` (mode-blind, never guessed), and `localOrgName` now feeds the same "Signing in to …" line a branded cloud address shows — including on installs whose row predates slug derivation, where the slug is null but the name is not. `LoginPage` also gains a guidance line for a Cloud host that names no tenant. Pinned by `LocalOrgLoginTests` (3).

   > **The NULL-slug caveat (found by probing the deployed local install,
   > 12/6):** an install set up before 11/21/2026 has `Companies.Slug = NULL`
   > (the wizard only started deriving codes then). When the org field existed
   > that meant nothing to pre-fill. After the field was deleted it costs
   > nothing: `GetLocalOrgAsync` reports the company's **name** even when the
   > slug is null, so the "Signing in to …" line still renders — only the
   > unused `localOrg` code stays null. No slug backfill was performed, and
   > none is needed for login (local never reads it; a NULL slug on Cloud
   > would be a pre-slug-era local install, not a cloud tenant).
4. **Enrollment-gated print flip** — installer enrolls agent → verifies a lease → *then* writes `PrintJobs:Mode = CloudRelay` (D3). Fail ⇒ leave the drainer alone and say so. **✅ shipped** — see "Slice 4" below.
5. **Parity checklist** — a documented A/B gate run alongside the existing dual CI matrix, so "same" is a test rather than a claim. **✅ shipped** — see "Slice 5" below.

## Slice 4 — the print cutover (shipped 2026-12-06)

### The finding that reshaped it

`MasterPOS.iss` `PrepareToInstall` **taskkills `MasterPOS.Api.exe`** and drops
`maintenance.flag` (which `watchdog.ps1` honours), and `provision.ps1` runs in
`[Run]` *before* `start-watchdog.ps1` brings the API back. So **the API is
deliberately down for the whole of provisioning** — which means
`provision.ps1`'s `Invoke-RestMethod …/api/print/agent/enroll` has no server
to talk to and could only ever log `WARNING: … enrollment failed` and carry
on. The enroll-then-flip gate could not live where it was written; the
installer's header comment claiming otherwise has been corrected.

### Where it lives now

**`installer/tools/cutover-print.ps1`**, a new `[Run]` step **after**
`start-watchdog.ps1`. It flips `PrintJobs:Mode = LocalQueue → CloudRelay` only
when every link holds, in this order:

1. `/api/health` answers (the API is up now);
2. `Deployment:Mode` is not Cloud (Cloud is hard-forced to CloudRelay anyway);
3. an agent token exists — the stored one, or a fresh exchange from
   `-AgentEnrollmentCode`;
4. the **agent process is running** (started via `schtasks /Run` if it was
   not) — a relay with no agent behind it *is* D3's dead-printer outcome;
5. **pre-flip** `POST /api/print/agent/jobs` → **409**. The 409 proves the
   token authenticates (the guard filter runs before the action) and that the
   mode really is `LocalQueue`;
6. write `PrintJobs:Mode = CloudRelay`, restart the API;
7. **post-flip** the same call → **200 `{jobs:[]}`**. This is the half that
   step 5 structurally *cannot* prove: the controller checks
   `IsLocalQueue` first and returns before the `X-Device-Id` match and the
   device-binding/revocation checks, so those only get exercised after the
   flip. 200 means token + header + binding + the CloudRelay lease route all
   accepted **this** agent.

**Any failure leaves `PrintJobs:Mode` alone** and writes its reason to
`install.log` — 13 named outcomes, so the log always says *which* link broke:
`skipped-no-agent`, `skipped-cloud`, `skipped-api-down`, `already-relay`,
`skipped-enroll-failed`, `skipped-no-token`, `skipped-agent-not-running`,
`skipped-unreachable`, `skipped-token-rejected`, `skipped-unexpected`,
`rolled-back-restart-failed`, `rolled-back-verify-failed`, `flipped`.
**A failure *after* the flip rolls back to `LocalQueue` and restarts again** —
so the worst case is a brief restart, never a silent cutover.

Supporting fix: `provision.ps1` rebuilds `appsettings.Local.json` wholesale on
every run, so it now **reads `PrintJobs` back first and carries every key
forward** (notably `Mode`). Without that, the next reinstall would silently
undo a completed cutover — the same failure D3 forbids, pointing the other
way.

### What is and is not verified

Verified: enrollment, token authenticity, device-id/binding acceptance, the
lease route serving this agent, and the config round trip — all machine-checked
by `Temp\opencode\cutover-test.ps1` (**36/36** across 14 cases, covering all
13 outcomes) driving the shipped script
through every branch against a throwaway `AppDir` with injectable seams (no
live API, no agent, no printer), plus `provision-config-test.ps1` (**13/13**)
running the real config block for the preservation rules.

**Not verified by anything automated: that a real slip comes out of a real
printer.** That needs an installer run on a test PC with a printer attached —
the same installer-QA gate `publish.ps1` already defers to. Until that runs,
slice 4's acceptance box stays honest-but-unproven end-to-end.

One bug this test work caught, worth keeping: PowerShell variables are
**case-insensitive**, so a local `$enroll = $null` silently overwrote the
`$Enroll` seam parameter and every run fell through to the real HTTP call.
Renamed to `$enrollResp`; the harness case that caught it stays in the table.

## Slice 5 — the parity gate (shipped 2026-12-06)

The dual CI matrix proves *each* mode works. It cannot prove the two modes
answer the **same** way, because a leg only ever sees its own host — that is
the gap this slice closes: *"same" becomes an assertion, not a claim.*

### The A/B test

**`backend/tests/MasterPOS.Tests/ParityContractTests.cs`** boots an OnPrem
host **and** a Cloud host against **one throwaway database**, provisions a
company through the wizard, then sends both hosts the *same* anonymous
requests:

| Checked | Why it is the parity contract |
|---|---|
| Same HTTP status on every anonymous route (`/api/app-info/version`, `/api/health`, `/api/license`) | a mode that 404s/500s something the other serves is a fork |
| **Same property names** in each body | a field present on one host and absent on the other is exactly the fork D2 exists to remove |
| `version` equal everywhere | both read `ApiVersion.Current()`, so an "orphan API" can never show one build here and another there |
| **`localOrg` / `localOrgName` equal** | the same database must tell both hosts the same org — this is what makes D4's login form identical. It fails if anyone re-forks the read on `Deployment:Mode` |
| `org` null on both | the branded-host signal is absent off a subdomain, on both |
| `status`/`database` = `ok` on both | health agrees about the world |
| `/api/print/agent/status` with no token → **401 on both** | the auth wall did not fork with the mode either |

The **one** difference it asserts is the accepted one (D2/D4): `mode` reports
what the host was configured with. That is the mode, not a behaviour.

### Every gap row, and the test that pins it

| Gap-analysis row | Pinned by |
|---|---|
| Licensing (already identical) | `ParityContractTests` (same `/api/license` shape both hosts) |
| Print — drain mode | `PrintDispatchModeTests` (drainer registration fork), `PrintAgentTests` (409 vs serves) |
| Print — dispatcher (slice 1) | `PrintDispatchModeTests`, `PrintControllerModeTests` |
| Login (slice 3) | `LocalOrgLoginTests`, `ParityContractTests`, `AppInfoModeTests`, `HostLoginTests`, `LoginOrgCodeTests` |
| Multi-company — **accepted difference (D2)** | `OnboardingTests` (`/onboarding` Cloud-gated 403 on OnPrem), `LoginOrgCodeTests.OnPrem_login_ignores_the_org_field_entirely` |
| TLS (slice 2, D5) | `Temp\opencode\ca-blocktest.ps1` — 34/34 on the real `provision.ps1` block. **Installer-side, not in CI** (it needs the Windows cert stores) |
| Print cutover (slice 4, D3) | `Temp\opencode\cutover-test.ps1` 36/36 + `provision-config-test.ps1` 13/13. **Installer-side, not in CI** |
| Deploy / installer | inherent — *is* "the server differs" |

### How to re-run the gate

```powershell
# both legs, then the failure classifier (the 13-failure baseline must hold)
$env:DEPLOYMENT__MODE = 'Cloud'   # or unset for OnPrem
dotnet test backend/tests/MasterPOS.Tests --blame-hang --blame-hang-timeout 8min `
  --logger "trx;LogFileName=x.trx" --results-directory <dir>
backend\tests\check-known-failures.ps1 -TrxPath <dir>\x.trx
```

Two installer-side harnesses are **not** in CI and must be run by hand after
any edit to `provision.ps1` or `cutover-print.ps1`:

```powershell
powershell -File Temp\opencode\ca-blocktest.ps1          # D5 cert block
powershell -File Temp\opencode\cutover-test.ps1          # D3 cutover
powershell -File Temp\opencode\provision-config-test.ps1 # config rebuild
```

### Live A/B (two real deployments)

For a human sanity pass against the actual local box and the actual VPS:

```powershell
(Invoke-WebRequest http://127.0.0.1:5285/api/app-info/version -UseBasicParsing).Content
(Invoke-WebRequest https://163.47.151.148.sslip.io/api/app-info/version -UseBasicParsing).Content
```

Expected: identical field sets, `version` equal, `mode` differing, and the
login page drawing the **same three inputs** on both (`Username`,
`Organisation code`, `Password`). *Run for real on 12/6 after slice 3 — both
hosts returned the same six fields and the same input set; the only observed
difference was `localOrg` being populated on the cloud VPS and null on this
local box, which is the documented slug caveat above, not a fork.*

## Step 1 — acceptance

- [x] Dual CI matrix green *(enforced by `check-known-failures.ps1` + `ci.yml`; last run **13 failed / 274 passed / 287 total**, classifier exit 0 — the 13 are the documented WIP baseline)*
- [x] A local install and a cloud install answer the same login screen *(slice 3, revised 2026-12-06: the org field is **deleted**, so both hosts draw Username + Password — see D4. Server fallback still pinned by `HostLoginTests`/`LoginOrgCodeTests`; the form pinned by `LocalOrgLoginTests`)*
- [ ] A local install enrolls an agent and prints through it (slice 4) — *the cutover logic itself is proven (`cutover-test.ps1` 36/36, `provision-config-test.ps1` 13/13); the end-to-end leg needs an installer run on a test PC with a printer, which cannot happen on this machine*
- [ ] `provision.ps1` issues a self-signed cert by default (no per-device install), and with `-UsePrivateCa` issues a CA-signed one whose `.cer` makes a phone load the app with no warning
- [x] Multi-company still refused on local (the two gates unregressed) — *`SetupAndAuthTests.Setup_rejects_a_second_call_once_a_company_exists` + `OnboardingTests.Onboarding_is_forbidden_on_an_onprem_install`, both green in the run above*

## Step 2 — staff mobile app (started 2026-12-06)

Route settled as **D8** above. What exists now:

* `frontend/capacitor.config.ts` — bundled assets, `androidScheme: https`,
  `CapacitorHttp` enabled (native HTTP → no WebView CORS);
* `frontend/android/` — the generated native project, hardened:
  `network_security_config.xml` (cleartext + user CAs), brand launcher icons
  regenerated from the gold "M" (Capacitor ships a teal placeholder), release
  signing wired to a keystore **outside the repo** at
  `C:\MASTERPOS-keys\android\`, date-based `versionCode`;
* `frontend/src/lib/serverOrigin.ts` + `LoginPage` — the runtime server
  picker; the browser path stays byte-for-byte `/api`;
* `frontend/build-android.ps1` — one command: XML guard → `vite build` →
  `cap sync` → gradle;
* **`docs/MOBILE-APP.md`** — prerequisites, build, signing, network config,
  Play submission checklist, and every trap hit along the way.

**Verified on this machine:** `app-debug.apk` (6.7 MB, `com.masterpos.app`,
minSdk 26) and a **signed** `app-release.aab` (3.4 MB, `jarsigner -verify`
clean) both build through the script, and the bundled web assets match
`dist/` exactly.

**Not done:** Play Console account ($25) and Apple Developer ($99/yr) — none
owned yet; store-listing copy, screenshots and a privacy-policy URL; any
device QA; iOS entirely.

- [x] A signed Android build exists and is reproducible by one command
- [ ] Store listing submitted (blocked on the Play Console account)
- [ ] Device QA: cloud origin **and** a local LAN origin both log in
- [ ] iOS build

## Cross-references

- `docs/PRINT-AGENT-PROTOCOL.md` §5, §8 — long-poll lease, mode table
- `docs/SAAS-ROADMAP.md` §4.2 rule 2 — "mode forks live at the edges"
- `AGENTS.md` — deploy, migration and installer rules for every slice
