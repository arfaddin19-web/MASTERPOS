# MasterPOS Print Agent Protocol (SAAS-ROADMAP Phase 3)

**Status:** spec (decides D3) — coding starts with slice 3a, per the roadmap
rule "spec the separate doc before coding".
**Audience:** whoever implements Phase 3 (backend lease protocol, the
`MasterPOS.PrintAgent` Windows app, installer provisioning, QA).

Goal: *the shop's printers work while the brain lives in the cloud.* Today
the API drains `PrintJobs` in-process (`BackgroundPrintService`, winspool
P/Invoke) — correct only when the API runs on the machine that owns the
printers. Phase 3 adds an agent that runs shop-side and PULLS jobs from the
cloud API over an outbound connection. OnPrem keeps today's in-process
drainer untouched; the cloud path becomes enqueue-only + agent.

---

## 1. Scope

**In scope**

- Agent identity: enrollment code → device-scoped agent credential, reusing
  `Masters.DeviceBindings` + the `X-Device-Id` header convention.
- Job transport: agent long-poll with exclusive **lease** semantics
  (`Pending → Leased(agentId) → Success/Failed`) — answers **D3**.
- Resumability: every crash/blip combination must not lose a slip and must
  not silently double-print (at-least-once with an agent-side dedup guard).
- Config switch `PrintJobs:Mode = LocalQueue | CloudRelay` so local installs
  are byte-for-byte untouched.
- New project `backend/src/MasterPOS.PrintAgent` (Windows tray app).
- Installer/provisioning hooks (`MasterPOS.iss`, `provision.ps1`).

**Out of scope (explicit)**

- Offline sale capture (Phase 4).
- Billing/subscription gating of the agent (Phase 5 keeps `license.dat`).
- WebSocket push (see §5 — decided against for v1; the protocol leaves an
  upgrade path).
- Kitchen/customer **screens** — see §3, they stay cloud-side.

---

## 2. Components

| Component | Runs where | Role |
|---|---|---|
| Cloud API (`MasterPOS.Api`) | VPS (Linux) / on-prem box | Enqueues slips (`POST /api/print`), serves the agent endpoints, holds the lease state in SQL |
| `BackgroundPrintService` | on-prem API process only | Unchanged local drainer, active iff effective mode = `LocalQueue` |
| `MasterPOS.PrintAgent` | shop Windows machine | Long-polls for jobs, prints via `RawPrinter`, acks outcomes |
| `Printers` master (`Utility.Printer`) | DB (Settings → Printers) | Source of the Windows printer name (`ConnectionInfo`) the frontend enqueues, and of the printer's `BranchId` |
| `DeviceBindings` | DB (Settings → Terminals) | The agent's identity row: one per agent instance, revocable through the existing UI flow |

---

## 3. Output classification (roadmap: printer-bound vs screen-bound)

Verified against the code, not assumed:

**Printer-bound → goes through `POST /api/print` → queue → agent (or the
OnPrem drainer):**

- Receipts (thermal 44-col **and** the A4 96-col receipt layout — both are
  raw text to a Windows printer), KOTs (bar/kitchen stations), canteen
  tokens, credit-note slips — every `sendPrintJob(...)` call site in
  `frontend/src/lib/print{Kot,Token,CreditNote}.ts`.

**Screen/browser-bound → stays cloud-side, agent never sees it:**

- `KitchenDisplayPage` (live order board — reads the API, no printer).
- Reports print-to-PDF and office vouchers (purchase/payment/shift/opening
  stock) — `window.print()` with `@page A4` CSS in the browser; the browser's
  own print dialog decides the target.
- Appointments/report "Print" buttons (same `window.print()` pattern).

So Phase 3 changes nothing for screens: the agent only ever handles rows in
`PrintJobs`.

---

## 4. Identity & enrollment

### 4.1 What the agent is

An agent instance = one row in **`Masters.DeviceBindings`** (reused per the
roadmap: visible in Settings → Terminals, revocable with the existing
release flow), created at enrollment:

- `DeviceId` — a UUID the agent mints once per instance and stores in its
  config file (same convention as the browser's `lib/device.ts`).
- `BranchId` / `CompanyId` — taken from the **enrollment code** (§4.2).
- `TerminalName` — `Agent: {name}` (max 50 chars). The prefix keeps it
  recognizable in the terminals list; the agent never bills, so the POS
  terminal-lock (`EnforceAsync`) never interacts with this row.

Unique index `(CompanyId, DeviceId) WHERE IsDeleted = 0` already exists —
re-enrollment upserts the live row; a released (soft-deleted) row frees the
device to enroll again. The same physical machine may host agents for two
companies (two instances = two config dirs = two `DeviceId`s or the same id
under two companies — both are fine because lookups are always
`(CompanyId, DeviceId)`).

Two nullable columns are added to `DeviceBindings` for remote support
(§11): `LastSeenUtc`, `AgentVersion` — stamped by the agent's poll.

### 4.2 Enrollment code (the bootstrap credential)

There is no user login for the agent. An **Admin** creates a one-time code:

```
POST /api/print/agent/enroll-codes     (normal user JWT, [Authorize(Roles="Admin")])
{ "name": "Counter PC", "branchId": "<guid>|null" }
→ { "code": "K3QF7-9XMD2-BR8TW-4HNP6", "expiresAtUtc": "…+24h" }   // plaintext shown ONCE
```

- Stored as **SHA-256 hash** in the new table `Print.PrintAgentEnrollments`
  (`Id, CompanyId, BranchId, Name, CodeHash, CreatedAtUtc, ExpiresAtUtc,
  ConsumedAtUtc`). Random 20-char Crockford-base32 code (≈100 bits) — a
  plain SHA-256 is fine, no KDF needed.
- Single-use (`ConsumedAtUtc`), 24 h expiry, `branchId = null` resolves at
  enrollment time to the company's only branch, or 400 if the company has
  more than one (no guessing).
- The code carries company+branch: the exchange below needs no other
  ambient context.

**Exchange (anonymous — the code IS the credential):**

```
POST /api/print/agent/enroll
{ "code": "…", "deviceId": "<uuid>", "name": "Counter PC", "version": "1.0.0" }
→ 200 { "token": "<jwt>", "expiresAtUtc", "agentId", "companyId", "branchId" }
→ 401 unknown / consumed / expired code        (same shape for all three — no oracle)
→ 400 malformed body
```

The response upserts the `DeviceBindings` row and mints the **agent JWT**
(`ITokenService.CreateAgentToken`, new method next to `CreateAccessToken`):

| Claim | Value |
|---|---|
| `sub` | `DeviceBinding.Id` (the agentId; stable across re-enrollment of a live row) |
| `companyId`, `branchId` | from the enrollment code |
| `deviceId` | must equal the `X-Device-Id` header on every later call |
| `ClaimTypes.Role` | `Agent` |
| **`typ`** | **`agent`** — the discriminator (§4.3) |
| `exp` | +365 days — safe to be long-lived because revocation is server-side (§4.4) |

No permission-matrix claims: the agent never passes through `/auth/login`.

### 4.3 Agent tokens are useless on normal endpoints

An agent token is a valid signature over the same key, so `[Authorize]`
alone would accept it on every user endpoint. Two independent guards:

1. **Global MVC filter** (`AgentTokenGuardFilter`, registered for all
   controllers): any request whose principal carries `typ=agent` gets
   **403** unless the endpoint class carries `[AllowAgentToken]` — which
   only `PrintAgentController` does. One registration covers every present
   and future controller; no per-endpoint discipline required.
2. Agent endpoints additionally demand `role=Agent` (`[Authorize(Roles =
   "Agent")]`) — a user token (role Admin/Cashier/…) is rejected there.

### 4.4 Per-request binding check (revocation)

Every agent request (`jobs`, `ack`) resolves its scope from **token claims**
and then loads the `DeviceBindings` row by `(companyId, deviceId)`:

- row missing or `IsDeleted` (released from Settings → Terminals) → **401**
  `{"message":"Agent is revoked."}` → the tray shows "contact your admin".
- header `X-Device-Id` must equal the token's `deviceId` claim → otherwise
  401 (token/device split).

Because revocation is checked per request, the 365-day token needs no
revocation list. The check rides along with the lease query's scope (one
extra indexed lookup per poll, ~1 per 20 s).

---

## 5. Transport — D3 decided: **agent long-poll** (no WebSocket)

**Decision (D3):** the agent PULLS with a long-poll
`POST /api/print/agent/jobs`. WebSocket push is rejected for v1.

Rationale:

1. **Latency budget.** Receipts/KOTs tolerate ~1–2 s; a poll with a
   server-side hold of up to `waitSeconds` (default 20, clamped ≤30) returns
   the moment a job exists — indistinguishable from push at the counter.
2. **No proxy edge cases.** Plain POST needs no `Upgrade` headers, no
   `proxy_read_timeout` tuning, no half-open-connection detection on the
   VPS's nginx/caddy — the roadmap's "outbound only" requirement is met
   either way, but long-poll survives every default proxy config.
3. **Auth per request.** The token is presented on every poll, so expiry and
   revocation are checked continuously — WS authenticates only at handshake.
4. **Resumability falls out for free.** A dropped connection = an empty/
   errored response = "poll again". There is no connection state to
   rebuild; leases live in SQL either way (§6).
5. **Matches the codebase idiom** — the on-prem drainer already polls
   (`FetchBatchAsync`, 300 ms empty-poll).
6. The roadmap's own note: *"poll is simpler, ≤2s latency fine for
   receipts?"* — yes.

**Upgrade path (v2, not built now):** add `/api/print/stream` WSS that
merely says "poll now" — the lease/ack protocol below is transport-neutral
and does not change.

**Poll mechanics**

- Idle cost: 1 request / `waitSeconds` per agent (≈4.3 k/day) — trivial.
- Server loop: try lease → 0 rows and `waitSeconds` remain → `Task.Delay`
  in ~1 s chunks, re-trying, until: rows found / wait exhausted /
  client-disconnected (`HttpContext.RequestAborted`). Returns
  `{"jobs":[…]}` (possibly empty).
- If a proxy cuts the hold short, the agent just re-polls immediately —
  behaviourally identical, no special handling.
- The poll request **is** the heartbeat: it carries `printers` (§7) and
  `version`, and stamps `DeviceBindings.LastSeenUtc`/`AgentVersion` on
  arrival.

---

## 6. Job lifecycle & lease semantics

### 6.1 State machine

```
                enqueue (POST /api/print)
                          │
                          ▼
                      ┌────────┐
          ┌───────────│ Pending│◄──────────────┐
          │           └───┬────┘               │
          │ lease (atomic)│                    │ boot recovery: Printing→Pending,
          │               ▼                    │ expired Leased→Pending (§6.4)
          │        ┌──────────────┐            │
          │        │ Leased       │────────────┤
          │        │ by agentId   │  lease      │
          │        │ until  +120s │  expired    │
          │        └───┬──────┬───┘            │
          │   ack      │      │   ack          │
          │  Success   │      │  Failed        │
          │            ▼      ▼                │
          │      ┌─────────┐ ┌────────┐        │
          └─────►│ Success │ │ Failed │        │
   (re-print from the frontend enqueues a NEW  │
    Pending job; Failed rows are kept as the   │
    failure record — same as today) ───────────┘
```

- New enum value **`PrintJobStatus.Leased = 4`** (additive; the column has
  no CHECK constraint). `Printing = 1` remains the **OnPrem drainer's**
  in-flight state — the two paths never mix because exactly one drainer is
  active per install (§8).
- New columns on `PrintJobs`: `LeasedBy Guid?`, `LeasedUntilUtc
  DateTime?`, `BranchId Guid?` (§7).

### 6.2 The lease (the double-print guarantee)

`POST /api/print/agent/jobs` leases in **two statements** (raw SQL via EF —
a plain read-then-update in EF would race):

```sql
-- 1. PICK: candidate ids under UPDLOCK + READPAST — concurrent pollers
--    skip each other's locked rows → disjoint sets (canonical MSSQL queue
--    pattern). Returns Ids only.
SELECT TOP (@max) [Id]
FROM PrintJobs WITH (UPDLOCK, READPAST)
WHERE CompanyId   = @companyId
  AND (BranchId IS NULL OR BranchId = @branchId)
  AND ([Printer] = '' OR Printer IN (@printers…))   -- empty printer = any agent
  AND ([Status] = 'Pending'                          -- stored as STRING
       OR ([Status] = 'Leased' AND LeasedUntilUtc < @now))  -- expired: reclaim
ORDER BY CreatedAtUtc;

-- 2. CLAIM: ONE guarded update — re-checks claimability at claim time, so
--    even if the hints misbehave a row another poller already took simply
--    does not match the WHERE and is not claimed here. This guard is the
--    real correctness backstop; the hints are the efficiency.
UPDATE PrintJobs
SET [Status] = 'Leased', LeasedBy = @agentId, LeasedUntilUtc = @now + 120s
WHERE Id IN (@picked…) AND ([Status] = 'Pending'
       OR ([Status] = 'Leased' AND LeasedUntilUtc < @now));
```

(Implementation note: `PendingPrintJob.Status` is `HasConversion<string>()`
— the column holds `'Pending'|'Printing'|'Leased'|'Success'|'Failed'`, so
the raw statements use string literals; the claim then loads only rows where
`LeasedBy = this agent`, which is exactly what the claim actually took.)

- **`UPDLOCK + READPAST`** is the canonical MSSQL queue pattern: concurrent
  lease statements serialize on the rows they touch and skip rows another
  statement is already locking → two agents always receive **disjoint** job
  sets; a single job can only ever be leased to one agent at a time.
- **Ordering** is `CreatedAtUtc` (oldest first) within one agent — the agent
  then preserves it per printer lane (§10.3).
- **Reclaim** of an expired lease is part of the same statement, so no
  background sweeper is needed for `Leased`.

**Lease duration = 120 s**, chosen to strictly exceed the worst possible
print: 5 copies × 15 s write timeout = 75 s + margin. Consequence: a lease
can never expire while the holder is legitimately still printing (the agent
enforces the same 15 s/copy timeout), so reclaim-while-printing is
impossible unless the agent violates its own timeout.

### 6.3 Ack

```
POST /api/print/agent/jobs/{id}/ack     (agent JWT + X-Device-Id)
{ "outcome": "Success" | "Failed", "error": "<msg>" }   // error required for Failed
→ 200    accepted (idempotent: acking an already-Success job is 200)
→ 409    job not leased by this agent (lease lost/expired and reclaimed)
→ 404    unknown job
```

- `Success` → `Status=Success, CompletedAtUtc=now, LastError=null`.
- `Failed` → `Status=Failed, LastError=…, ConsecutiveFailures = row + 1`
  (server-side streak, same column the on-prem drainer maintains). One
  attempt per lease, mirroring `BackgroundPrintService` (a failed slip is
  re-printed manually from the frontend as a NEW job).
- Ack **ownership** = `LeasedBy == token.sub`. The 409 case (ack arrives
  after reclaim) can only happen if printing exceeded 120 s, which §6.2
  rules out — it is handled, not expected.
- The agent retries a failed ack (network blip right after a successful
  print) with backoff until the lease expires; after that, re-lease +
  dedup (§6.5) closes the loop.

### 6.4 Resumability matrix (today's crash-recovery across the WAN)

| Failure | What happens | Slip lost? | Double-print? |
|---|---|---|---|
| Agent crash before print | Lease expires (≤120 s) → reclaimed by next poll (same or other agent) | No | No |
| Agent crash **during** print | Same reclaim; spooler may or may not have the bytes (identical to today's `Printing`-reset semantics) | No | Possible in the narrow crash window — accepted, same trade-off as the on-prem harness (`print-persist.ps1` 5/5) |
| Agent crash **after** print, before ack | Reclaim → agent restarts → re-leases its own job → **dedup store says completed → acks Success without reprinting** (§10.4) | No | No (unless dedup file also lost — then once) |
| Network blip mid-poll | Empty/errored response → immediate re-poll | No | No |
| Network blip at ack | Ack retried with backoff; if lease expires first → re-lease → dedup guard | No | No |
| API/VPS restart | Leases are rows; expiry reclaim is stateless | No | No |
| Install switched LocalQueue↔CloudRelay with in-flight rows | Boot recovery (below) | No | No |

**Boot recovery** — `PrintJobService.ResetInFlightAsync` is extended to
reset `Leased` rows whose `LeasedUntilUtc < now` in addition to
`Printing → Pending`, and is called at host start in **all** modes: by the
drainer itself (LocalQueue, as today) and by a tiny one-shot
`PrintQueueRecoveryService` registered **only when the drainer is not**
(CloudRelay) — so a mode switch can never strand a row in an in-flight
state. (`Leased` rows with a FUTURE expiry are deliberately NOT reset at
boot: the holder may still be printing; the single-agent dedup guard covers
the reconnect, §6.5.)

### 6.5 Delivery semantics

**At-least-once with a bounded re-print window.** Exactly-once over a WAN
is not achievable without distributed transactions; the on-prem path has
the same property today (crash between spool and mark). The agent-side
**dedup store** (§10.4) reduces the realistic double-print to "agent lost
both its lease AND its local completed-ids file in the same incident".

---

## 7. Routing (which agent gets which job)

1. **Company** — from the token (`CompanyId`), always.
2. **Branch** — `BranchId IS NULL OR BranchId = token.branchId`. Jobs get
   their `BranchId` stamped **at enqueue** inside
   `PrintJobService.EnqueueAsync` (it already owns the tenancy stamping):
   - look up the `Printers` master row by `ConnectionInfo == resolved
     name` within the company → use its `BranchId` (the frontend sends
     `connectionInfo` — verified: `resolveWindowsPrinter` returns
     `p.connectionInfo`);
   - no match → `BranchId = NULL` = *branch-agnostic*: leaseable by any
     branch agent of the company, routed by printer name only.
   - **Known limitation (v1):** if two branches configure the SAME Windows
     printer-name string, the server cannot disambiguate → both jobs are
     `NULL`-branch and whichever agent polls first takes them. Fix
     reserved for v2: the frontend passes the `PrinterDto.id` and enqueue
     stamps exactly (documented here so nobody is surprised).
3. **Printer name** — the agent polls with the list of printer names it
   sees on this machine (`RawPrinter.List()`, case-insensitive match; SQL
   Server CI collation does the work). A job whose `Printer` is
   **empty/whitespace** (cloud enqueue with no printer configured —
   `CloudEnqueueDispatcher` passes `""` through) is leaseable by any agent
   of the branch and prints on that agent's **configured default**
   (`DefaultPrinter` in agent config, else its Windows default).
4. **Two agents claiming the same printer** (misconfiguration or a
   redundancy drill): the lease guarantees **no double-print of a job**
   (disjoint sets, §6.2). Cross-agent *ordering* on one printer is
   explicitly **out of scope for v1** — ordering is guaranteed only within
   one agent's lane (§10.3). If a deployment needs single-owner ordering,
   v2 adds a printer-claim registry (newest claimant wins) — extension
   point noted, not built.

---

## 8. Config switch: `PrintJobs:Mode = LocalQueue | CloudRelay`

```csharp
// Program.cs — single source of truth, computed once at startup:
//   effective = Deployment:Mode == "Cloud"  ? CloudRelay          (hard override:
//                a cloud process must NEVER winspool)
//             : PrintJobs:Mode ?? LocalQueue                      (OnPrem default = today)
```

| | `LocalQueue` (OnPrem default) | `CloudRelay` (Cloud default; OnPrem opt-in) |
|---|---|---|
| `BackgroundPrintService` | registered (byte-for-byte today) | not registered |
| `PrintQueueRecoveryService` (one-shot boot reset) | not registered (drainer does its own) | registered |
| `POST /api/print/agent/jobs` lease | **409** `{"message":"This install drains the print queue locally…"}` | serves leases |
| `POST /api/print` enqueue | unchanged | unchanged |

- `appsettings.Cloud.json` sets `PrintJobs:Mode = CloudRelay` explicitly.
- The 409 is what makes "exactly one drainer per install" a hard invariant:
  an agent pointed at a LocalQueue install can never race the local
  drainer. (Registration gate: drainer iff `effective != CloudRelay`;
  lease gate: 409 iff `effective == LocalQueue` — both read the same
  computed value.)
- An OnPrem install may set `CloudRelay` to hand printing to an agent on a
  different Windows box (print-server deployment) — endpoints exist in
  both modes.

---

## 9. API surface (v1)

All agent routes on `PrintAgentController`, marked `[AllowAgentToken]`,
`[Authorize(Roles = "Agent")]` except `enroll` (anonymous, code-gated).

| # | Route | Auth | Notes |
|---|---|---|---|
| 1 | `POST /api/print/agent/enroll-codes` | Admin user JWT | create one-time code (§4.2); list/revoke follow in slice 3e with the UI |
| 2 | `POST /api/print/agent/enroll` | anonymous | exchange code → agent JWT + binding upsert (§4.2) |
| 3 | `POST /api/print/agent/jobs` | agent JWT + `X-Device-Id` | long-poll lease (§5, §6.2); body `{ waitSeconds, printers[], version }`; stamps LastSeen; 409 on LocalQueue |
| 4 | `POST /api/print/agent/jobs/{id}/ack` | agent JWT + `X-Device-Id` | outcome + ownership check (§6.3) |

Slice 3e adds `GET /api/print/agent/status` (Admin: bindings with
`LastSeenUtc`/`AgentVersion` for the Settings UI).

Every 4xx body stays the codebase's `{ "message": "…" }` shape. Enrollment
errors collapse to one 401 message (no code-existence oracle). The agent
endpoints sit behind the normal license gate (a locked site must not serve
prints; the tray surfaces the 402 text).

---

## 10. The agent app — `backend/src/MasterPOS.PrintAgent`

### 10.1 Project shape

- `net8.0-windows` **WinForms** tray app (NotifyIcon + status menu +
  first-run wizard). `sc.exe` service mode is deliberately NOT v1: a
  service cannot show the enrollment wizard; the tray-at-logon model
  matches the existing installer patterns (Startup-folder + scheduled task,
  cf. the API watchdog).
- Launch: logon task created by `provision.ps1` (same hidden-task pattern
  as "MasterPOS API Watchdog"). **Outbound connections only — no inbound
  firewall rules.**
- Solution wiring: new `backend/src/MasterPOS.Printing` class library
  holding **`RawPrinter.cs` + `EsccPos.cs`** moved verbatim from
  `MasterPOS.Api` (mechanical move — namespace change only; the full suite
  must stay green, which is exactly what proves the OnPrem path is
  byte-for-byte). Both the API (drainer/dispatcher) and the agent reference
  it. Buzzer decoding (`ResolveBuzzerCommands`) moves with them.

### 10.2 Config — `agentsettings.json` (per instance, `%ProgramData%\MasterPOS\PrintAgent\`)

```jsonc
{
  "ServerUrl":   "https://cloud.example.com",  // or http://<lan>:5285 for on-prem
  "Token":       "",                            // filled by enrollment; empty → wizard
  "DeviceId":    "",                            // minted once, stored
  "AgentName":   "Counter PC",
  "DefaultPrinter": "",                         // used when job.Printer is empty
  "BuzzerCommandHex": "",                       // mirrors PrintJobs:BuzzerCommandHex
  "FeedLinesBeforeCut": 6,                      // mirrors PrintJobs:FeedLinesBeforeCut
  "WaitSeconds": 20,                            // long-poll hold (server clamps ≤30)
  "DedupePath":  "…\\completed.txt"
}
```

Same semantics/defaults as the drainer's `PrintJobs:*` keys — the roadmap's
"buzzer/feed/cut config" wording maps to these (note: `PrintFormatSetting`
is *slip layout*, already applied by the frontend before enqueue; `cut` is a
per-job flag; the agent therefore needs no `PrintFormatSetting` access).

### 10.3 Print loop (mirrors `BackgroundPrintService`)

```
while running:
  jobs = POST /jobs { waitSeconds, printers: RawPrinter.List(), version }   // long-poll
  for job in jobs (oldest first):
      gate = lanes.GetOrAdd(job.Printer)          // SemaphoreSlim(1,1) per printer
      fire Task: await gate; for copy in 1..Copies:
                     bytes = EsccPos.Compose(text, cut, buzzer, feed, qr)
                     SendRaw(printer, docName, bytes) with 15 s timeout
                  ack Success | ack Failed(ex.Message)
      → same lane design: same printer strictly ordered, printers parallel,
        one dead printer costs only its own lane
```

- Ack is issued **per job, immediately after spooler handoff** (never
  batched) so a crash mid-batch acks exactly what printed.
- Lane statistics (consecutive failures) surface in the tray menu; the
  server keeps its own `ConsecutiveFailures` from Failed acks.

### 10.4 Dedup store (the double-print guard)

Append-only text file, one job GUID per line, pruned to the last 500 on
start. On receiving a job: if the id is present → **do not print**; ack
`Success` immediately. Written **before** the ack is attempted (write →
print → ack ordering: actually *after* successful spool handoff and before
ack — so a crash between print and ack still records completion).

### 10.5 First-run enrollment wizard

If `Token` is empty: dialog prefilled with `ServerUrl` (written by
`provision.ps1`) asks for the **enrollment code** + agent name → calls
`/enroll` → stores token + deviceId. Status menu: connected/retrying/
revoked/locked (402), current printer list, last error, quit.

`provision.ps1` (installer) MAY pre-enroll when the installer page was
given a code (≈10 lines of `Invoke-RestMethod`); the wizard remains the
fallback and the primary path. **ASCII + UTF-8-BOM rules for `.ps1`/`.iss`
apply (AGENTS.md).**

---

## 11. Schema changes (migration, slice 3a)

1. `PrintJobs`: `BranchId Guid?`, `LeasedBy Guid?`, `LeasedUntilUtc
   datetime2(3)?` + index `(CompanyId, Status, CreatedAtUtc)` for the lease
   scan.
2. New table `Print.PrintAgentEnrollments` (+ unique `CodeHash`,
   `(CompanyId, CreatedAtUtc)` for listing).
3. `DeviceBindings`: `LastSeenUtc datetime2(3)?`, `AgentVersion nvarchar(20)?`.
4. `PrintJobStatus.Leased = 4` (enum only, no DDL).

All additive. `TenantAuditTests` auto-covers the new table (it carries
`CompanyId`); nothing new joins the `KnownUnscopedRoots` list. Trigger
hazard note (AGENTS.md): none of these tables have block-changes triggers.

---

## 12. Security summary

- Enrollment code: 100-bit random, single-use, 24 h, hash-stored, shown
  once; uniform 401 on unknown/consumed/expired.
- Agent JWT: 365 d but revocable per-request via the `DeviceBindings` row
  (existing Settings → Terminals release flow = instant kill switch).
- `typ=agent` guard keeps agent tokens off every user endpoint (global
  filter, one place).
- Scope (company/branch) comes from token claims minted server-side at
  enrollment — never from request bodies.
- Tenant isolation: the lease statement filters `CompanyId` explicitly
  (the global EF tenant filter also applies, belt-and-braces).
- Rate limiting on `enroll` (anonymous) is deferred to Phase 6's
  `AddRateLimiting` — noted as a launch checklist item.

---

## 13. Test plan

**Automated (slice 3a, `PrintAgentTests.cs`, run on BOTH CI legs):**

1. enroll: code → token with the exact claims; reused code → 401; expired →
   401; garbage → 401 (all same body).
2. agent token on a normal endpoint → 403 (the guard filter); user token on
   an agent endpoint → 403; happy agent endpoint → 200.
3. lease scoping: seeded jobs across two companies/branches/printers — an
   agent receives only its own company + branch + printer matches; NULL-
   branch jobs arrive; foreign jobs never do. (Raw-SQL seeds with unique
   text markers, deleted in Dispose.)
4. lease atomicity: two agents, one eligible job, `Task.WhenAll` → exactly
   one receives it (UPDLOCK/READPAST).
5. expired-lease reclaim: seed `Leased` with past `LeasedUntilUtc` → next
   lease returns it; future lease → not returned.
6. ack: owner Success; non-owner 409; double-ack idempotent; Failed records
   error + increments streak; unknown id 404.
7. revoked binding (soft-deleted via SQL) → 401.
8. `PrintJobs:Mode` fork: `LocalQueue` host → lease 409 (and drainer
   registered); `CloudRelay`/Cloud host → lease works (drainer absent) —
   DI + behaviour, same style as `PrintDispatchModeTests`.
9. enqueue stamps `BranchId` from the `Printers` master `ConnectionInfo`
   match; unmatched name → NULL.

**Manual QA matrix (roadmap's last Phase-3 checkbox, slice 3e):**

| Scenario | Expect |
|---|---|
| Order → close → queue → agent lease → paper | slip prints; row Success |
| Agent offline when order closes | row stays Pending; prints on agent reconnect (≤ poll interval + print) |
| Agent restarted mid-job | no lost slip; dedup prevents reprint of the acked part |
| Two agents, one printer (same `connectionInfo`) | every job printed exactly once; cross-agent order not asserted (v1, §7.4) |
| Release the agent in Settings → Terminals | next poll 401; tray shows "revoked"; re-enroll works |
| Cloud mode, no agent running | `GET /api/print` rows remain Pending forever (enqueue-only verified); no winspool touch |
| OnPrem `LocalQueue` + agent pointed at it | 409, agent shows "install drains locally" |
| License-locked site | agent surfaces 402 text, retries politely |

---

## 14. Implementation slices (each ends green: `-warnaserror` 0/0, vite,
both CI legs + classifier exit 0)

- **3a — backend protocol:** migration (§11), `PrintAgentService`
  (enroll/lease/ack), `PrintAgentController`, `CreateAgentToken`,
  `AgentTokenGuardFilter`, `PrintJobs:Mode` fork + recovery service,
  enqueue `BranchId` stamping, `PrintAgentTests` (§13.1–9).
- **3b — shared printing lib:** move `RawPrinter`/`EsccPos` (+ buzzer
  helpers) to `MasterPOS.Printing` verbatim; API references it; full suite
  green is the proof of byte-for-byte.
  *DONE (11/23/2026): `backend/src/MasterPOS.Printing` (plain `net8.0` —
  the DllImports compile on the ubuntu CI legs and only fail at RUNTIME,
  which is the property the Cloud path relies on), holding `RawPrinter`,
  `EsccPos` and the extracted `Buzzer` helper (verbatim from
  BackgroundPrintService). Api + (transitively) tests reference it; added to
  `MasterPOS.sln`. The agent project (3c) references the same assembly.*
- **3c — the agent app:** `MasterPOS.PrintAgent` (config, wizard, poll
  loop, lanes, dedup, tray status), agent-side tests where feasible
  (dedup + config parsing, no printer needed).
  *DONE (11/23/2026), split for testability per §10.1: **`MasterPOS.PrintAgent.Core`**
  (plain net8.0, referenced by the test project so both CI legs compile+run it) holds
  `AgentConfig` (agentsettings.json load/save/normalize), `DedupStore` (500-id double-print
  guard, crash-surviving), `PrintAgentApiClient` (the three endpoints, `ApiOutcome` mapping for
  401-revoked/402/409/bad-code/network, bearer + `X-Device-Id` headers), `AgentEngine` (long-poll
  → per-printer `SemaphoreSlim` lanes → 15 s/copy → dedup-before-print → ack-with-retry; every
  I/O injected), `IPrintSink`/`RawPrinterSink`, `AgentVersion`. **`MasterPOS.PrintAgent`**
  (net8.0-windows WinForms, `EnableWindowsTargeting`) is the thin shell: tray icon with a 1 s
  UI-thread status PULL (no cross-thread marshalling), balloon only on human-actionable states,
  first-run/re-enrollment wizard, `Task.Run` engine lifetime. Tests: **`PrintAgentCoreTests`**
  (11 — dedup/config units, engine scenarios vs scripted fake incl. the never-reprint and
  stop-on-revoked/backoff-ladder cases) + **`PrintAgentWireTests`** (2 — the real client against
  the real host: enroll→poll→ack round-trip, revocation/409/bad-code outcome mapping).
  GATES: solution builds 0 errors; both CI legs **13 failed / 204 passed / 217 total,
  classifier exit 0**.
- **3d — installer:** `MasterPOS.iss` + `provision.ps1` (server-URL page,
  optional code pre-enroll, logon task; ASCII+BOM verified with PS 5.1
  `ParseFile`).
  *DONE (11/24/2026): `publish.ps1` now also self-contained-publishes
  `MasterPOS.PrintAgent` → `stage\agent\` (step 5/6; ran end-to-end, exit 0).
  `MasterPOS.iss`: `[Files] stage\agent\* → {app}\agent`, an **unchecked
  `[Tasks]` entry** ("only for printing through a remote/cloud server") that
  gates a new optional input page (server URL + enrollment code) via
  `ShouldSkipPage` — a normal install never sees it — plus a Start-menu
  launcher on task-selection, `{code:GetAgentParams}` splicing `-Agent
  [-AgentServerUrl … -AgentEnrollmentCode …]` into provision's arguments
  (values sanitized: quotes/newlines stripped), and `[UninstallDelete]` for
  the `%ProgramData%\MasterPOS\PrintAgent` config. `provision.ps1` gained
  the agent block: writes `agentsettings.json` AT THE TRAY'S DEFAULT PATH
  (`%ProgramData%`), preserves token/deviceId across upgrades (same rule as
  the JWT key), exchanges the code via `Invoke-RestMethod` (failure = log
  warning only — the tray wizard is the retry path), registers the
  "MasterPOS Print Agent" logon task with the watchdog's battery fix;
  `uninstall.ps1` stops the agent + drops its task. Verified here: PS 5.1
  `ParseFile` 0 errors on all three scripts (BOMs intact, additions ASCII),
  **ISCC compiles clean** (fixed a real quote bug: `{code:…}""` is an
  unclosed escaped quote — must end `"`), `publish.ps1` end-to-end exit 0,
  and the staged exe boots to the **"MasterPOS Print Agent - Enrollment"**
  wizard (4-second launch smoke test). JSON round-trip +
  `Set-AgentProp` exercised in a sandbox. NOT done here (deliberate): a
  live `provision.ps1` run — it would overwrite THIS dev machine's real
  watchdog task/firewall/cert (AGENTS.md forbids running the installer
  here); elevated end-to-end provision is installer QA on a test PC (3e).*
- **3e — admin UI + QA:** enrollment-code button + agent status in
  Settings, `GET /api/print/agent/status`, run the §13 manual matrix
  against a real Cloud-mode host + real printer.
  *DONE (11/24/2026): backend `GET /api/print/agent/status` (Admin —
  `AgentStatusDto` with the 90 s heartbeat freshness → `Online`; agent
  tokens 403 — deliberately not `[AllowAgentToken]`; soft-deleted/revoked
  agents drop out; `PrintAgentTests.Status_lists_only_live_agents_...`
  covers admin-view/agent-403/anonymous-401/POS-device-exclusion/revocation).
  Frontend: Settings → Terminals gains a **"Print agents" card**
  (`api/printAgent.ts` + `TerminalsTab`) — online dot + last-seen + version
  + device id, 30 s auto-refresh, and a **Create enrollment code** button
  that puts the one-time code straight into the banner (the plaintext
  exists once — server keeps only the hash). The QA matrix itself is
  annotated on its roadmap checkbox (16/16 live PASS via
  `Temp\opencode\agent-qa.ps1`; the physical slip count is the human
  check). Two additions along the way: `--config <path>` on the agent
  (second instance on one machine → own config/dedup file, `LoadedPath`
  threading) and the harness's own traps (PS 5.1 empty-env quirk; direct
  publish leaking Local config — use `publish.ps1`).* GATES: solution
  0 errors, API `-warnaserror` 0W/0E, vite green, both legs re-run.

---

## 15. Decision log

| # | Question | Decision |
|---|---|---|
| D3 | WebSocket push+lease vs agent long-poll | **Long-poll** (§5) — same latency at the counter, no proxy/auth/connection-state complexity, protocol stays WS-upgradable |
| — | Agent credential | One-time enrollment code → device-scoped JWT reusing `DeviceBindings` + `X-Device-Id`; `typ=agent` guard isolates it from user endpoints (§4) |
| — | Lease mechanism | Atomic `UPDLOCK, READPAST` CTE update; 120 s lease > worst-case 75 s print; expiry reclaim folded into the lease statement (§6.2) |
| — | Delivery | At-least-once + agent dedup file (§6.5) — same trade-off the on-prem path already accepts |
| — | Two agents, one printer | No double-print guaranteed; cross-agent ordering out of scope v1 (§7.4) |
| — | Agent runtime | WinForms tray at logon, not an `sc.exe` service (wizard needs a UI) (§10.1) |
