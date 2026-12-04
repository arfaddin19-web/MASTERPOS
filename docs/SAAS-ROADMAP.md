# MasterPOS SaaS Migration — Roadmap & Spec (draft)

Status: **PLANNING ONLY — nothing in this document is built.** Per the scope
decision in `AGENTS.md` (11/5/2026), cloud-oriented prep is deferred until
explicitly kicked off. This file is the reviewed plan for when that happens.

Target date of survey: 2026-11-07 (all file paths and counts verified against
the repo on that date).

---

## 1. Where we are today

MasterPOS is a **local-server-per-client** product: one Windows machine runs
SQL Server Express + the ASP.NET Core 8 API + the built-in React SPA, and
prints through USB/shared printers on that same machine.

### 1.1 What already leans SaaS

| Asset | Evidence |
|---|---|
| `CompanyId` on business tables | 65 entities inherit `CompanyOwnedEntity` (`backend/src/MasterPOS.Domain/Common/AuditableEntity.cs` — "single-tenant-today, SaaS-ready-tomorrow") |
| JWT already carries tenant claims | `companyId` (+ optional `branchId`) claim minted in `backend/src/MasterPOS.Api/Auth/JwtTokenService.cs` |
| Tenant-aware context exists | `ICurrentUserContext` (`backend/src/MasterPOS.Application/Common/ICurrentUserContext.cs`) reads the `companyId` claim |
| Company-scoped unique indexes | e.g. `(CompanyId, Username)` configured in `backend/src/MasterPOS.Infrastructure/Configurations/*` |
| GUID PKs | `NEWSEQUENTIALID()` — cloud DBs can later be merged without collisions (`database/00_README.md`) |
| Clean layering | Api / Application / Domain / Infrastructure / Migrator / Licensing projects |
| Device identity | `X-Device-Id` → `Masters.DeviceBindings` gate (multi-terminal, already enforced) |

### 1.2 What blocks SaaS (verified gaps)

1. **No tenant enforcement.** Zero `HasQueryFilter` in the whole codebase;
   `MasterPosDbContext` has no tenant field, interceptor, or filter. Scoping
   to `CompanyId` is manual per-query and only done in a few services
   (`DeviceBindingService`, `DiningTableService`…). A cloud deployment means
   *every* query path must be proven company-scoped — today it isn't.
2. **19 entities have neither base class** and 12 of those carry **no
   `CompanyId` anywhere** — notably `PendingPrintJob` (the print queue),
   `KotPrintLog`, `RolePermission`, `JournalEntryLine`, `PurchaseInvoiceLine`,
   `OrderLine`/`OrderPayment` (parent-FK only — fine, but needs a documented
   traversal rule). Child rows reachable only through a parent need an explicit
   "always join through the scoped header" convention or their own column.
3. **Login is single-company by username.** `AuthService` looks users up by
   username alone (explicit comment: *"Single company per install… no
   CompanyId to disambiguate"*). Two tenants having `admin` collide the moment
   they share a DB. Unique index is `(CompanyId, Username)` so the schema
   allows it; the login query doesn't.
4. **No refresh tokens.** 8h access token, 401 → drop session → `/login`.
   Acceptable for a shop tablet, annoying for a SaaS web app.
5. **Print queue is tenant-blind.** `PendingPrintJob` has no `CompanyId`;
   `BackgroundPrintService` and `PrintJobRetentionService` operate on the
   whole table. Worse: a cloud API **cannot reach the shop's USB printer at
   all** — today's ESC/POS dispatch (`RawPrinter.SendRaw`) assumes the printer
   is on the API's own machine.
6. **Licensing is per-machine-fingerprint.** `MachineFingerprint.Compute()`
   hashes Windows MachineGuid + hostname and `license.dat` is re-read per
   request. Hosted multi-tenant infra invalidates this model entirely.
7. **Auth/session UX assumes a LAN box.** `LoginPage.tsx` has a
   server-address picker (`localStorage['masterpos.server']` → full page
   navigation to `hostname:5285`). Token lives in `sessionStorage` (fresh tab
   = logged out) by deliberate design.
8. **Backups are manual local `.bak` files** (`BackupService`, T-SQL
   `BACKUP DATABASE TO DISK`, default `C:\MasterPOS\Backups`). No scheduler
   exists (`BackupLogEntry` has a reserved NULL = "automatic" field).
9. **No offline story.** The POS reads/writes the local SQL Server directly;
   internet loss today only matters for CBMS/IRD e-billing
   (`CbmsService`). Cloud-only SaaS = the shop dies when the line drops.
10. **Ops basics missing for a hosted service:** no CI/CD, no error tracking,
    no staging environment, no rate limiting, self-signed-cert tooling baked
    into the installer.

---

## 2. Target architecture (recommended)

**Hybrid cloud + local print agent** — this is the recommendation to confirm
before Phase 3 starts:

```
[ Cloud ]
  React SPA (static host / CDN)
  ASP.NET Core API  ── shared multi-tenant SQL Server (Azure SQL or VPS MSSQL)
  Background jobs (retention, reports, billing)
        │  HTTPS / WSS (outbound-only from shop)
        ▼
[ Each shop ]
  "MasterPOS Local Agent" — small Windows tray/service:
    • pulls queued print jobs for THIS company, drives USB printers
      (reuses today's RawPrinter + per-printer lanes)
    • optional: local offline cache / store-and-forward
  Browser (PWA) runs the POS against the cloud API
```

Why this shape:
- Reuses the proven print stack (`PrintJobs` queue semantics, ESC/POS lane
  ordering, restart safety) — only the *transport* moves from in-process to
  agent-pulls-over-HTTPS.
- The agent dials **out** (WebSocket/poll), so shops need no inbound ports,
  no VPN, no port-forwarding — same operational profile as today's watchdog.
- A pure-cloud / browser-printing variant is a valid **phase-1 shortcut**
  (browser `fetch` slip text → `window.print()`), but it loses kitchen/KOT
  lanes and buffer printers, which this product actively uses. Keep it as the
  no-install fallback tier.

**DB tenancy model: shared database, shared schema, `CompanyId` + global
query filters.** The schema was built for exactly this. DB-per-tenant is a
later isolation option for enterprise clients (the `CompanyId` column means
that's a data migration, not a schema rewrite — `database/00_README.md`).

---

## 3. Phases

### Phase 0 — Safety net (before touching tenancy)
*Goal: a green baseline so tenant refactors are verifiable.*

- [ ] Get `dotnet test backend/tests/MasterPOS.Tests` green on a clean
      machine (baseline the 13 known WIP failures from `AGENTS.md`, fix or
      quarantine them).
- [ ] Add a CI workflow (build API 0-warnings, `npm run build`, tests vs
      test container).
- [ ] **Dual-mode CI matrix** (per §4.2 rule 4): run the full test suite in
      BOTH `Deployment:Mode = OnPrem` and `Cloud` legs on every change.
      Today there is no mode concept at all, so this starts by adding the
      config key + logging which mode the host booted in (behavior still
      identical until Phase 1).
- [ ] Stand up a **staging environment** that mimics hosting (containerized
      SQL, no LAN assumptions).
- [ ] Write a "tenant audit" test: for every `DbSet` in
      `MasterPosDbContext`, assert the entity type is reachable only through
      a `CompanyId`-scoped path (mechanical — reflection over the model).
  - This turns gap #1.2/#2 into a failing test instead of a security audit.

### Phase 1 — Multi-tenancy enforcement
*Goal: two companies in one database, provably isolated.*

- [x] **Introduce `Deployment:Mode = OnPrem | Cloud`** (default `OnPrem`,
      §4): startup registers the edge strategies — `ITenantResolver`,
      `IPrintDispatcher`, `ILicenseSource` — per mode in `Program.cs`.
      Keep `OnPrem` byte-for-byte behavior-identical to today.
      *Done: `ITenantResolver` (Phase 1) + print-drainer registration gate
      (Phase 1); `ILicenseSource` follows in Phase 5.*
- [x] **Tenant filter:** add `Guid CompanyId` holder to
      `MasterPosDbContext` (populated from `ICurrentUserContext`), apply
      `HasQueryFilter(e => e.CompanyId == _tenant)` via a model-convention
      in `ApplyConfigurationsFromAssembly` / `IEntityTypeConfiguration`.
      - Ignore-filter escape hatch (`IgnoreQueryFilters`) ONLY for
        login/onboarding/license paths — each occurrence must carry a comment
        justifying it.
      *Done: `ITenantProvider` seam + `HttpContextTenantProvider` (null =
      unscoped); exactly 2 `IgnoreQueryFilters` sites, both commented.*
- [x] **Entity sweep:** give a tenant key (or documented parent-traversal
      rule) to the 12 entities with none: `PendingPrintJob`, `KotPrintLog`,
      `RolePermission`, `RoleBillingPolicy`, `JournalEntryLine`,
      `PurchaseInvoiceLine`, `PurchaseReturnLine`, `StockTransferLine`,
      `PayrollRunLine`, `ShiftSegment`, `RoomTypeAmenity`,
      `ProductUnitConversion`. Migration is additive (backfill from parent)
      → safe on existing client DBs.
      *Done: the model said **24**, not 10 — all now keyed; migration
      `20261120193611_AddChildEntityCompanyTenancy` (24 AddColumn + 24
      CreateIndex, 0 FK, trigger-safe backfill).*
- [x] **Query-filter interactions:** decide precedence where soft-delete
      (`IsDeleted`) and tenant filters both apply; sweep services that build
      queries with `AsNoQueryFilter`-style manual composition.
      *Done: filters AND together (no precedence conflict); the manual-
      composition sweep found only the 2 sanctioned login-path escapes.*
- [x] **Login rework** (`Application/Auth/AuthService.cs`):
      - login by `username + company slug/email`, or "username where
        CompanyId == resolved tenant"; resolve tenant from subdomain, host
        header, or an explicit tenant field on the login form (decision in
        §5).
      - keep `(CompanyId, Username)` uniqueness.
      *Done: decision D2 = explicit org-code field (`LoginRequest.Org` +
      `CloudTenantResolver`); SPA renders the field when
      `GET /api/app-info/version` reports `mode: "Cloud"`.*
- [x] **Onboarding flow:** `POST /api/auth/register` (or admin-only
      `POST /api/companies`) → create `Company` + admin `User` + default
      branch + default roles/permissions + payment modes. Today `Company`
      rows are seeded per-install by the Migrator — that seeding must become
      a programmatic signup step for hosted tenants while staying the
      baseline for local installs.
      *Done: `POST /api/onboarding` (Admin-role + Cloud-gated 403), shares
      `CreateCompanyAsync` with the wizard; wizard derives a slug so a fresh
      Cloud DB can always log in.*
- [x] **Background services go tenant-aware:**
      `BackgroundPrintService` and `PrintJobRetentionService` must select
      jobs `GROUP BY CompanyId` (or, post-agent, become cloud-side only and
      dispatch via the agent). Also confirm `AuditTrailInterceptor` stamps
      the right user per request under load.
      *Done: drainer is OnPrem-only (Cloud = enqueue-only until the Phase 3
      agent); retention runs both modes as a deliberate global sweep;
      interceptor confirmed by `AuditTrailAttributionTests` (two principals,
      overlapping requests).*
- [x] **Background-tenant rule for everything else:** any future
      `BackgroundService` must loop per active company — document this in
      `backend/README.md`.
      *Done: `backend/README.md` §"Background services and tenancy".*
- [x] **Migration strategy:** the committed chain can't build from zero (see
      `AGENTS.md` §Migrations); the Migrator baseline path already handles
      fresh DBs. Hosting provisioning = baseline + onboarding, never replay
      the chain. Add the additive `CompanyId` columns via a normal migration
      applied by the Migrator's incremental path on existing installs.
      *Done: additive migrations applied via the incremental path; fresh
      DBs baseline via Migrator/`EnsureSchemaAsync`.*

### Phase 2 — Hosting & infrastructure
*Goal: a URL, real TLS, and nobody's data lost.*

- [x] Pick hosting (decision §5): Azure (App Service + Azure SQL) *or* a
      Windows/Linux VPS with MSSQL. Note Windows-only deps: raw printing
      (`RawPrinter` P/Invoke) and the installer world stay shop-side, so the
      *cloud API* must be verified print-free and OS-agnostic — that's the
      whole point of the agent.
      *Decided: **Linux VPS + MSSQL** (D1, user decision). Print-free
      verified: every Win32 path now sits behind the mode-forked
      `IPrintDispatcher` (`LocalPrintDispatcher` = OnPrem byte-for-byte /
      `CloudEnqueueDispatcher` = no Win32 at all) plus the Phase 1
      drainer gate — a Cloud process never touches winspool, proven
      OS-agnostically by `PrintControllerModeTests` (a Cloud enqueue of a
      printer name that exists nowhere returns 200 on any OS; resolving
      would 400 on Windows and 500 on Linux).*
- [x] Domain + Let's Encrypt/managed TLS; retire self-signed
      `masterpos-lan.pfx` tooling on the cloud path (keep it for
      on-prem installs).
      *DONE (11/24/2026): the **pfx retirement on the cloud path** ships via
      `appsettings.Cloud.json` (empty `HttpsUrl`/`CertPath`/`CertPassword` —
      TLS terminates at the reverse proxy; the pfx tooling stays untouched
      for on-prem), and the **certificate half is now live**: nginx on the
      VPS fronts the API, `certbot --nginx` issued a real Let's Encrypt
      cert for `163.47.151.148.sslip.io` with auto-renewal installed, and
      HTTP 301s to HTTPS (verified externally: health 200 over TLS,
      `ssl_verify=0`, redirect chain green). Runbook:
      `docs/CLOUD-RUNBOOK.md`.*
- [x] Config split: cloud `appsettings` has no `Server:CertPassword`, no LAN
      CORS allowlist; secrets in a secret store, not the committed template.
      *Done (11/23/2026): committed `appsettings.Cloud.json`, activated by
      `ASPNETCORE_ENVIRONMENT=Cloud` (one env var, standard
      `appsettings.{Environment}.json` mechanism). Cert/CORS empty by design
      (TLS terminates at the proxy; same-origin SPA needs no policy);
      `ConnectionStrings:Default` + `Jwt:SigningKey` ship BLANK so a cloud
      install cannot boot with a committed credential — `Program.cs` now
      treats blank/whitespace as missing and fails at boot with a message
      naming the secret store (previously `??` let `""` through → cryptic
      failure at first query / first login). Pinned by
      `CloudConfigTemplateTests` (template contents + the blank-key
      boot refusal). `backend/README.md` §"Cloud configuration" documents
      the activation path.*
- [ ] **Backups:** enable automated DB backups (managed SQL PITR, or
      scheduled `BACKUP TO URL`); keep `BackupService` manual button for
      on-prem. Upload `.bak` to object storage; keep `BackupLogEntry`.
- [ ] Observability: structured logs (Seq/App Insights), error tracking,
      uptime probe on `/api/health` (add one if missing), alert on
      queue depth / failed print dispatch.
      *Progress (11/23/2026): `/api/health` ADDED — anonymous and
      license-gate-exempt (so "locked" and "down" stay separately
      alertable), backed by a real DB round-trip, 503 when SQL is
      unreachable, mode + version in the body; pinned by
      `HealthEndpointTests` including the unreachable-database case.
      Version comes from the shared `ApiVersion.Current()` also used by
      `/api/app-info/version`, so the two can never disagree (the
      "orphan API" detection hook). Still open: structured logs, error
      tracking, queue-depth / failed-dispatch alerting — each needs the
      VPS plus a log/alert sink.*
- [ ] CI/CD: test → build → deploy (blue/green or rolling; **never** the
      manual `C:\apibuild17` robocopy flow on cloud — that flow remains
      valid only for the legacy on-prem path).
      *Progress (11/23/2026): the **test** half is real — the 2x mode matrix
      runs the whole suite in BOTH modes (the fixture inherits
      `DEPLOYMENT__MODE`; mode-pinned tests boot their own host), both legs
      verified green locally with the same 13-failure baseline, and the
      classifier enforces that baseline per leg. The **build** half
      (`-warnaserror` + vite) dates from Phase 0. Still open: the deploy
      pipeline itself (blue/green or rolling onto the VPS) — needs the
      server; the `C:\apibuild17` robocopy flow stays on-prem-only.
      *Deploy half DONE (11/24/2026): `deploy\deploy-cloud.ps1` — frontend
      + linux-x64 publish (apostrophe-free staging! MSB3094 trap in
      AGENTS.md) → strip local secrets → tar/scp → `app`/`app.prev` swap →
      systemd restart → `/api/health` poll; ran **twice back-to-back,
      DEPLOY_OK both times** against the real VPS. Plus the ops around it:
      nginx+TLS (certbot, auto-renew), watchdog cron (every 2 min,
      3-strike health → restart), nightly DB backup + 7-day retention — all
      exercised live. Full runbook: `docs/CLOUD-RUNBOOK.md`. Still open:
      true blue/green (zero-downtime) instead of stop-swap, and off-box
      backup upload (needs an S3 endpoint).*
- [x] Load-test one realistic tenant (a busy café's order rate) to size the
      shared pool; review SQL `max pool size`, per-tenant rate limits.
      *Done (11/24/2026) against the LIVE VPS over public TLS:
      `Temp\opencode\load-cloud.js` — 20 workers × 30 s mixed (health/SPA/
      app-info/login) = **4,339 requests, 141.7 rps, ZERO errors, all 200**;
      GET p50 29 ms, login p50 651 ms (password-hash CPU on 2 cores — a busy
      café's real order rate is ~1–2/s, i.e. ~100× headroom). Post-test VPS:
      2.2 GB RAM available, MSSQL at 813 MB (inside its 2048 MB cap), both
      services active. SQL default `max pool size` (100) needs no change at
      this concurrency (≈7 in-flight connections); per-tenant RATE LIMITS
      remain Phase 6's `AddRateLimiting` checklist item.*

### Phase 3 — Local print agent (the hard fork)
*Goal: the shop's printers work while the brain lives in the cloud.*

- [x] Spec the agent protocol (separate doc before coding):
      **DONE (11/23/2026) → `docs/PRINT-AGENT-PROTOCOL.md`.** It answers D3
      (agent **long-poll**, not WebSocket — §5), defines the identity model
      (one-time enrollment code → device-scoped JWT reusing
      `DeviceBindings` + `X-Device-Id`, `typ=agent` guard isolating it from
      user endpoints), the lease semantics (`Pending → Leased(agentId, +120s)
      → Success/Failed` via one atomic `UPDLOCK, READPAST` statement so two
      agents can never double-print), resumability (crash matrix §6.4 —
      today's crash-recovery survives the WAN hop, plus an agent-side
      dedup file), the `PrintJobs:Mode = LocalQueue | CloudRelay` fork, the
      printer-vs-screen output split (§3), and the 5-slice implementation
      plan (3a–3e) with its test plan.
      Original checklist retained below:
      - agent authenticates per device: reuse `DeviceGate`/`DeviceBindings`
        + `X-Device-Id`; issue the agent its own credential (device token)
        scoped to (CompanyId, BranchId).
      - transport: outbound WebSocket (`/api/print/stream`, long-poll
        fallback) with job lease semantics — `Pending` → `Leased(agentId)` →
        `Success/Failed`, so two agents on one printer can't double-print.
      - resumability: after agent restart or network blip, re-lease in-flight
        jobs (today's crash-recovery behavior must survive the WAN hop —
        see `Temp\opencode\print-persist.ps1` harness, 5/5 PASS).
- [x] Add `CompanyId` to `PendingPrintJob` (Phase 1 item doubles as this).
      *Done in Phase 1 (11/20/2026): stamped in `PrintJobService.EnqueueAsync`
      from the caller's claim, migration `20261120135225_AddPrintJobCompanyId`,
      `TenantAuditTests.KnownUnscopedRoots` now empty — see AGENTS.md.*
- [x] New project `backend/src/MasterPOS.PrintAgent` (Windows tray app /
      `sc.exe` service):
      - reuses `RawPrinter.SendRaw`, the per-printer `SemaphoreSlim` lane
        design, buzzer/feed/cut config from `PrintFormatSetting`.
        *Project DONE (slice 3c, 11/23/2026) — tray app at logon, NOT an
        `sc.exe` service (a service can't show the enrollment wizard —
        protocol §10.1). Split into `MasterPOS.PrintAgent.Core` (net8.0,
        tested on both CI legs) + the WinForms shell. Reuse is via the
        shared `MasterPOS.Printing` (3b): `RawPrinter.SendRaw`, `EsccPos`,
        `Buzzer.Resolve` — and the buzzer/feed keys mirror the API's
        `PrintJobs:*` config (the roadmap's "from PrintFormatSetting" is
        layout-only: it is applied by the frontend before enqueue).
        `PrintAgentCoreTests` + `PrintAgentWireTests` green; both legs
        13/204/217 classifier exit 0.*
      - installer: extend `installer/MasterPOS.iss` + `provision.ps1`
        (agent token provisioning at install; ASCII+BOM gotchas apply).
        *DONE (slice 3d, 11/24/2026) — see AGENTS.md: staged publish,
        unchecked task → optional URL/code page, provision writes config at
        the tray's `%ProgramData%` default + best-effort code exchange +
        logon task, uninstall cleanup; ISCC compiles, PS 5.1 ParseFile 0.*
      - no inbound firewall rules required (outbound WSS only).
        *Met by design: the agent only dials out (long-poll per D3), so
        there is no listener to open a rule for.*
- [x] Cloud API keeps enqueuing `PrintJobs` as today; the in-process
      `BackgroundPrintService` stays as the **on-prem mode** behind a config
      switch (`PrintJobs:Mode = LocalQueue | CloudRelay`), so local installs
      are untouched by this work.
      *Done (slice 3a, 11/23/2026): `PrintJobs:Mode` resolved ONCE in
      `Program.cs` into a `PrintQueueMode` singleton — `Deployment:Mode=Cloud`
      hard-overrides to CloudRelay (a cloud process must never winspool),
      OnPrem defaults to LocalQueue (today's behaviour byte-for-byte) and may
      opt into CloudRelay for a print-server-on-another-box deployment. The
      drainer registers iff LocalQueue; a one-shot `PrintQueueRecoveryService`
      registers iff CloudRelay (boot reset for mode-switch orphans); the
      agent lease endpoint answers **409** on LocalQueue so an agent can never
      race the local drainer — both gates read the SAME singleton, so they
      cannot drift. `appsettings.Cloud.json` sets CloudRelay explicitly.
      Pinned by `PrintAgentTests` (409 + DI on LocalQueue, lease + no-drainer
      on CloudRelay, `PrintQueueMode.Resolve` rules).
- [x] Kitchen/KOT displays & customer-facing screens: confirm which outputs
      are printer-bound vs screen-bound; screen-bound ones stay cloud-side.
      *Confirmed against the code (protocol §3): everything through
      `POST /api/print` (receipts incl. the A4 96-col layout, KOTs by
      station, tokens, credit notes) is printer-bound → queue → agent;
      `KitchenDisplayPage`, reports print-to-PDF and office vouchers
      (`window.print()` + `@page` CSS) are screen/browser-bound → stay
      cloud-side, the agent never sees them.*
- [x] End-to-end QA matrix: order → queue → agent lease → physical paper,
      including offline-agent, restart-mid-job, and two-agents-one-printer.
      *Automated core DONE (11/24/2026, 16/16 PASS) by the live harness
      `Temp\opencode\agent-qa.ps1` — runs OUTSIDE TestServer: fresh DB →
      migrator baseline → Cloud-mode API on 127.0.0.1:5299 (PID-tracked,
      never the live 5285) → setup wizard → org-code login → mint code →
      real enrollment → the STAGED tray agent (`--config`) → enqueue →
      lease → **real `Xprinter XP-80`** → Success. Covers: full loop,
      offline-agent (Pending survives an agent kill, prints on restart),
      two agents on one printer (QA3 → exactly one Success), revocation
      from Settings, and the live status endpoint (Online flag).
      Human observation remaining: confirm the XP-80 holds exactly one
      slip each of QA1/QA2/QA3 (the spooler's Success per row is asserted
      automatically; duplicate PAPER is the one thing a script cannot
      count), and a true mid-print kill (its no-double-print guarantee is
      covered by `PrintAgentCoreTests`' dedup tests + the lease
      atomicity tests). Harness gotchas pinned in AGENTS.md (PS 5.1
      `$env:X = ''` never materializes; a direct `dotnet publish` leaks
      `appsettings.Local.json` into stage — always publish via
      `publish.ps1`).*

### Phase 4 — Offline story
*Goal: a dropped internet line doesn't stop the sale.* (Can ship AFTER
first paying cloud tenants if they accept the risk — decision §5.)

- [ ] Tier 1 (cheap, do first): PWA already exists (needs HTTPS — done in
      Phase 2); add an offline *read* cache of master data (products, prices,
      tables) + a "reconnecting" UI state.
- [ ] Tier 2 (real): local write queue (IndexedDB outbox) with
      store-and-forward sync + conflict rules (last-write-wins for master
      data; server-wins for stock/payments; never replay an order twice —
      idempotency keys on `POST /api/orders`).
- [ ] This is the "offline-first sync" item deferred in `AGENTS.md` — it is
      its own project, not an afterthought. Do NOT start it inside Phase 1-3.

### Phase 5 — Billing & licensing retirement
- [ ] Replace per-machine `license.dat` on the cloud path with subscription
      state on `Company` (plan, period, status). Stripe (or similar):
      checkout webhook → update `Company` → `LicenseService`-equivalent gate
      reads subscription instead of fingerprint **for cloud tenants**.
- [ ] Keep the existing RSA `license.dat` machinery **only** for on-prem
      installs (it works there and clients already have workflows for it) —
      but stop calling it from the cloud code path; the 402 gate maps to
      "subscription past due" in SaaS mode.
- [ ] Trials: signup grants N-day trial with feature flags
      (`RoleBillingPolicy` / billing policy already flows through login —
      reuse it).
- [ ] `GET /api/license` currently anonymous + fingerprint-revealing: on
      cloud, must not leak machine hashes; keep it on-prem only or return
      subscription status instead.

### Phase 6 — Hardening & launch checklist
- [ ] Tenant-isolation pen-test: negative tests per role — user A cannot
      read/write/subscribe-to/export company B (orders, products, users,
      reports, backups, print jobs, audit logs, file downloads).
- [ ] Rate limiting (`AddRateLimiting`) on auth + expensive reports;
      per-tenant quotas on heavy endpoints.
      *Auth half DONE (11/24/2026, pulled forward by the live cloud
      exposure): the `auth` policy limits **login + agent-enroll** to
      30 req / 15 s, partitioned by the LAST `X-Forwarded-For` entry (what
      our nginx appended — unforgeable through the proxy; header-less
      callers unlimited, which is what keeps the test suite and direct LAN
      traffic unaffected). Pinned by `AuthRateLimitTests` (limit fires,
      XFF-prepending can't dodge it, header-less never limited) and
      **verified live on the VPS**: 30×401 then 5×429, clean 200 after the
      window. Still open: limits on expensive REPORTS + per-tenant quotas.*
- [ ] Refresh tokens + session UX: decide token lifetime policy; consider
      localStorage/session refresh for SaaS while keeping session-scoped
      behavior for on-prem (two auth modes, one code path, config-switched).
- [ ] Remove/neutralize the server-address picker for the SaaS build
      (it should be a no-op when the app is served from its own origin).
- [ ] GDPR-ish basics: data export, account deletion, per-tenant audit of
      admin actions (audit log tables already exist).
- [ ] Runbook: tenant offboarding (export + purge), schema-migration
      rollout (Migrator incremental path), rollback, and the "orphan API"
      class of incident from `AGENTS.md` (stale SPA version behind a proxy —
      cache-bust HTML correctly on cloud).

---

## 4. Dual-mode deployment design (SaaS **and** local server, one product)

**Confirmed requirement: MasterPOS ships BOTH ways from ONE codebase** —
cloud multi-tenant SaaS for new clients, and the existing local-server
install (SQL Express + API + SPA on the client's box) for clients who want
on-prem. Not two forks: one binary set, one schema, one migration chain,
switched by configuration.

There is **no mode switch in the codebase today** (verified 2026-11-07: no
`Deployment`/`Mode` key in `appsettings.json`, no mode check anywhere in
`backend/src`) — Phase 1 introduces it as `Deployment:Mode = OnPrem | Cloud`
(default `OnPrem`, so existing installs and the installer are unaffected by
upgrade).

### 4.1 Mode matrix — what differs, what is shared

| Concern | `OnPrem` mode (today's behavior, unchanged) | `Cloud` mode |
|---|---|---|
| Tenancy | Exactly **one** `Company` row (seeded by Migrator as now); the tenant query filter stays **ACTIVE** but always resolves to that single id — so the same code runs, nothing special | N companies; filter resolves from the authenticated user's `companyId` claim |
| Login | Username-only, exactly as today (`AuthService` single-company path) | Username + tenant resolution (D2: subdomain / login field) |
| Print | In-process `BackgroundPrintService` → USB printers (today's proven lane design) | Enqueue only → local **print agent** pulls over agent long-poll (D3 decided — see `PRINT-AGENT-PROTOCOL.md`) |
| Licensing | `license.dat` + machine fingerprint (untouched — clients have this workflow) | Subscription state on `Company` (Phase 5); `LicenseService` gate reads mode-selected source |
| Backups | Manual "Run Backup Now" → local `.bak` (today) | Automated PITR / object-storage backups |
| Server picker in SPA | `masterpos.server` picker works (LAN addresses) | No-op: app served from its own origin |
| Certs / ports | Self-signed pfx, 5285/443, watchdog, installer (all kept) | Managed TLS, standard hosting |
| Session UX | Session-scoped token (today's deliberate design) | Per D6 (refresh tokens, etc.) |

### 4.2 Rules that keep this from becoming two products

1. **One schema, one migration chain.** The tenancy columns added in
   Phase 1 are additive + backfilled, so on-prem DBs take the same
   incremental `MigrateAsync()` path. Never a Cloud-only table variant.
2. **Mode forks live at the EDGES only** — auth resolution, print dispatch,
   license gate, backup trigger. Domain, Application services, controllers
   and the React build are mode-blind; where behavior differs, inject a
   strategy (`IPrintDispatcher`, `ILicenseSource`, `ITenantResolver`) whose
   implementation is chosen by `Deployment:Mode` at startup in `Program.cs`.
3. **`OnPrem` is the default everywhere** — config, feature flags, and
   fallbacks assume local-server unless the cloud config says otherwise.
   Upgrading an existing client's installer must be a no-op behaviorally.
4. **Dual CI matrix (Phase 0 addition):** the test suite runs in BOTH modes
   on every change. The on-prem leg is the regression net AGENTS.md already
   demands (installer QA, watchdog, print lanes); the cloud leg exercises
   two-company isolation. A change that's green in only one mode blocks.
5. **No cloud-only features leak into on-prem screens** — trials, billing
   prompts, tenant pickers are gated by mode (the SPA gets mode from the
   login response so it can hide them).

### 4.3 Why this is the cheap path

- The schema was deliberately built for it (`database/00_README.md`:
  `CompanyId` on every table + `NEWSEQUENTIALID()` GUIDs so a local install
  can later be *lifted into* a shared DB without collisions) — which also
  means **"SaaS trial customer buys local install" / "local client moves to
  cloud" is a data migration, not a re-implementation.**
- On-prem keeps paying the bills during the migration: the installer,
  watchdog, licensing and print stack are untouched revenue paths.
- The risk concentrates in Phase 1 (tenancy) where the dual CI matrix from
  Phase 0 catches regressions on both sides.

### 4.4 What explicitly does NOT change

- The on-prem installer product (Inno Setup, watchdog, LAN 5285/443,
  SQL Express) keeps working exactly as-is — SaaS is a **mode**, not a
  rewrite. Every phase must leave the local-server-per-client path green.
- `print` semantics: queue rows in SQL, ordered lanes per printer,
  restart-safe delivery (only the dispatcher location changes in Cloud mode,
  Phase 3).
- Device binding, roles/permissions, audit trail, master-data hard-delete
  guard — all carry over; they already take `CompanyId` or `ICurrentUserContext`.

### 4.5 Mobile app login flow — "which company am I?"

**There is no native app today** — the mobile surface is the installed PWA
(`manifest.webmanifest` + SW, Android install prompt over HTTPS). A future
native app would use the identical flow described below.

**The question is answered exactly ONCE, at login.** After that the app never
needs to know: the JWT already carries a `companyId` claim
(`JwtTokenService.cs`) and the login response returns it, so every later API
request is scoped server-side via `ICurrentUserContext` — the same mechanism
that will drive the §4.1 tenant filter.

**Resolution mechanism (Cloud mode): org-code field on the login form.**

1. First launch: staff types their shop's **org code** (company slug, e.g.
   `acme-cafe`) + username + password →
   `POST /api/auth/login { org, username, password }`.
2. Server resolves `Company` by slug → runs the lookup **scoped**:
   `WHERE CompanyId == resolved && Username == x && !IsDeleted`.
3. On success the JWT is minted with that `companyId`; the app stores the org
   code alongside the session (the direct analogue of today's
   `localStorage['masterpos.server']` server picker — same UX pattern staff
   already know, entered once per device).
4. **Pre-fill shortcuts** (nice-to-haves, all non-secret):
   - QR sticker at the counter / deep link `masterpos://login?org=...`
     pre-fills the code;
   - a previously registered `X-Device-Id` may *hint* the org (the
     `DeviceBindings` row knows its company) — but per AGENTS.md the device
     id is **NOT a credential**: it may pre-fill, never authenticate.
5. OnPrem mode: the org field is hidden entirely (mode comes through the
   login/config response); behavior identical to today.

**Why not the alternatives:** subdomain resolution (`acme.masterpos.com`)
works for the web PWA but a mobile app has no subdomain — so org-code (or
email) is required for mobile regardless; email-as-global-login is the other
viable option (globally unique email = no ambiguity, standard SaaS UX) but
on-prem clients frequently have no email addresses, so it can only be the
Cloud-mode variant — not worth forking login that hard.

### 4.6 "Two companies, same username AND same password" — safe by design

- **The schema expects it.** The unique index is `(CompanyId, Username)`
  (`AuthConfigurations.cs:95`) — `admin` existing in N companies is the
  *intended* cloud behavior, not a conflict.
- **No password leak between tenants.** `IPasswordHasher` (PBKDF2,
  per-user salt) means identical plaintexts produce unrelated hashes; a
  match in Company A reveals nothing about Company B.
- **The thing that DOES break is today's lookup:** `AuthService.LoginAsync`
  does `SingleOrDefaultAsync(u => u.Username == request.Username)` with the
  comment *"Single company per install… no CompanyId to disambiguate"*
  (`AuthService.cs:24-29`). The moment two tenants share a username, that
  query either throws (SingleOrDefault on 2 rows) or — worse, if someone
  "fixes" it with `.FirstOrDefault()` — silently logs you into the wrong
  company. Phase 1 replaces it with the scoped query above; in OnPrem mode
  the resolver returns the single company first, so the same code path works
  for both modes.
- **Enumeration discipline (keep what's already there):** the generic
  "Invalid username or password." response (`AuthService.cs:31-35`) stays;
  the org-slug lookup must be equally vague + rate-limited (never
  "company not found" vs "bad password" — that's how attackers map your
  tenant list).
- **Never** do a global username search then password-check across all
  matches / "which of these companies?" picker — it leaks tenant existence
  and can't be defended in review.
- **Non-goal initially:** one human in multiple companies. `User` is
  `CompanyOwnedEntity` (one company per user row); an owner with two shops
  gets two accounts until a multi-membership model is ever justified.

## 5. Open decisions (must be answered before their phase)


| # | Decision | Needed by | Options |
|---|---|---|---|
| D1 | Hosting platform | Phase 2 | ~~Azure (SQL+App Service) vs Windows VPS + MSSQL vs Linux + SQL container~~ → **decided: Linux VPS + MSSQL (user decision, 11/2026)**; the Windows-only deps stay shop-side, and the cloud API is verified print-free/OS-agnostic (every Win32 path sits behind the mode-forked `IPrintDispatcher`) |
| D2 | Tenant resolution | Phase 1 | ~~Subdomain vs login field vs email-domain~~ → **org-code field on login (mobile requires it; see §4.5)**; subdomain optional web convenience on top, email-as-login only if a global identity is wanted. **Both halves now built:** the org field (Phase 1) AND **branded-host resolution (11/24/2026)** — Cloud logins resolve the tenant from the request's Host label first (`kathmanducafe.mpossoftware.com` → slug), so a client's staff type only username+password and can never land in another business (the lookup stays scoped to the HOST's company; unknown/apex/`www`/bare-IP hosts fall back to the org field unchanged). Pinned by `HostLoginTests` (5) + `LoginOrgCodeTests`/`OnPremLoginTests` regressions; OnPrem ignores hosts entirely. |
| D3 | Print transport | Phase 3 | ~~WebSocket push + lease vs agent long-poll~~ → **decided: agent long-poll** (`POST /api/print/agent/jobs` with a server-side hold ≤30 s); lease/ack protocol is transport-neutral so a WSS "poll now" hint can be added later without change. Rationale + full protocol: `docs/PRINT-AGENT-PROTOCOL.md` §5 |
| D4 | Offline depth | Phase 4 | Ship cloud-only first (accept downtime) vs build outbox sync before launch |
| D5 | Billing model | Phase 5 | Stripe subscriptions vs reseller/invoice-based (Nepal market reality?) |
| D6 | Token UX | Phase 6 | Keep session-scoped (current, secure, tab-scoped) vs persistent SaaS session with refresh |
| D7 | Scope of dual-mode | Phase 0 | Confirm BOTH modes ship from day one (per §4) vs SaaS-first with on-parity catch-up — affects the CI matrix size and Phase 3 sequencing |

## 6. Rough sequencing

```
Phase 0  safety net           ──┐  small, do first
Phase 1  tenancy              ──┤  largest backend refactor; unblocks everything
Phase 2  hosting              ──┘  can overlap late Phase 1
Phase 3  print agent          ──┐  independent track once Phase 1 gives
                                │  PendingPrintJob a CompanyId
Phase 4  offline              ──┤  after first cloud tenants (per D4)
Phase 5  billing              ──┤  before public launch
Phase 6  hardening            ──┘  gate for launch
```

Phases 3 and 4 are the two items `AGENTS.md` calls out as deferred; this
document is the "explicitly asked" artifact, but kicking off *build* work on
them still needs a go signal.
