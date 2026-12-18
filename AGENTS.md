# AGENTS.md — MasterPOS (C:\MASTERPOS)

Work-in-progress guidance for working on this repo. Read before making changes
or deploying. Windows + PowerShell 5.1. Real SQL Server Express instance
(`localhost\SQLEXPRESS`, DB `MasterPOS`) and a real browser are the ground
truth — verify against both, don't just compile.

## Architecture in one line
Local-server-per-client: one machine runs SQL Server + the ASP.NET Core 8 API +
a built-in React SPA (served from API `wwwroot`). Printed slips are plain-text
rows in SQL (`PrintJobs`), drained by `BackgroundPrintService` (per-printer
lanes, 15s write timeout). Nothing lost to a restart; `PrintJobRetentionService`
sweeps Success/Failed rows older than `PrintJobs:RetentionDays` (default 30).

**Scope decision (11/5/2026): local-server-per-client only for now.** Cloud-oriented
prep — multi-tenant schema, offline-first sync, the per-terminal print agent framed
as a cloud prerequisite — is DEFERRED; do not build it unless explicitly asked. (For a
second counter's printer on the LAN, a Windows network/shared printer on the server
machine needs no code.) The device-registration lock (DeviceGate → `Masters.DeviceBindings`
via the `X-Device-Id` header) is local multi-terminal work and is done.

**Appointments (barber/salon booking) — added 11/18/2026.** Standalone module (barber-shop client:
manual schedule entry + reports). Slice: `Domain/Appointments/Appointment.cs` → table
`Appointments.Appointments` (migration `20261118140319_AddAppointments`, purely additive, already
applied to the live `MasterPOS` DB) → `Application/Appointments/` (`AppointmentService` = CRUD,
same-barber overlap guard incl. blank-staff bucket, register + summary reports) →
`Api/Controllers/AppointmentsController.cs` (`api/appointments`, `…/{id}/status`) +
`AppointmentsReportsController.cs` (`api/appointments/reports/register|summary`) → frontend route
`/appointments/:tab?` (`pages/appointments/` Bookings+Reports tabs, nav section in `nav.ts`).
Free-text ServiceName/StaffName (no Product/Employee FK), report-only `ChargeAmount` (no POS/stock
link), statuses Booked/Completed/Cancelled/NoShow. Permission `PermissionFeature.Appointment = 51`
mirrored in `Application/Auth/PermissionFeatures.cs` + frontend `PERMISSION_FEATURES`; existing roles
get their row from `DefaultRolesService.EnsureAppointmentPermissionsAsync` (runs at setup, login and
roles-list), so after a deploy **existing users must sign in again** for the nav item to appear.

**Opening Balance (Accounts → Opening Balance) — added 11/22/2026.** Route
`/accounts/opening-balance` (nav item in `nav.ts` Accounts section, wrapper `AccountsOpeningBalancePage`
in `TransactionsPages.tsx`), page = `pages/transactions/OpeningBalanceTab.tsx`, shaped EXACTLY like the
Journal Voucher sibling: `PageActionBar` with **"+ New Opening Balance" / "View"** top-right (NO
AppShell title/subtitle — the action bar is the only heading), form starts locked, Voucher No. preview +
Date (A.D./B.S.) + a compact narration input sharing its line with the **Party/Account/Both toggle**
(which filters what the line pickers offer) + many Party/Account lines (Debit *or* Credit per line,
targets chosen via a typable combo dropdown — focus/click opens, type filters) on ONE form, one Save
writes the whole voucher; "View" lists vouchers → click to open → Delete removes the whole voucher. **Voucher numbering: `OP-{serial}-{fy.Label}`** (e.g. `OP-3-83/84`) via
`BillSerialCounter` Key=`OP` per fiscal year + a heal-scan over the company's OP- rows in that year's
date range (mirrors OpeningStock's `OS-` sequence); legacy single-row rows are numbered `OP-{n}` and
appear in the list as their own one-line vouchers. Endpoints (all under
`api/accounting/opening-balances`, `OpeningBalancesController`): `next-number?date=`, `vouchers`
(list), `voucher?number=…` (GET/DELETE — NUMBER IS A QUERY PARAM because `OP-3-83/84` contains a `/`),
`POST voucher` (`CreateOpeningBalanceVoucherRequest`: asOfDate, narration, lines[] — server assigns the
number). The legacy single-row POST/PUT/DELETE `{id}` stay untouched (their test pins them).
Reports (party ledger / trial balance / balance confirmation) read the line rows directly at query time —
no journal posting, unchanged by any of this. Permission `PermissionFeature.OpeningBalance = 52`
(Enums.cs + `PermissionFeatures.cs` "Accounts" + frontend `PERMISSION_FEATURES`), backfilled by
`DefaultRolesService.EnsureOpeningBalancePermissionsAsync` — granted to Admin + any role that can view
an Accounts page, explicit no-access row for the rest (matrix round-trip needs every feature present);
runs at setup/login/roles-list, so **existing users must sign in again** to see the nav item.
**Migrations `20261122063115_AddOpeningBalanceVouchers` + `20261122070350_AddOpeningBalanceVoucherBackfill`**
(both applied to live 11/22): add `VoucherNumber`/`Narration` to `Accounting.OpeningBalances` +
index `(CompanyId, VoucherNumber)` (NOT unique — lines share the number), then backfill legacy rows.
TWO traps that cost hours, now pinned in the migration comments: (1) the VoucherNumber ADD is
conditional raw SQL (`IF COL_LENGTH … ALTER`) because the live DB had the column from a partial apply and
a plain `AddColumn` died with 2705 "column specified more than once"; (2) the backfill is a SEPARATE
migration because its first form — `UPDATE n SET [VoucherNumber] …` targeting the CTE — is simply invalid
(the CTE has no such column) and failed with 207 "Invalid column name" regardless of what the DDL did;
the target must be the real table joined to the CTE for row numbers.
CAVEAT: the Parties master form has its OWN `OpeningBalanceAmount/OpeningBalanceType` fields — both that
master field AND `OpeningBalances` rows appear in the party ledger, so enter a party's opening balance
in ONE place only, not both.

**Hotel / HMS (MPOS Hotel edition) — added to this tree 10/2026, audited 12/1/2026:** module
INSIDE this repo (not a separate project), schema `Hotel.*` (21 tables, 3 migrations), 72 routes
under `api/hotel`, 11 permission features (ids 39–49), frontend `pages/hotel/` (setup tabs) +
`pages/frontdesk/` (operations) + `api/hotel.ts`. It ships as a separate **frontend edition**:
`npx vite build --mode hotel` (`VITE_EDITION=hotel`, `lib/edition.ts` `IS_HOTEL`) — the default
`installer\publish.ps1` builds the POS edition only. **Full map, endpoint tables, status and the
prioritised punch list live in `docs/HOTEL-MANAGEMENT.md` — read it before touching hotel code.**
Known blockers: hotel reports page is built but unrouted; server-side permission enforcement is
absent (controllers are `[Authorize]` only); `RolesTab.tsx` filters Hotel features out of the role
editor; **zero hotel tests**; no setup seeding (a fresh company must hand-create currency → guest
category → rate plan).

**Hotel push 12/2/2026 — all five blockers above CLOSED, plus two revenue features:**
- Reports routed at **`/hotel/reports/:reportId?`** (declared BEFORE `/hotel/:tab?` so it wins the
  match) + a Front Desk nav entry; `HotelReportsPage` links retargeted off `/reports/hotel/:id`.
- **`[RequireHotelPermission]`** (Api/Features) on all four hotel controllers — one route→feature
  table (`HotelRouteFeatures`, first segment after `api/hotel/`), verb→matrix column
  (GET View / POST Create / PUT|PATCH Edit / DELETE Delete), role resolved inside the caller's own
  company, 403 with a fixed message, **no Admin-by-name bypass** (the matrix is the source of
  truth). `HotelPermissionCoverageTests` reflects over the four controllers, so an unmapped new
  hotel route fails the build instead of shipping unenforced.
- Roles editor now renders hotel rows (section header rows BILLING/…/HOTEL); the
  `p.module !== 'Hotel'` filter is gone.
- **`PaymentMode.RoomCharge`** (new enum member + EF CHECK + migration
  `20261202110320_AddRoomChargePaymentMode`): a POS bill tendered to an in-house room records the
  payment AND posts the `FolioCharge` (`SourceOrderId`) **in one transaction**, journal → Sundry
  Debtors, and removing the payment takes its folio charge back. Frontend: a **Room** chip (hotel
  edition only, `IS_HOTEL`) with an in-house-room picker; enabled by default in
  `PaymentModeSettingService.DefaultEnabled` (POS/canteen builds filter the chip out).
- **Reservation advances**: new `Hotel.ReservationPayments` table (migration
  `20261202112626_AddReservationAdvances`) + `reservations/{id}/advances` GET/POST/DELETE;
  `Reservation.AdvanceAmount` now mirrors the collected total and **an edit form can no longer
  overwrite it**. "Advance taken" card on the booking screen.
- Setup seeding (`SetupService.SeedHotelDefaultsAsync`): NPR base currency → "Standard" guest
  category → "Standard Plan", wizard + onboarding, only when the company has no currency; no rates
  (they are per room type, none exists yet).
- Registration card printing (Check-in), NightAudit → reports link, `shared.tsx` deleted,
  `/hotel/guests` nav entry.
- **Tests: 11 new** (`HotelPermissionTests` 4, `HotelRoomChargeTests` 3, `HotelAdvanceTests` 4);
  full suite **13 failed / 259 passed / 272**, classifier exit 0.
- **Migrations applied to BOTH live DBs before deploy** (AGENTS rule): local via
  `dotnet ef database update`, cloud via a **freshly shipped linux-x64 Migrator** (migrations are
  compiled into it — an old migrator on the VPS can't know these two). Deploys: `DEPLOY_LOCAL_OK`
  + `DEPLOY_OK`, health OK/OnPrem + OK/Cloud, `npx vite build --mode hotel` verified separately.
  Remaining punch list (folio void/refund, cancellation fees, numbering, P3 polish) lives in
  `docs/HOTEL-MANAGEMENT.md` §7.

**Hotel push 2 — P2/P3 finish (12/2/2026, second deploy):**
- **Folio corrections** — void charge / refund payment / void folio. Every correction posts the
  OPPOSITE row (linked `FolioCharge.SourceChargeId` / `FolioPayment.RefundOfPaymentId`), never a
  delete; reason mandatory; a **settled** folio is closed history; a folio with payments must be
  refunded before it can be voided. Both amount CHECKs relaxed `>= 0`/`> 0` → `<> 0`
  (migration `20261202170224_AddFolioCorrections`) — service code still only posts positives
  outside a correction. UI: Void/Refund on the bill.
- **Cancellation/no-show fees** — `Reservation.CancellationFeeAmount` priced ONCE at the status
  flip from the booking's rate-plan policy (fallback: company default `IsDefault`):
  `FirstNight` / `PercentOfStay` / `FixedAmount`, free inside the policy's free window (a no-show
  never is), and **re-statusing never re-prices** (migration `20261202172839_AddCancellationFee`).
  Shown on the booking screen + under the status on the list; collected via the advance flow.
- **Race-safe reservation numbering** — `NextNumberAsync(attempt)` + retry on a duplicate-number
  `DbUpdateException` (the filtered unique index only covers live rows, so numbers aren't reused).
- **P3 closed:** folio **Open/Settled/Void/All** chips (`ListAsync` gained an `All` branch; null
  still = Open), editable reservation **From/To** range (was hard-coded today→+30d), every
  front-desk `<a href>` → router `<Link>`, housekeeping out-of-order note now actually saved +
  a **Mark inspected** action, `NameLookupTab` no longer silently reactivates a deactivated name,
  exchange-rate delete wired, dead exports `setGuestActive`/`getFolio` removed.
- **Tests: 18 hotel** (`HotelPermission` 4, `HotelRoomCharge` 3, `HotelAdvance` 4,
  `HotelFolioCorrection` 4, `HotelCancellationFee` 3); suite **13 failed / 267 passed / 280**,
  classifier exit 0. **Contended run gotcha (seen again):** `TenantOwnershipInvariantTests` failed
  once with `SqlException … Post-Login … Win32Exception: The wait operation timed out` — a
  *connection* timeout while the box sat under 900 MB free, not an assertion; green in isolation
  and on the re-run. Recognise it by the transport text, don't add it to the baseline.
- Migrations applied to BOTH live DBs before each deploy (local `ef database update`, cloud via the
  freshly shipped linux-x64 Migrator); `DEPLOY_LOCAL_OK` + `DEPLOY_OK`, health OK/OnPrem +
  OK/Cloud, hotel routes probed 200 on the deployed build.
- **Left deliberately (each needs a business decision):** `docs/HOTEL-MANAGEMENT.md` P3 15 (FX
  applied to postings), 21 (per-feature Front Desk nav/route gating), 22 (loyalty accrual,
  night-audit undo, hotel installer build). That doc's §7 is the live punch list.

**Hotel push 3 — the last P0/P1/P2/P3 items (12/3/2026, third deploy):**
- **FX applied to postings** — `HotelFrontDeskService.ToBaseCurrencyAsync` converts a nightly
  rate quoted in the booking's currency (explicit `CurrencyId`, else the guest category's) into
  BASE money **at check-in**, using the latest rate on-or-before the arrival date; **no rate at
  all refuses to check-in** rather than posting a foreign number as rupees. Base/unpriced
  bookings pass through untouched (single-currency installs unaffected).
- **Loyalty accrual** — a folio payment (and a settle's final tender) accrues to the stay's
  `Guest.LoyaltyPoints` at the company's **Silver** earn rate (hotel guests have no grade), via
  `ILoyaltySettingsService`; 0 = disabled; never on refunds. Audited like the POS path.
- **Night-audit undo** — `POST api/hotel/night-audit/reopen` (reason required) reverses the
  room-night charges that audit posted (linked negative rows, originals kept), deletes the
  day-end row and rolls the business date back; refuses while any folio it charged has
  **settled**. `PostRoomChargesAsync` now counts only *positive, un-reversed* nights as
  "already posted" — without that, reopen-then-rerun silently posted nothing and the guest's
  bill came up a night short. No-shows it marked are not auto-reverted (it never recorded
  which). UI: "Reopen last audit" on the Night Audit screen.
- **Per-feature Front Desk gating** — every Front Desk route + nav item now carries its own
  feature matching `RequireHotelPermission`'s table (was "any hotel feature"), so the sidebar
  agrees with the 403s. The masters screen stays module-gated (its tabs gate per feature).
- **Tests: 23 hotel.** The 2 night-audit tests run on their **own throwaway database**
  (`MasterPOSTests_HAudit_*`, `EnsureSchemaAsync` + `CreateModeHost` + drop in `Dispose`, the
  `PrintAgentFlowTests` pattern) — the audit is company-wide state (one day-end row, charges to
  every in-house folio, a settled-folio guard), so sharing the fixture DB made them
  order-dependent across runs. Suite: **13 failed / 272 passed / 285**, classifier exit 0.
- No migrations this round (code only); `DEPLOY_LOCAL_OK` + `DEPLOY_OK`, health OK/OnPrem +
  OK/Cloud, hotel routes probed 200 and the reopen route's 400-reason check confirmed live.
- **The whole `docs/HOTEL-MANAGEMENT.md` §7 punch list is now closed except** the hotel-edition
  build in `installer\publish.ps1` (needs installer QA, which cannot run on this machine).

**Stale open-order sweep (anti-clutter for the POS "Open orders" list) — added 12/2/2026:**
`StaleOpenOrderCleanupService` (Api/Sales, registered unconditionally in `Program.cs`, both modes)
auto-cancels abandoned drafts — `Open`/`OnHold` orders older than **`Orders:StaleOpenDays`**
(appsettings, default **7**, `0` = off; first run ~10 min after boot, then every 6h) — by calling
`OrderService.CancelStaleDraftsAsync`, which applies **exactly CancelAsync's guards**: never matches
`PartiallyPaid` (money recorded = human-only), skips orders with payments or kitchen-released/served
items (logged for manual reconciliation), and only vacates a table when no other live order still
sits on it. No prose `AuditLog` row (a background scope has no principal); the field-level
`AuditTrailInterceptor` trail lands with the order's own `CompanyId` + `UserId = null`. Every run
logs a line (even 0 cancelled) so operators can see it is alive in `out.log`.
Clients get the identical cleanup as **`installer\tools\cleanup-open-orders.ps1`** (ships with
`publish.ps1`): dry-run by default, `-Apply` to execute, same guards, reads the conn string from
the install's `appsettings.Local.json` (`-ConfigPath` to override), writes matching `AuditTrail`
rows itself. Pinned by `StaleOrderCleanupTests` (9 tests, incl. hosted-service registration).

**Website ordering (Aqsa Kitchen) — added 12/09/2026:** the static marketing site
`aqsa-kitchen\` (green/halal theme) places orders straight into MasterPOS, cash paid on
pickup/delivery. Full map, config, security model and punch list: **`docs/WEB-ORDERING.md`**
— read it before touching `/api/web`. In one paragraph: `GET /api/web/menu` returns only
`Product.IsOnlineVisible` items; `POST /api/web/orders` (site-key gated, `weborders` rate
limit) resolves tenant → branch → a `website` service user, IMPERSONATES that principal on
the request so the ordinary `IOrderService`/`IPartyService` run unchanged, and writes
Party → Order → lines → `Web.Orders` (tracking code) inside ONE transaction. Website is
served **same-origin at `/site/`** (deploy-local step 6/8, deploy-cloud stages it before
packing) so `js/config.js` `apiBase` stays `''` — no CORS anywhere.
- **Migration `20261204171702_AddWebOrdering`** (purely additive: `Products.IsOnlineVisible`
  + `Products.OnlineDescription` + 3 `Web` tables) — **applied to the live `MasterPOS`**
  on 12/09/2026; cloud applied at the same time. `UpsertProductRequest`/`ProductDto` gained
  the two fields as TRAILING optional params (existing positional call sites still compile).
- **Live config**: `C:\apibuild17\appsettings.json` now carries a `WebOrders` section
  (Enabled=true, 48-char SiteKey matching `aqsa-kitchen/js/config.js`, MaxOrdersPerWindow 20),
  inserted byte-level before the final `}` — backup `appsettings.json.bak-weborders`, and
  every pre-existing section verified unchanged after the edit. Cloud uses `WebOrders__*`
  env vars in `/etc/masterpos/api.env`.
- **Publishing is an operator action**: Masters → item → "Show on website". Nothing else
  reaches the public menu (0 of21 live products published as of 12/09, so the site shows
  its "call us" notice until they are ticked).
- **TRAP (cost an hour):** the `WebOrderOptions` singleton registration must sit OUTSIDE
  the `AddRateLimiter(options => …)` lambda. Inside it, the lambda only runs when the
  limiter resolves its options — so `AddSingleton` never happens and EVERY host dies at
  boot with `Unable to resolve service for type MasterPOS.Api.Web.WebOrderOptions`.
- `ApiTestFixture.CreateModeHost` gained `params (string Key, string Value)[] settings`
  (apply boot-time config sections such as `WebOrders:Enabled` before the host starts).
- **Tests: `WebOrderTests` (13)** — disabled=404, wrong key=401, menu only published items,
  happy path = open Takeaway bill + tracking code + `website` cashier, repeat customer
  matched by phone, unpublished/missing-address/empty-basket rejected with nothing written,
  branded-host tenant resolution, never-500 on an unresolvable host, and the three picture
  routes. Full suite 12/10: **13 failed / 285 passed / 298**, classifier exit 0.
- **Dish pictures are synced from the product master** (no photo upload on the site — one
  photo per product, edited in Masters, shown in the POS AND on the site): the menu DTO
  carries `ImagePath`, and a new **public** `GET /api/web/products/{id}/image` streams the
  file. The POS route for the same file is `[Authorize]`, so the site could never use it.
  The image route applies the menu's publication filter (an unpublished item's photo is 404)
  and is deliberately NOT under the `weborders` rate limit (a menu page fires one request per
  row; that policy is sized for orders). `ProductService.ImageStorageRoot` is now public so
  there is one definition of where pictures live.
- **Caching trap (12/10/2026):** `/site/*` files are un-hashed. Program.cs now sends
  `Cache-Control: no-cache, must-revalidate` for every `/site/` path (it already did for HTML
  and `sw.js`), and `sw.js` returns early for `/site/` — without BOTH, heuristic freshness /
  the SPA's stale-while-revalidate served the previous `js/order.js` and the live menu
  rendered with **zero pictures** while the API already returned `imagePath`. Symptom:
  menu JSON has `imagePath` but the page has no `.menu-row__thumb`.
- **Checkout v2 (11/12/2026): delivery areas + online payment + tracker + admin panel.**
  The client sets delivery pricing themselves in a **separate admin panel at `/website`**
  (nav section "Website", `BusinessSetting` permission — deliberately NOT a Settings tab):
  Orders (status buttons), Delivery areas (name/charge/min order/sort) and Payment options.
  `GET /api/web/checkout-options` feeds the site's dropdowns; the fee is read from the chosen
  area **server-side** and posted as a real `Delivery Charge` Service line (auto-created on
  first use) plus snapshotted in `Web.Orders.DeliveryFee`. Payments: `paymentMethod`
  cash|fonepay|esewa → `POST …/{code}/payment` (provider first, attempt row second, payload
  STORED) → PNG QR → poll `…/payment/status` → `AddPaymentAsync` on Paid. Tracker:
  `GET /api/web/orders/{code}` + `track.html?code=…` (ordinal code compare — SQL's default
  collation is case-insensitive). Migrations `20261210180046_AddWebCheckout` applied to BOTH
  live DBs (cloud via a re-shipped linux-x64 Migrator).
- **TRAPS from checkout v2 (all hit, all fixed):**
  (1) the status poll shared the `weborders` order window → a paying customer got **429 after
  ~100 s**; polling now has its own `webpoll` policy (120/5 min) — never size a poll budget
  from an order budget;
  (2) the QR URL was built as `?ref=` while the action parameter was `reference` → **silent
  404** on the image (query-name mismatches bind null, they do not error);
  (3) `PaymentAttempt` redeclared `CreatedAtUtc` → CS0108 hiding `AuditableEntity`'s (builds
  clean only when Domain recompiles — the Api-only build hid it);
  (4) an entity/service calling the provider must impersonate BEFORE the call (the QR services
  read `ICurrentUserContext`), and the attempt must be stored AFTER it, so a customer can never
  see a QR whose reference we are not polling;
  (5) this machine's **licence expired mid-slice** (402 on every `/api` call incl. `/api/web`) —
  renewed with `C:\MASTERPOS-keys\extend-license.ps1 -Preset 1m -Apply` (no restart needed).
- **Tests now: `WebOrderTests` (13) + `WebCheckoutTests` (10)** — plus the picture routes,
  checkout options hiding unconfigured providers, the fee landing as a `Delivery Charge` line,
  min-order refusal before any write, payment-method gating, tracking-code-as-credential,
  area CRUD, staff cancel cancelling the POS bill, out-of-stock reported+refused, and a
  counter-paid bill reading Paid then Refunded. Full suite 11/12: **13 failed /
  296 passed / 309**, classifier exit 0.
- **Stock-aware menu + refunds + panel filter (11/12/2026):** `GET /api/web/menu` carries
  `available`/`stock` computed by the NEW `IOrderService.GetStockAsync` — the same ledger,
  the same `AllowNegativeStock` switch and the same Recipe/BOM split as `CloseBillAsync`, so
  the menu can never promise what settle refuses; the order route re-checks against the
  QUANTITY REQUESTED (grouped). The panel gained a Refund action (`RemovePaymentAsync` —
  the counter's own reversal) and an open/paid/cancelled filter.
  **TRAPS:** (1) `GetStockAsync(companyId, …)` takes the company as a PARAMETER — the menu
  request is anonymous and `ICurrentUserContext` throws there (the menu500'd until fixed);
  (2) EF expression trees forbid BOTH optional args and NAMED args in a projection — the new
  `WebMenuItemDto` fields must be passed positionally as `true, null`; (3) a test product with
  no ledger row reads as SOLD OUT in a company that forbids negative stock — tests must create
  an opening voucher (`MastersTestHelpers.CreateStockedProductAsync`), otherwise every ordering
  test fails with "out of stock"; (4) payment status is now DERIVED
  (`WebOrderStatus.EffectivePayment`) because a cash bill settled at the counter never tells
  the website anything — without it the tracker said "Pending" forever.
- **Payment reconciliation without webhooks (11/12/2026):** the gap webhooks close (customer
  pays, closes the tab, the5s poll dies with them → money taken, order Pending) is closed by
  `WebOrderIngestService.RefreshPendingPaymentsAsync`, called by the two reads that care —
  `GET /api/web/orders` (panel) and `GET /api/web/orders/{code}` (tracker). Capped at3
  attempts, only those older than15s and not checked in the last60s (**an attempt's
  `ModifiedAtUtc` is the "checked at" stamp**), and every check is best-effort: a provider
  that is unreachable/unconfigured/slow is skipped, never breaking the page. No public
  callback endpoint, no provider config, no background service (which would have needed a
  principal — see the impersonation rule above).
  **TRAP:** `FindByTrackingCodeAsync` loads the order `AsNoTracking`, so
  `web.PaymentStatus = Paid` inside the poll persisted **nothing** — the money landed and the
  status stayed Pending. The derived status was quietly masking it. Fixed by re-reading the
  row TRACKED inside the transaction. **Rule: never mutate an entity loaded AsNoTracking and
  expect SaveChanges to write it** — EF does not track it, and the failure is silent.
  Tests: `WebCheckoutTests` now11 (24 across both web classes), including "a payment that
  cannot be checked never breaks the tracker or the panel".
- PS 5.1 traps hit on the way: `Set-Content -Encoding UTF8` writes a **BOM** (write
  `config.js` as ASCII), and a JSON insert must keep its **leading comma** — a missing one
  silently produces an invalid live `appsettings.json` (backup + `ConvertFrom-Json` verify
  after any manual config edit).
- **ENCODING RULE (cost hours twice,11-12/12/2026): NEVER run
  `Get-Content`/`Set-Content` over a UTF-8 source file on this box.** PS 5.1 decodes a
  BOM-less file as ANSI, so every non-ASCII character comes back double-encoded
  (`—` → `â€"`, `•` → `â€¢`, `→` → `â†'`) and the write adds a BOM. It bit
  `OrderService.cs` (user-facing error strings — committed and pushed before anyone
  noticed), the four `aqsa-kitchen` pages (garbled `<title>` served on BOTH targets) and
  `WebsiteHomePage.tsx` three times in one session. Edit with the **edit tool**, or write
  bytes directly (`[IO.File]::WriteAllBytes`) after building content in memory.
  Validate afterwards with `New-Object System.Text.UTF8Encoding($false, $true)` +
  `.GetString(bytes)` (throws on invalid UTF-8) and a scan for the tell-tales
  `U+00C2/U+00C3/U+00E2`. The same rule applies to commit messages written via
  `Add-Content` — git warns `commit message did not conform to UTF-8` and stores the damage.
  **Do NOT "verify" encoding with `Invoke-WebRequest`:** it decodes responses as Latin-1
  when no charset is sent, so perfectly correct UTF-8 LOOKS like mojibake and sends you in
  circles (use `WebClient.Encoding = UTF8` or byte inspection).

## Build & test
- Backend: `dotnet build backend/src/MasterPOS.Api/MasterPOS.Api.csproj -c Production`
  (0 warnings/errors required).
- Tests: `dotnet test backend/tests/MasterPOS.Tests` (~141 tests, live SQL). Default target is the
  docker container `masterpos-tests-mssql` (localhost,14330); when Docker Desktop is unhealthy on
  this machine, run against the historical test DB instead:
  `$env:MASTERPOS_TEST_CONNECTION_STRING = 'Server=localhost\SQLEXPRESS;Database=MasterPOSTests;Integrated Security=True;TrustServerCertificate=True'`
  (state-dependent tests, e.g. voucher numbers, expect its accumulated data — do NOT drop it).
  **BUT (11/18/2026) that historical DB no longer matches this branch:** its `__EFMigrationsHistory`
  carries ~36 migrations from another line of work (`RemoveBusinessType`, `RemoveRestaurantAndHotel`,
  `AddBanquetModule`, product-variant/label ones…) that this tree doesn't have — `Companies.BusinessType`
  is gone from it, so fixture LOGIN 500s with `Invalid column name 'BusinessType'` and EVERY test fails
  before it starts. Use Docker when it's up, otherwise point `MASTERPOS_TEST_CONNECTION_STRING` at a
  FRESH database name (e.g. `MasterPOSTests_Apt`): the fixture baselines an empty DB from the current
  model — that is the supported path. Leave the historical DB itself alone (no drop/rebuild). The
  fixture is self-sufficient now: on a FRESH test DB it baselines exactly like MasterPOS.Migrator
  (EnsureCreated + record every migration + replay the trigger-only ones — the committed chain can't
  build from zero), it disables the Windows EventLog log provider (a non-elevated test host can't
  create its event source, so the first EF model warning used to kill fixture init for every test),
  it creates the database BEFORE the host boots (else the print-queue background service stops the
  host on the missing DB → cascading TestServer ObjectDisposed failures), and it sets the company up
  as BusinessType=Cafe (RequireFeature.Dining demands it; Trading403s DiningTable tests). Known
  pre-existing failures after the device-binding + master-guard changes: 13, ALL inside
  WIP-modified test files (inclusive-VAT expectations in SalesOrderTests, RolesAndUsers,
  payment-mode counts, audit log…) — DeviceBindingTests (device↔terminal lock),
  MastersProductTests (full-edit/delete freeze) and WarehouseGuardTests (warehouse freeze)
  are green. ReportsTests can fail with 500s/transaction timeouts when the live shop loads the
  shared SQLEXPRESS instance (same-instance contention, not code) — re-run it when quiet.
  **That 13 is now mechanically enforced (Phase 0, 11/20/2026):** run the suite with
  `--logger "trx;LogFileName=x.trx" --results-directory <dir>` then
  `backend\tests\check-known-failures.ps1 -TrxPath <dir>\x.trx`. It fails on ANY deviation —
  a failure not in its baseline list = regression; a listed failure that passes = the list is
  stale and must be tightened. Keep AGENTS.md's "13" and the script's `$KnownFailures` in sync.
  The same run gave the verified baseline: **13 failed / 139 passed / 152 total** (the +1 is
  `TenantAuditTests`).
- **Mass `ObjectDisposedException` cascade (seen 12/13/2026):** a run where ~115 tests fail with
  `Cannot access a disposed object. Object name: 'IServiceProvider'/'TestServer'` starting MID-suite
  means the collection fixture was torn down early — the FIRST non-baseline failure names the
  trigger (that run: a 500 on agent-enroll, during a second session's concurrent work on this box).
  The cascade itself is TRANSIENT (an immediate re-run was clean) BUT it crashes the dying classes'
  `Dispose()` cleanup, which leaves residue — e.g. `PrintAgentTests`' `ZZ agent`/`ZZ label` rows and
  marker `PrintJobs` in `MasterPOSTests*`, which then fail `Status_lists_only_live_agents` on the
  NEXT run as an apparent 14th failure. Remedy: delete the leftover rows
  (`Masters.DeviceBindings`/`[Print].[PrintAgentEnrollments]`/`PrintJobs` by the ZZ markers), re-run,
  and only then trust the classifier. Recognise it by the signature — do NOT add it to the baseline.
- **MSB3094 publish trap (11/24/2026):** `dotnet publish` FAILS on this machine with
  `MSB3094: "DestinationFiles" refers to 1 item(s), and "SourceFiles" refers to N` **whenever the
  publish OUTPUT path contains an apostrophe** — i.e. anything under `$env:TEMP`
  (`C:\Users\Arfad's\...`). It is NOT concurrency, NOT stale obj, NOT the code: the same project
  publishes clean to an apostrophe-free path (verified both ways with a minimal web project).
  MSBuild's Copy transform `'<PublishDir>\%(RelativePath)'` collapses when the path itself holds
  `'`. **Rule: always publish to a repo-local path** (`installer\stage`, `C:\MASTERPOS\.deploy\...`);
  `deploy\deploy-cloud.ps1` bakes this in. Symptom misdiagnosis cost ~1 hour — check the output
  path FIRST when MSB3094 appears.
- **Cloud deploy (11/24/2026):** `deploy\deploy-cloud.ps1` → the trial VPS (Ubuntu 24, 4 GB,
  `163.47.151.148`) — frontend+linux-x64 publish → strip Local config → tar/scp → atomic-ish swap
  (`app`/`app.prev`) → systemd restart → `/api/health` poll; ran **twice, DEPLOY_OK both times**.
  Same day: **certbot TLS** for `163.47.151.148.sslip.io` (auto-renew, HTTP 301 → HTTPS —
  certbot co-owns the nginx vhost, app deploys never touch it), **WAN agent QA 8/8 PASS**
  (`Temp\opencode\agent-vps-qa.ps1`: local tray → public TLS → lease → Success, offline recovery,
  revocation — over the real internet), and a **load smoke 4,339 req / 141.7 rps / 0 errors**
  (`Temp\opencode\load-cloud.js`). Full server layout, secrets locations, migrator/restore
  commands and the first-boot sequence: **`docs/CLOUD-RUNBOOK.md`** (no secrets in the repo —
  they live in `/etc/masterpos/api.env`, quoted so BOTH systemd and `bash source` can parse them;
  VPS sqlcmd over SSH needs `-d MasterPOS` and SQL piped via stdin — Windows ssh mangles nested
  double quotes in remote commands).
- **Branded-host tenant resolution (11/24/2026)** — the answer to "clients won't type an
  org code / same username in two clients must never cross": Cloud login now resolves the tenant
  from the request's **Host label FIRST** (`kathmanducafe.mpossoftware.com` → slug), so the
  login page hides the org field and shows "Signing in to {name}"; the username lookup stays
  scoped to the HOST's company (a forged host gains nothing — wrong-tenant creds don't match).
  Unknown label / bare IP / `www` / apex → **falls back to the org-field contract unchanged**
  (401 "Organisation code is required." — note the controller maps ALL AppExceptions to 401,
  not 400). `app-info` gained `org`/`orgName` (that's what drives the UI); OnPrem ignores hosts
  entirely (pinned: branded host still logs in username-only, app-info org stays null).
  Extract rules live in `CloudTenantResolver.ExtractLabel` (first dot-label, [a-z0-9-],
  ≤50, no leading/trailing hyphen, not all-digits, not `www`). Pinned by `HostLoginTests` (5)
  + `LoginOrgCodeTests`/`OnPremLoginTests`/`AppInfoModeTests` regressions — 15/15 targeted;
  OnPrem full leg exit 0; the Cloud leg's audit-timeout flag re-proven green in isolation
  (3rd time). **Verified live on the VPS**: branded app-info returns
  `org=vps-trial-traders`, a NO-ORG login over HTTPS returns 200 Admin, wrong password stays
  the vague 401, apex stays `org:null`. Adding a client hostname = DNS A record + one
  certbot line (runbook §"Branded per-client hostnames").
- **Auth rate limiting (11/24/2026):** `[EnableRateLimiting("auth")]` on login + agent-enroll —
  30 req / 15 s partitioned by the **LAST** `X-Forwarded-For` entry (nginx appends the real TCP
  peer, so prepending fakes can't dodge it); **no X-FF header → no limit** (TestServer suite +
  direct LAN untouched — that is the design, not an oversight). SDK naming trap: this SDK's
  factories are `RateLimitPartition.GetNoLimiter` / `GetFixedWindowLimiter` — NOT the
  `GetNoLimitPartition`/`GetFixedWindowPartition` most examples show (CS0117; the ref assembly is
  ground truth — probe it, don't trust memory). Verified live on the VPS: 30×401 → 5×429 → 200
  after the window; pinned by `AuthRateLimitTests`.
- **Both CI legs verified green locally (11/23–24/2026):** the suite passes with the SAME
  13-failure baseline under `DEPLOYMENT__MODE=Cloud` and unset (OnPrem) — last verified
  (11/24, post-branded-host) at **13 failed / 213 passed / 226 total, OnPrem classifier exit 0**
  (226 = Phase 3's agent test files + the 3e status test + `AuthRateLimitTests` +
  `HostLoginTests`, on top of the earlier 190; both legs re-verified after every slice). The
  Cloud leg that run showed 14 — the +1 being the audit-timeout contention signature,
  re-proven green in isolation on that exact code (3rd time). Run with
  `--blame-hang --blame-hang-timeout 8min` so a future stuck test NAMES itself instead of
  hanging the gate. Reproduce the Cloud leg with
  `$env:DEPLOYMENT__MODE='Cloud'` before pushing (unset it for OnPrem). The fixture INHERITS that
  variable — its login sends the org code in Cloud mode — and tests that pin ONE mode's contract
  boot their own host via `ApiTestFixture.CreateModeHost(mode)` (UseSetting outranks the env var).
  A run with many unexplained 500s on Sales/Reports tests that passes on re-run was CONCURRENT
  SESSION CONTENTION on the shared SQLEXPRESS (it also inflates wall-clock: 15-19 min vs ~1.5
  min quiet) — re-run when quiet before believing a regression. (11/24 live example:
  `ReportsTests.Sales_itemwise` flagged as a 500 on the Cloud leg, then 12/12 ReportsTests green
  in isolation on the SAME leg, then a clean full re-run — contention, proven not guessed.
  Recurred the same afternoon with `AuditTrailAttributionTests` + `ReportsTests` both flagged on
  one Cloud leg while the shop was busy — **13/13 green in isolation on that exact code**, with
  OnPrem's full leg exit 0 in the same gate: same verdict, two more data points. Full-leg
  exit-0 on BOTH legs was achieved earlier the same day (13/205/218 each).)
- **Tenant audit (Phase 0):** `backend/tests/MasterPOS.Tests/TenantAuditTests.cs` reflects over
  the EF model and fails if any table is reachable without crossing a `CompanyId`-carried row.
  It found exactly ONE real unscoped root today — `PendingPrintJob` — pinned in its
  `KnownUnscopedRoots` allowlist (the Phase 1 entity-sweep worklist). Both directions are
  checked, so a new unscoped entity fails CI and a fixed one must be removed from the list.
- **CI (Phase 0):** `.github/workflows/ci.yml` — API build with `-warnaserror`, `npx vite build`,
  full test suite against a throwaway mssql container (14330), in a 2x `Deployment:Mode`
  (OnPrem|Cloud) matrix, then the failure classifier. Since Phase 1 the legs genuinely differ
  (org-code login, tenant filter, print-drainer registration) and the fixture follows the leg's
  mode — the matrix exists so a change green in only one mode can never merge (roadmap §4.2
  rule 4); both legs verified green locally 11/23/2026 (see above). Note CI uses
  `npx vite build`, NOT `npm run build`, for the same
  reason installer\publish.ps1 does: the `tsc -b` baseline below still fails.
- **`Deployment:Mode` (Phase 0):** `appsettings.json` → `Deployment:Mode = OnPrem` (default),
  logged at boot in `Program.cs`. Phase 1/2 wired the readers: `ITenantResolver` (org-code
  login), `BackgroundPrintService` registration (drainer is OnPrem-only) and
  `IPrintDispatcher` (Win32 resolve vs cloud enqueue); `ILicenseSource` (subscription gate)
  follows in Phase 5.
- **Print queue tenancy (Phase 1, 11/20/2026):** `PendingPrintJob` was the ONE real
  cross-tenant root the audit found; it now carries `CompanyId`, stamped in
  `PrintJobService.EnqueueAsync` (the queue's only write path, only called from an
  authenticated request) — the client can neither omit nor choose it, and a caller with no
  `companyId` claim gets a 4xx `AppException` instead of a `Guid.Empty` owner that would be
  invisible to any tenant filter. Migration `20261120135225_AddPrintJobCompanyId` backfills
  existing rows to the install's single company, guarded by `COUNT(*)=1` so it REFUSES to
  guess an owner in a multi-company DB (verified both ways). **`BackgroundPrintService` and
  `PrintJobRetentionService` deliberately stay tenant-blind** — they have no HTTP context
  (`ICurrentUserContext` throws outside a request) and must drain every company's jobs;
  per-company pull arrives with the Phase 3 print agent. `TenantAuditTests.KnownUnscopedRoots`
  is now EMPTY — any new unscoped root fails the build. Tests: `PrintQueueTenancyTests`
  (3, note they use `Status=Success` because the fixture boots the real drainer, which would
  otherwise print a `Pending` job to a physical printer).
- **Global tenant query filter (Phase 1, 11/20/2026):** `MasterPosDbContext.OnModelCreating`
  reflects over the model and puts `HasQueryFilter(e => _tenantId == null || CompanyId == _tenantId)`
  on EVERY entity with a `CompanyId` (~70) — a query that forgets to scope itself still cannot
  read another company's rows, so the 662 manual `_currentUser.CompanyId` sites are now a second
  line of defence, not the only one. `_tenantId` comes from `ITenantProvider` (new, in
  Infrastructure — it can't see Application's `ICurrentUserContext`), injected as an OPTIONAL
  ctor arg so the 4 direct `new MasterPosDbContext(options)` call sites (Migrator, design-time,
  test schema prep, audit test) keep compiling and run UNSCOPED. Api implements it as
  `HttpContextTenantProvider`: **authenticated → claim, otherwise NULL (unscoped)** — the
  deliberate opposite of `ICurrentUserContext`, which throws outside a request. Null-unscoped is
  what keeps the print drainer/retention sweep (no HttpContext) and anonymous login/setup working.
  **EF rebinds the captured tenant per query — proven, not assumed:** `TenantQueryFilterTests`
  asserts two tenants on ONE shared cached model (`ReferenceEquals(dbA.Model, dbB.Model)`) each
  see only their own rows, so no `IModelCacheKeyFactory` is needed. Full suite after the filter:
  13 failed / 145 passed / 158 — classifier exit 0.
- **KNOWN GAP (the Phase 1 entity sweep, still open):** ~20 line/child entities have NO
  `CompanyId` (`OrderLine`, `OrderPayment`, `Attendance`, `LeaveRequest`, `EmployeeAdvance`,
  `JournalEntryLine`, `PurchaseInvoiceLine`, `ProductBom`, …) so the filter does NOT cover them —
  and services query them DIRECTLY as roots (`ReportService.cs:454` `_db.OrderLines`,
  `AttendanceService.cs:106`, `LookupServices.cs:263`). `TenantAuditTests` currently calls these
  "safe via parent" — that checks the FK graph, NOT query paths, so it is weaker than it sounds.
  Fix = give each its own `CompanyId` (roadmap Phase 1 entity sweep) or prove every access joins
  through a scoped parent. Do not treat the audit's green as proof these are isolated.
- **Org-code login / `ITenantResolver` (Phase 1, 11/20/2026):** the "which company?" answer for
  mobile/cloud (roadmap §4.5, decision D2). `Company.Slug` (migration `AddCompanySlug`, nullable +
  FILTERED unique index — a plain unique index would allow only ONE NULL and break every OnPrem
  install). `LoginRequest` gained an optional `Org`. `ITenantResolver` (Application/Auth) is
  selected BY MODE at startup in Program.cs: **OnPrem → `OnPremTenantResolver` returns null**
  (lookup stays username-only, byte-for-byte; field hidden, org ignored — pinned by
  `OnPremLoginTests`), **Cloud → `CloudTenantResolver` demands the org code** and resolves the
  slug, with the two §4.6 message rules: missing field = "Organisation code is required."
  (client bug, leaks nothing), unknown slug = **"Invalid username or password."** — byte-identical
  to a wrong password, never "company not found" (that difference is a tenant-existence oracle).
  AuthService scopes the username query by the resolved CompanyId and runs it under
  `IgnoreQueryFilters` — login RESOLVES the tenant, so it must not be pre-scoped by a stale token
  (pinned by `Cloud_login_ignores_a_stale_token_for_another_company`). Tests: `LoginOrgCodeTests`
  boots a SECOND host via `UseSetting("Deployment:Mode","Cloud")` — which is what proves the real
  Program.cs wiring, not just the resolver classes; its `ConnectionStrings:Default` reaches that
  host through UseSetting (same mechanism the fixture relies on). Cleanup deletes only company B's
  rows — the fixture company's audit rows are shared history, not litter.
  **Org-code UI (closed 11/22/2026):** `GET /api/app-info/version` now also
  returns `mode` ("OnPrem"|"Cloud", same key Program.cs forks on, anonymous);
  `LoginPage` fetches it pre-login and renders the **Organisation code** field
  only in Cloud mode (state starts OnPrem so the classic form paints
  immediately and a failed fetch can never hide the form), threading `org`
  through `AuthContext.login` → `POST /auth/login`. OnPrem posts the
  byte-for-byte `{ username, password }` payload it always has. Verified in a
  real browser all three ways: Cloud field+login, OnPrem no-field+login, and
  my-frontend-vs-old-backend (no `mode` field → OnPrem fallback) — pinned
  server-side by `AppInfoModeTests`.
- **Cloud onboarding (Phase 1, 11/21/2026):** `POST /api/onboarding`
  (`OnboardingController`) provisions an ADDITIONAL tenant on a Cloud host —
  the admin-only, repeatable counterpart to the one-shot setup wizard.
  Caller decision: **any authenticated Admin-role user** (the JWT already
  carries `ClaimTypes.Role`, unmapped, so `[Authorize(Roles = "Admin")]` needed
  no new claim). **TWO GATES:** role (403 for a non-Admin even when
  authenticated) + **Cloud-only** (403 on OnPrem, at the controller edge —
  Application stays mode-blind per §4.2; a second company on OnPrem would break
  AuthService's single-company username lookup, §4.6).
  `SetupService` was split: shared `CreateCompanyAsync(request, slug)` body used
  by BOTH `CompleteSetupAsync` and `OnboardCompanyAsync`, so a seed added to one
  reaches both. Slug rules: explicit onboarding slug = normalised (trim/lower)
  then VALIDATED `^[a-z0-9]+(-[a-z0-9]+)*$` 1-50 chars — rejected, never
  rewritten (the vendor chose it); wizard slug = **derived from CompanyName**
  (`DeriveSlug`) because a fresh Cloud DB runs the wizard first and a NULL slug
  would mean a tenant that cannot log in (Cloud login demands the org code).
  Setup/Onboarding share the wizard's defaults for what a provisioning caller
  doesn't know: all four module toggles on, VAT 13%, branch "Main Branch";
  PaymentModes/Printers null (lazy-seed / Phase 3 agent).
  Tests: `OnboardingTests` (6 — round-trip login with the returned org code is
  THE test, plus duplicate/malformed/lowercase slug, role 403, OnPrem 403) and
  `CloudSetupSlugTests` (1 — provisions its OWN throwaway DB via the fixture's
  now-public `EnsureSchemaAsync`, runs the wizard with no slug, logs in with the
  derived code, drops the DB in Dispose). **Cleanup-order hazard (bit us):**
  deleting `Auth.Roles` before `Auth.Users` violates `FK_Users_Roles_RoleId`;
  the terminated statement then cascades into a `FK_Roles_Companies` failure on
  the company delete — three assertions that HAD passed reported as failures in
  `Dispose`. Delete strictly child→parent: Audit* → Users → Role* → Roles →
  company rows → Company.
- **Background services mode-gated + interceptor confirmed (Phase 1, 11/22/2026):**
  the roadmap's last backend item. `BackgroundPrintService` (the in-process
  print drainer) is now registered in `Program.cs` **only when
  `Deployment:Mode != Cloud`** — Cloud is ENQUEUE-ONLY until the Phase 3 local
  print agent (roadmap §4's print row: "Enqueue only → local print agent
  pulls"), because the cloud server has no printers and `RawPrinter` is
  winspool P/Invoke (Windows-only): draining there would mark every tenant's
  slip Failed against a box that cannot print. OnPrem keeps the proven lane
  design byte-for-byte and needs no `GROUP BY CompanyId` because OnPrem is
  single-company BY CONSTRUCTION (wizard rejects a second, onboarding is
  Cloud-gated 403) — a tenant-blind drain cannot touch another tenant.
  `PrintJobRetentionService` stays registered in BOTH modes (pure-SQL
  age-based sweep, identical policy per company = no per-tenant decision to
  loop over; Pending jobs — the agent's future queue — are never touched).
  `AuditTrailInterceptor` "under load" confirmed behaviourally by
  `AuditTrailAttributionTests`: two principals (admin + a created cashier)
  fire overlapping category-creates in one `Task.WhenAll`, then every
  AuditTrail row must name ITS creator — a cross-contaminated row is the
  signature of a shared-mutable-state regression (the interceptor holds
  none: user read per-save from `IHttpContextAccessor`'s AsyncLocal,
  temp-keys in a `ConditionalWeakTable` keyed by the per-request context);
  the test also pins the NEWSEQUENTIALID temp-key patch (trail EntityId must
  equal the returned category id or the query finds 0 rows).
  `PrintDispatchModeTests` pins the registration fork itself (OnPrem host has
  the drainer, Cloud host doesn't, retention in both) — DI-composition
  assertions deliberately, NOT drain behaviour: a behavioural test would
  need a Pending row in the shared test DB where the fixture's live OnPrem
  drainer would try to print it to a real printer. The rule for any FUTURE
  `BackgroundService` (loop per active company / global-sweep / mode-gated,
  never `ICurrentUserContext` — it throws outside a request) is documented
  in `backend/README.md` §"Background services and tenancy", as the roadmap
  requires; `appsettings.json`'s `_comment_Deployment` updated (it claimed
  nothing read the key — the resolver and this gate both do).
- **Phase 2 slice — mode-aware fixture, print-free enqueue, health probe (11/23/2026):**
  - **The CI Cloud leg actually runs now.** It used to die in fixture init: the fixture's login
    sent no org code and `CloudTenantResolver` demands one (every test failed with a 401 at
    `ApiTestFixture.InitializeAsync`). The fixture now reads `Deployment:Mode`, and in Cloud mode
    ensures the fixture company HAS a slug before logging in (on an existing DB it derives one
    with the production `DeriveSlug` rule when the DB predates slug derivation — a NULL slug makes
    a company unloggable in Cloud mode at all), then logs in with it and exposes it as
    **`ApiTestFixture.FixtureOrg`** (null in OnPrem → login payload byte-for-byte unchanged).
    Tests that log in directly (`SetupAndAuthTests`, `RolesAndUsersTests`,
    `AuditTrailAttributionTests`) pass `fixture.FixtureOrg`; tests that PIN one mode's contract
    boot their own host via the new **`ApiTestFixture.CreateModeHost(mode)`** —
    `WebApplicationFactory.UseSetting` outranks the `DEPLOYMENT__MODE` env var (empirically
    verified; pinned by `AppInfoModeTests`). **Hazard that bit us:** the two slug-mutating tests
    (`LoginOrgCodeTests`, `OnboardingTests`) used to restore the fixture slug to NULL in Dispose —
    that would strand every later Cloud-mode login (they now save the original and restore it
    exactly). Reproduce the Cloud leg locally: `$env:DEPLOYMENT__MODE='Cloud'` (unset for OnPrem);
    the same 13-failure baseline applies to BOTH legs.
  - **Print-free cloud enqueue** — the roadmap's named `IPrintDispatcher` strategy (§4.2 rule 2),
    registered per mode in `Program.cs`: `LocalPrintDispatcher` (OnPrem = the old inline
    `RawPrinter` behaviour byte-for-byte) / `CloudEnqueueDispatcher` (no Win32 — stores the
    request for the Phase 3 shop-side agent, empty printer list, rejects >200-char names as a
    clean 400 instead of a deep SqlException). `PrintController` no longer touches `RawPrinter`
    directly. The tests are OS-agnostic ON PURPOSE: a Cloud enqueue of a printer name that exists
    nowhere returning 200 proves Resolve never ran on ANY OS (Windows would 400, Linux 500) —
    that is what lets them pass on the ubuntu CI legs. **No test exercises OnPrem Win32 paths**
    (none did before either): OnPrem+Linux isn't a deployment, and a Win32 call in a test would
    break both CI legs.
  - **`GET /api/health`** (roadmap Observability, "add one if missing"): anonymous and explicitly
    license-gate-exempt in `Program.cs` (a locked site must page as "locked", not "down"),
    200 `{status,database,mode,version}` backed by a real `ISetupService.GetStatusAsync`
    round-trip, 503 when SQL is unreachable (cause reduced to a stable enum — never leak
    internals to an anonymous caller). Version comes from the new shared
    **`ApiVersion.Current()`** (also used by `/api/app-info/version`, so the two can never
    disagree — the "orphan API" detection hook). Pinned by `HealthEndpointTests`, including the
    unreachable-database case (a Cloud-mode host with a dead connection string: no drainer is
    registered there, so it still boots — which is exactly why the probe must check SQL itself).
  - **Config split (roadmap Phase 2):** committed **`appsettings.Cloud.json`**, activated by
    `ASPNETCORE_ENVIRONMENT=Cloud` via the standard `appsettings.{Environment}.json` mechanism —
    `Deployment:Mode=Cloud`, cert/CORS empty (TLS at the reverse proxy, same-origin SPA), and
    `ConnectionStrings:Default` + `Jwt:SigningKey` shipped BLANK so a cloud install cannot boot
    with a committed credential. **`Program.cs` now treats blank/whitespace as missing** for both
    (it fell through to a cryptic first-query/first-login failure before — `??` only catches null,
    not `""`): connection string → `MASTERPOS_CONNECTION_STRING` fallback → clear boot throw;
    signing key → clear boot throw naming `Jwt__SigningKey`. OnPrem is byte-for-byte unaffected
    (real configs are non-blank; the `CHANGE_ME` placeholder still passes, as it must for tests).
    Pinned by `CloudConfigTemplateTests`: template contents (copied to build output, Mode=Cloud,
    secrets/cert/CORS empty) + the blank-key boot refusal. Documented in `backend/README.md`
    §"Cloud configuration".
- **Phase 3 slice 3a — agent protocol backend (11/23/2026):** spec first, as the roadmap
  demands → **`docs/PRINT-AGENT-PROTOCOL.md`** (answers **D3: agent LONG-POLL, not WebSocket**
  — same latency at the counter, no proxy/auth/connection-state complexity, protocol stays
  WS-upgradable; plus identity, lease, resumability, routing, 5-slice plan 3a–3e). Shipped:
  - **Schema** (migration `20261123150843_AddPrintAgentLease`, all additive): `PrintJobs`
    +`BranchId`/`LeasedBy`/`LeasedUntilUtc` + index `(CompanyId,Status,CreatedAtUtc)`;
    new table `Print.PrintAgentEnrollments` (one-time code = SHA-256 hash, 24 h, single-use);
    `DeviceBindings` +`LastSeenUtc`/`AgentVersion`; `PrintJobStatus.Leased = 4` (the column is
    `HasConversion<string>()` — the lease SQL uses `'Pending'`/`'Leased'` LITERALS, not ints).
    **Applied to `MasterPOSTests_Apt` only — still PENDING on live `MasterPOS`** (apply before
    any deploy that touches the queue; the live-DB hazard below is why it wasn't applied there:
    `dotnet ef database update` resolves `appsettings.Local.json` (loaded LAST in Program.cs,
    highest priority) → the LIVE connection string; instead use
    `dotnet ef migrations script <last-applied> <new> --output x.sql` + `sqlcmd -i` with
    `SET QUOTED_IDENTIFIER ON;` first).
  - **Protocol:** `PrintAgentService` (Application) = enroll/long-poll lease/ack. The lease is
    TWO statements, not read-then-write: `SELECT TOP(n) … WITH (UPDLOCK, READPAST)` picks
    candidates (concurrent pollers get disjoint rows), then ONE guarded
    `UPDATE … WHERE Status='Pending' OR expired-Leased` claims (the guard is the real
    correctness backstop — two agents can never both hold a job). Lease = 120 s > worst-case
    print (5×15 s), so reclaim-while-printing is ruled out by arithmetic. Ack is idempotent for
    its owner, 409 for anyone else. `BranchId` stamped at enqueue from the Printers master's
    `ConnectionInfo` (the frontend sends exactly that — verified `resolveWindowsPrinter`);
    0 or 2+ owner branches → NULL = branch-agnostic (v1 limitation, printerId upgrade path
    documented in the protocol §7).
  - **Identity:** Admin mints a code (`POST /api/print/agent/enroll-codes`) → anonymous exchange
    (`POST /api/print/agent/enroll`, uniform 401 for unknown/consumed/expired — no code oracle)
    → device-scoped JWT (`sub`=DeviceBinding.Id, companyId/branchId/deviceId, `role=Agent`,
    **`typ=agent`**, 365 d) + upsert of the `DeviceBindings` row (`Agent: {name}` in
    Settings → Terminals; release there = per-request kill switch, 401 on next poll/ack).
    **`AgentTokenGuardFilter`** (global MVC filter, `[AllowAgentToken]` opt-out — only
    `PrintAgentController`) keeps `typ=agent` tokens off EVERY user endpoint: a valid
    signature over the same key would otherwise pass plain `[Authorize]`.
  - **`PrintJobs:Mode = LocalQueue | CloudRelay`** — resolved ONCE to a `PrintQueueMode`
    singleton (Cloud hard-overrides; invalid value = boot throw). Drainer registers iff
    LocalQueue; `PrintQueueRecoveryService` (one-shot boot reset) iff CloudRelay; agent lease
    409s on LocalQueue — both gates read the same instance. OnPrem default unchanged.
  - **GOTCHAS that cost hours (all now pinned by tests):** (1) raw SQL schema `Print.` must be
    bracketed `[Print].` — PRINT is a T-SQL keyword, unquoted it parses as the PRINT statement
    ("Incorrect syntax near 'Print'") and failed EVERY test via Dispose. (2) EF
    `ExecuteSqlInterpolated` substitutes each hole as `@pN`: text between two holes
    (`{_marker}-{id:N}`) becomes SQL SUBTRACTION (nvarchar−uniqueidentifier error), and a hole
    inside `'quotes'` embeds the literal "@pN" — concatenate in C#, pass ONE hole per value.
    (3) The **AuditTrailInterceptor** audits EVERY non-ignored SaveChanges: the agent heartbeat
    stamping `DeviceBindings` through the change tracker stamped `ModifiedByUserId` with the
    agent's `sub` (a binding id, not a user id) → `FK_AuditTrail_Users` violation → 500 on
    every poll — and would have written an audit row per poll anyway. The heartbeat is now raw
    SQL (outside the trail by design); `PendingPrintJob` was already in `IgnoredTypes`, so acks
    never audited. (4) On the OnPrem leg the fixture's drainer STEALS any row seeded `Pending`
    within ~300 ms (tenant-blind `FetchBatch`) — shared-DB agent tests seed `Leased`+expired
    (drainer-invisible); the `Pending` path is proven on a throwaway DB in
    `PrintAgentFlowTests` (order → queue → lease → ack, full chain).
  - **Slice 3c — the agent app (11/23/2026):** two projects, both in `MasterPOS.sln`:
    **`MasterPOS.PrintAgent.Core`** (net8.0 — the test project references it, so BOTH CI legs
    compile and run its tests) with `AgentConfig`/`DedupStore`/`PrintAgentApiClient`/
    `AgentEngine`/`IPrintSink`+`RawPrinterSink`/`AgentVersion`, and the **`MasterPOS.PrintAgent`**
    WinForms tray shell (program/tray/enrollment wizard, `EnableWindowsTargeting` so it can
    compile off-Windows). The engine mirrors the drainer (lanes, 15 s/copy, dedup-before-print,
    ack-retry) with EVERYTHING injectable — tests drive it against a scripted fake
    (`PrintAgentCoreTests`, 11) and against the REAL server through the real client
    (`PrintAgentWireTests`, 2: wire shapes, revocation/409/bad-code outcome mapping). Gates:
    solution build 0 errors; both legs 13/204/217 classifier exit 0. **The one real bug this
    surfaced is in the traps bullet below (inline-loop async) — fix = `Task.Run` in tests.**
  - **Slice 3d — installer (11/24/2026):** `publish.ps1` stages the agent (`stage\agent\`,
    self-contained; step 5/6 — full run exit 0); `MasterPOS.iss` adds `[Files]` → `{app}\agent`,
    an **unchecked `agent` task** gating an optional server-URL/enrollment-code page
    (`ShouldSkipPage` — normal installs never see it), `{code:GetAgentParams}` → provision
    `-Agent -AgentServerUrl … -AgentEnrollmentCode …`, a Start-menu launcher, and
    `[UninstallDelete]` of `%ProgramData%\MasterPOS\PrintAgent`. `provision.ps1` writes
    `agentsettings.json` AT THE TRAY'S DEFAULT PATH (`%ProgramData%\MasterPOS\PrintAgent` —
    mismatching it would leave the wizard seeing no config), preserves token/deviceId on
    upgrade, exchanges the code best-effort (failure = log, the tray wizard retries), registers
    the "MasterPOS Print Agent" logon task (watchdog's battery fix); `uninstall.ps1` stops the
    agent + drops the task. Verified: PS 5.1 `ParseFile` 0 errors (BOMs intact, additions ASCII),
    **ISCC compiles** (quote trap: a `Parameters` string must END `"{code:…}"` — a trailing `""`
    is an unclosed escaped quote and ISCC says "Mismatched or misplaced quotes"), staged exe
    boots to the Enrollment wizard. **NEVER run `provision.ps1` on this dev machine to
    "test" it** — it would overwrite the real watchdog task/firewall/cert (AGENTS.md's
    installer rule); elevated provision runs during installer QA on a test PC (3e).
  - **Slice 3e — admin UI + live QA (11/24/2026):** `GET /api/print/agent/status` (Admin;
  90 s heartbeat window → `Online`; agent tokens 403, revoked drop out) + the Settings →
  Terminals **"Print agents" card** (online dot / last-seen / version, 30 s refresh, one-time
  code minted straight into the banner — `frontend/src/api/printAgent.ts`). Agent gained
  `--config <path>` (second instance on one machine: own config AND dedup file via
  `AgentConfig.LoadedPath`). **The roadmap's live QA matrix ran 16/16 PASS** via the harness
  `Temp\opencode\agent-qa.ps1`: fresh DB → migrator → Cloud API on :5299 → wizard → org login →
  mint → enroll → STAGED tray agent → enqueue → lease → **real Xprinter XP-80 → Success**, plus
  offline-agent Pending→restart→Success, two-agents-one-printer, revocation, live status. Human
  check left: XP-80 holds exactly ONE slip each of QA1/QA2/QA3. **Two harness traps pinned:**
  (1) **PS 5.1 `$env:X = ''` does NOT create the variable** (empty env vars silently never
  materialize — my `Server__HttpsUrl=''` override never existed and Kestrel died loading a pfx
  from stage; configure a disposable staged `appsettings.json` instead of empty env overrides);
  (2) **a direct `dotnet publish -o stage\api` LEAKS the source tree's `appsettings.Local.json`
  into stage** — and Program loads it ABOVE env vars, so it silently outranks every override
  (same class of trap as the live-DB hazard); always publish via `installer\publish.ps1`, which
  strips Local/Development/Cloud.
  - **Tests:** `PrintAgentTests` (13: claims/uniform-401/guard both ways/scoping/atomic
    two-agent/expiry reclaim/ack ownership+idempotency/revocation/409+DI/CloudRelay/branch
    stamping/empty-hold) + `PrintAgentFlowTests` (1, fresh DB e2e) = 14. Both CI legs verified
    green after the slice (see the both-legs note above; total is now 204 tests).
  - **Slice 3b — shared printing lib (11/23/2026):** `RawPrinter.cs` + `EsccPos.cs` moved
    verbatim to the new **`backend/src/MasterPOS.Printing`** project (namespace
    `MasterPOS.Printing`), plus the buzzer decode helpers extracted from
    `BackgroundPrintService` into `Buzzer.Resolve` (same bytes, same defaults) — so the Phase 3
    agent can produce byte-identical output. Plain `net8.0` on purpose: the P/Invoke
    declarations compile on ubuntu CI and only fail at RUNTIME, which is exactly the Cloud-path
    property (nothing may CALL RawPrinter there, everything must still BUILD). Api references it;
    added to `MasterPOS.sln`; the publish output picks the DLL up automatically (it matches the
    `MasterPOS.*.dll` deploy-set pattern). The full suite staying green IS the byte-for-byte
    proof for the OnPrem drainer path.
- **Test-infra traps from the Phase 3 session (11/23/2026) — all pinned:** (1) **THE inline-loop
  async trap (cost hours):** a test that calls `engine.RunAsync(...)` directly when the fake API
  and injected delay complete SYNCHRONOUSLY never yields — the loop spins on the calling thread,
  the method never returns its task, and the test's own `WaitAsync` bounds are never reached:
  CPU pegged at 100%, every other test starved, suite "crawls then seizes". The production shell
  runs the engine via `Task.Run`; tests must too (fixed in `PrintAgentCoreTests` — total runtime
  went 15 min+ hang → **236 ms**). Rule: any loop whose awaits can complete synchronously MUST
  be offloaded before awaiting it in a test. (2) **Finding a hang:** `dotnet test --blame-hang
  --blame-hang-timeout 90s` aborts and names the exact running test (+ optional dump) — far
  better than log spelunking; note `Select-Object -Last N` on test output BUFFERS until
  completion, so a hung run looks silent. (3) **EF console logging** (`console;verbosity=normal`)
  prints EVERY query incl. giant parameter lists — 46k+ lines/run; it distorts timing
  measurements (the instrumented run was slow partly from its own logging). (4) An intermittent
  **25-second stall on heavier queries** with fast 3 ms queries around it, no blockers in
  `sys.dm_exec_requests`, and no foreign load = shared-SQLEXPRESS resource contention (the live
  shop's DBs share the instance) — the signature behind `AuditTrailAttributionTests`'s sporadic
  `Execution Timeout Expired` (30 s command timeout) and the classic "re-run when quiet" rule
  from this file. Diagnose with: slow-query scan of the test log
  (`Executed DbCommand \((\d{4,})ms\)`) + wait stats + blocking query — before suspecting code.
  (5) **A test that TIMES OUT can die mid-`Dispose`** and leave the SHARED test DB poisoned for
  the NEXT run: seen live when a 30 s SQL timeout killed `OnboardingTests.Dispose` halfway — the
  fixture company's Slug stayed at the test's temporary value (its restore statement never ran)
  and its throwaway tenant lingered, so the next Cloud leg 401'd on fixture logins and looked
  like an auth regression. Before believing a batch of fresh 401s/500s, run
  `SELECT Name, Slug FROM Core.Companies` on the test DB: expect exactly ONE row,
  `Automated Test Traders` / `automated-test-traders`; restore it and replay the failing test
  class's `Dispose` SQL by hand (OnboardingTests has the child→parent statement list).
- **SQL memory-grant starvation masquerading as "contention" (11/25/2026) — FIXED + pinned:**
  the long-blamed "shared-SQLEXPRESS contention" signature (sporadic 30–120 s `Execution Timeout
  Expired` on HEAVY tests — `OnboardingTests.Dispose()`'s DELETE batch, AuditTrailAttribution,
  voucher previews — while fast 3 ms queries run fine around them, no blockers in
  `sys.dm_exec_requests`) was caught red-handed on a deterministic single-test repro
  (`--filter` + a ~1 s sampler): the request sits `RESOURCE_SEMAPHORE` with
  `granted_memory_kb=NULL, requested=7056 KB` while **`DBCC MEMORYSTATUS` shows
  `Process physical memory low = 1`** and `Target Committed` clamped to `Current` (~280 MB) →
  zero workspace → even a 7 MB grant queues past SqlClient's 30 s command timeout → the test
  dies in its own teardown (assertions had PASSED). Chain: this 7.8 GB box accumulates
  dev/harness RAM over days → a test window (build transient + testhost ≈ 650 MB) dips
  Available below ~900 MB → Windows trims SQL's working set → low flag flips → grants deferred.
  The same batch ran in **2 ms standalone** and the flag clears at idle — which is why it
  always "passed when quiet" and failed when not (9/9 deterministic failures once the box
  crossed the line; earlier green gates ran on a fresher box).
  **FIX (dynamic, no restart): `sp_configure 'min server memory (MB)', 1024` + RECONFIGURE** —
  the low-mode clamp cannot drag Target below `min`, so workspace (and grants) survive the
  low-memory signal; canary went FAIL→PASS on the spot. Kept (SQL should hold ~1 GB when
  busy anyway; box has 7.8 GB). Run pattern that keeps the box under the flip line:
  `dotnet build backend/tests/MasterPOS.Tests` FIRST, then `dotnet test --no-build` (the
  MSBuild/Roslyn transient is gone by the time queries run) + `DOTNET_GCServer=0`
  (smaller testhost). **Diagnose, don't guess:** per-tick `DBCC MEMORYSTATUS` (flags +
  Target/Current) + `sys.dm_exec_query_memory_grants` + `\Memory\Available MBytes` during a
  single-test repro — NOT full runs. sqlcmd traps hit en route: `-i`+`-Q` and `-W`+`-y` are
  mutually exclusive; an invalid column/object name aborts the WHOLE ad-hoc batch (later
  statements silently never run); `dm_exec_query_statistics_xml` is a TVF (CROSS APPLY only);
  `dm_os_waiting_tasks` has `wait_duration_ms` (not `wait_time_ms`).
- **Entity sweep — all 24 child tables now tenant-keyed (Phase 1, 11/20-21/2026):**
  the roadmap's "12 entities" was stale; the model says **24** (probe-derived, not
  hand-listed): Attendance, EmployeeAdvance, EmployeeAdvanceRecovery, JournalEntryLine,
  KotPrintLog, LeaveRequest, OfferProduct, OfferProductGroup, OpeningStockLine, OrderLine,
  OrderPayment, PayrollRunLine, ProductBom, ProductUnitConversion, PurchaseInvoiceLine,
  PurchaseReturnLine, RoleBillingPolicy, RolePermission, RoomTypeAmenity, SalesReturnLine,
  ShiftSegment, StockAdjustmentLine, StockSettlementLine, StockTransferLine. 13 of them
  switched base `AuditableEntity` → `CompanyOwnedEntity`; the 11 with no base class got an
  explicit `CompanyId` property (switching base would hide their own `Id` → CS0108).
  Indexes come from ONE convention, `EnsureCompanyIdIndexes` in `OnModelCreating` (skips
  any entity already leading an index with CompanyId) — not 24 config edits, so a future
  entity cannot forget one.
  **New rows:** `MasterPosDbContext.SaveChanges/SaveChangesAsync` overrides stamp CompanyId
  centrally — tracked parent first (makes anonymous setup/login work), else the context
  tenant, else THROW (an invisible row is worse than a failed save). NOT ~40 insert sites.
  **History:** migration `20261120193611_AddChildEntityCompanyTenancy` backfills from the
  parent, hand-written from the real EF model (three probe picks corrected: ProductBom →
  FinishedProductId, OfferProduct/OfferProductGroup → DiscountOffer).
  **TRIGGER HAZARD (bit us):** `Sales.trg_OrderLines_BlockChangesOnClosed` and
  `trg_SalesReturnLines_Immutable` do `ROLLBACK TRANSACTION`, which rolled the whole
  migration back on first attempt. The backfill now disables those three guards inside
  TRY/CATCH and re-enables them on BOTH paths — trigger bodies never modified. If you add
  a backfill that writes to a Sales table, expect the same fight.
  **sqlcmd HAZARD:** running migration-shaped SQL via `sqlcmd -Q/-i` needs
  `SET QUOTED_IDENTIFIER ON;` first or error 1934 fires against filtered indexes
  (`IX_Companies_Slug` is filtered).
  Tests: `TenantOwnershipInvariantTests` (model coverage + ZERO Guid.Empty owners across
  every CompanyId table) and `TenantAuditTests` — both must stay green. Full suite after
  the sweep: **13 failed / 154 passed / 167** — classifier exit 0.
- Frontend: `cd frontend; npm run build` (vite → `frontend/dist`).
  **Do NOT re-enable CSS minification** (`cssMinify` must stay `false` in
  `vite.config.ts`): Vite 8's default CSS minifier rewrites
  `@media (max-width: 760px)` into the range-syntax `@media (width<=760px)`,
  which only Chrome 104+/Safari 16.4+ understand. Older Android WebViews on
  the LAN silently drop those rules → the app renders the full desktop layout
  on a phone (POS two-pane, no hamburger) = "not responsive". Classic
  max-width syntax works everywhere the viewport meta is respected.
- Known pre-existing, unchanged: `tsc -b` errors in BankReconciliationTab /
  LedgerAccountBrowser / PartyReconciliationTab / AdvancesTab / EmployeesTab.

## Client installer (MasterPOS-Setup.exe)
- Build: `cd installer; .\publish.ps1` then compile `installer\MasterPOS.iss`
  with ISCC (Inno Setup 6). Output: `installer\Output\MasterPOS-Setup.exe`.
- `publish.ps1` uses `npx vite build` (NOT `npm run build` — the `tsc -b`
  baseline fails), copies dist into API `wwwroot`, publishes API + Migrator
  self-contained `win-x64` into `installer\stage\,` plus `tools\*` and the
  config guide. The `.iss` bundles `stage\api`, `stage\migrator`,
  `stage\tools`, `stage\CONFIGURATION-GUIDE.md` into `C:\MasterPOS`.
- **Encoding gotcha (bit us once):** Windows PowerShell 5.1 decodes BOM-less
  UTF-8 scripts as the local ANSI codepage, so any non-ASCII byte (em-dash
  `—`, smart quotes) in a `.ps1`/`.iss` can mangle the tokenizer and fail
  with "string is missing the terminator" even though the text looks fine.
  Solutions: keep these files pure ASCII (em-dashes replaced by `--`) AND
  save them UTF-8 with BOM. Verify with
  `[System.Management.Automation.Language.Parser]::ParseFile(...)` before
  shipping. The bug also fooled a quick `ParseInput` check because decoding
  the bytes manually hides it — always test with `ParseFile` on the actual
  staged bytes.
- **Cert SAN gotcha (bit us on the client):** do NOT generate the HTTPS cert
  SAN with `2.5.29.17={text}ip=<ip>` — CertEnroll rejects the `ip=` sub-entry
  on current Windows ("The parameter is incorrect. 0x80070057", both Win10
  22H2 and Win11). `provision.ps1` uses `-DnsName` instead, emitting LAN IPs
  as dNSName entries (matches the verified production `masterpos-lan.pfx`).
- Install-time `provision.ps1` (no Windows Service): generates
  `masterpos-lan.pfx` (SANs = LAN IPs + hostname + localhost, only when
  changed), writes `appsettings.Local.json` (conn string, random JWT key,
  LAN `Server:Url`/`HttpsUrl`, CORS per LAN IP, PrintJobs, Backups), opens
  Firewall 5285/443, registers ONE hidden logon task "MasterPOS API
  Watchdog" + Startup-folder vbs. Watchdog (`watchdog.ps1`) is a mutex-
  guarded loop (`Global\MasterPOS_Watchdog`) that restarts the API; no
  2-minute task (cmd flashes). `maintenance.flag` pauses the watchdog while
  the installer replaces files; `start-watchdog.ps1` clears it and launches.
- Client must pre-install SQL Server Express (installer auto-detects the
  instance and pre-fills the connection string; it never bundles SQL).
- Upgrades = re-run the installer (idempotent; reuses JWT key + cert
  password so terminals stay signed in, cert SANs refresh when IPs change).
- **Stale-browser gotcha (bit us twice on client QA):** after an upgrade the
  app is only fixed in browsers that RELOAD. Tabs open across the upgrade keep
  running the old JS in memory — a "fix shipped but still broken" report with
  a working fresh-browser is a stale tab, not a regression. The SW is
  network-first for HTML so a plain reload works; no cache-busting needed.
  Decisive check when a client looks stuck: load
  `http://<server>:5285/assets/index-<current-hash>.js` — 404 means an OLD
  orphan API still holds 5285 serving the old `wwwroot` (reboot the client to
  clear orphans; the Startup watchdog then launches the fresh API).
- **Partial-DLL-copy gotcha (bit us on the live API, 9/27):** a hot-patch
  deploy that copies ONLY `MasterPOS.Api.dll` murders the queue with a
  `System.MissingMethodException` 500s on `/api/print` — the Slip's new
  `PendingPrintJob.QrPayload` setter lives in `MasterPOS.Domain.dll`, which
  the running process still has from before. When code in Domain/Application/
  Infrastructure changes, copy the WHOLE `MasterPOS.*.dll` set from
  `backend/src/MasterPOS.Api/bin/Production/net8.0/` (+ any new package DLLs,
  e.g. `QRCoder.dll`) down to `C:\apibuild17`, then restart. Also: the print
  queue binds JSON as `qrPayload` — `qr` was once sent by the frontend and
  silently bound to nothing, so the slip printed QR-free (System.Text.Json
  case-insensitivity does NOT map `qr` → `QrPayload`).
- **Canteen slip cut short ("TOTAL" printed at the TOP of the next token,
  12/13/2026):** the cutter blade sits further below the print head than
  `PrintJobs:FeedLinesBeforeCut` feeds, so the blade severs the last ~3 rows
  of every slip — they stay on the roll and come out at the head of the NEXT
  one (each torn piece = the previous slip's tail + the blank feed + this
  slip minus its own tail; `EsccPos.Compose`'s cut comment documents the
  failure mode). The shared template ships **2** (right for restaurant
  printers); the Seto Line canteen counter needs ~6+. Fix on a live box:
  `tools\set-print-feed.ps1 [-FeedLines 8]` — writes the value into
  `appsettings.Local.json` (outranks the shipped file, so a reinstall keeps
  it) and restarts the API. New installs get it from
  `MasterPOS-Canteen.iss`'s `-FeedLines 8` → `provision.ps1`; the old
  "hand-edit `stage\api\appsettings.json`" rebuild step is GONE, because
  that manual edit was exactly what drifted. Verify with a test slip: the
  closing `====` must be the LAST printed row.
- Never run the installer on this dev machine (it would stop/repoint the
  live API on 5285/443).

## THE format of a live deploy (order matters — p1)

**USER RULE (11/24/2026): every requested change ships to BOTH targets** — after each change
run `powershell -File deploy\deploy-local.ps1` (local 5285) **and**
`powershell -File deploy\deploy-cloud.ps1` (VPS). Both scripts encode the steps below and end
with a health check + an SPA-hash match against the fresh dist (a mismatch = stale frontend,
which the manual steps exist to prevent).
**UPDATE (12/13/2026): the trial VPS at 163.47.151.148 EXPIRED and was reclaimed by the
provider** (its SSH host key changed and `/api/health` 404s — do NOT trust the old
`known_hosts` entry or attempt `deploy-cloud.ps1` against that IP). **Ship LOCAL only**
(`deploy-local.ps1`) until a new cloud target exists; `docs/CLOUD-RUNBOOK.md` describes the
old box and will need re-baselining when cloud returns. The manual sequence below remains the reference for
when a script can't be used.

**UPDATE (12/15/2026): a second LOCAL instance now serves the HOTEL edition on port 5286**
(`C:\apibuild-hotel` — see "Ports & processes"). Every change that must reach the hotel UI
ships there too: run `powershell -File deploy\deploy-hotel-local.ps1` ALONGSIDE
`deploy-local.ps1`. The two scripts are path-scoped and never stop each other's process.

**Deploy-swap trap pinned (11/24/2026):** the cloud swap replaces the whole
`/opt/masterpos/app` tree, and RUNTIME state lives inside it — `Data/product-images`
(uploaded product pictures) and `license.dat` are not in the tar. The first swap version let
the next deploy's `rm -rf app.prev` destroy them: **42 pictures the trial tenant had uploaded
were wiped** (DB `ImagePath` rows kept, files gone, unrecoverable — the user had to re-upload).
`deploy-cloud.ps1` now copies `Data/` + `license.dat` into `app.new/` BEFORE the swap (copy,
not move, so `app.prev` keeps its own copy for rollback). Any future runtime file written under
the app dir MUST be added to that carry-over list. Local deploy is unaffected (robocopy never
deletes destination files).

The `dotnet publish` output at `C:\MASTERPOS\.publish-temp` contains a **stale**
`wwwroot` carried over from `backend/src/MasterPOS.Api/wwwroot`. If you robocopy
that folder onto the live app as-is, it **overwrites the new frontend** with an
old build (symptom this caused once: SPA redirected `/pos` → `/dashboard`).
Always deploy **in this order**:

1. Stop the live API first (its own DLLs are locked while running):
   `Stop-Process -Name MasterPOS.Api -Force`
2. Publish: `dotnet publish backend/src/MasterPOS.Api/MasterPOS.Api.csproj -c Production -r win-x64 --self-contained true -o C:\MASTERPOS\.publish-temp`
3. robocopy to `C:\apibuild17` **excluding wwwroot, Migrations, Pages,
   ViewModels, Properties, DataLogs, `*.pubxml`, and all `appsettings*.json`**.
4. **Do NOT overwrite `C:\apibuild17\appsettings.json`.** The live file holds
   this site's real values (notably `Server:CertPassword = MasterPOS2026!` for
   the `masterpos-lan.pfx`); the repo's committed copy is a template whose
   `Server:CertPassword` is empty. Copying repo → live (the old step 4) wiped
   the cert password and HTTPS/443 could not bind. Only seed the live file from
   the repo when it is missing:
   `if (-not (Test-Path C:\apibuild17\appsettings.json)) { Copy-Item backend/src/MasterPOS.Api/appsettings.json C:\apibuild17\appsettings.json }`.
   Keep the live `Cors:AllowedOrigins`, `Server:Url`/`HttpsUrl`/`CertPath`/
   `CertPassword` and `PrintJobs` as-is. Never overwrite the pfx
   (`C:\apibuild17\masterpos-lan.pfx`, regenerated in place when the cert or
   server IP changes). The robocopy in step 3 already excludes all
   `appsettings*.json`, so the live config survives a publish by default.
5. Fresh frontend **last**: `robocopy frontend\dist C:\apibuild17\wwwroot /E`
6. Prune `C:\apibuild17\wwwroot\assets\*` that are **not present in
   `frontend\dist\assets`** (compare against the freshly built dist, not just
   `index.html` — lazy/dynamic chunks are not named in `index.html`). Stale
   hashed assets accumulate otherwise.
7. Start: `Start-Process C:\apibuild17\MasterPOS.Api.exe -WorkingDirectory C:\apibuild17`
   with only `ASPNETCORE_ENVIRONMENT=Production` — do NOT set `ASPNETCORE_URLS`;
   `Server:Url = http://0.0.0.0:5285` in appsettings drives the bind (LAN-reachable).
   Logs: `C:\apibuild17\api-out.log` / `api-err.log`.
   **Schema ships outside these steps:** when a release adds a migration, apply it to the live
   `MasterPOS` DB BEFORE starting the new build — `dotnet ef database update --project
   backend/src/MasterPOS.Infrastructure --startup-project backend/src/MasterPOS.Api` (the
   11/18 `AddAppointments` was applied this way; an old binary on a new schema is fine for
   additive tables, a new binary on a missing table is not).
   **Lived experience (11/22/2026):** the three 11/20 Phase-1 migrations (`AddPrintJobCompanyId`,
   `AddCompanySlug`, `AddChildEntityCompanyTenancy`) were still pending on the live `MasterPOS` DB —
   the new build then died at boot with `Invalid column name 'CompanyId'` (`BackgroundPrintService` →
   `PrintJobService.ResetInFlightAsync`; host stops = 5285 down, and `api-err.log` shows only the SQL,
   no crash banner). `dotnet ef migrations list` shows `(Pending)`; `database update` applied all three
   cleanly. If 5285 is down after a deploy, check pending migrations FIRST.

Self-healing watchdog (restarting the API behind the scheduler's back is fine,
but do NOT leave it down): `C:\apibuild17\watchdog-api.ps1` checks that something
answers on `http://127.0.0.1:5285/` and (re)starts `MasterPOS.Api.exe` if not. It
runs from a scheduled task **"MasterPOS API Watchdog"** every 2 minutes and from
`MasterPOS-API.cmd` in the user's Startup folder (so a plain restart comes back
without waiting for the poller). The API can silently die with no crash trace
(happened once mid-day when nothing was listening on 5285 and the SPA/LAN went
down with it); now it self-heals. The watchdog also logs to
`C:\apibuild17\watchdog.log`.

**The deploy race (hit 12/10/2026):** the old note here said stopping the API
   and republishing was "fine — the scheduler just starts it again if needed" —
   that is WRONG: the watchdog can restart the API while robocopy is still
   writing, locking the DLLs (robocopy **exit 11**, a half-copied
   `C:\apibuild17` that boots but runs mixed old/new code).
   `deploy\deploy-local.ps1` now holds the watchdog's OWN
   `Global\MasterPOS_Watchdog` mutex for steps 2-8 — `watchdog-api.ps1` takes
   that mutex before doing anything, so it parks for the copy and, because
   mutex ownership dies with the deploy process, a crashed deploy can never
   leave the watchdog switched off (it resumes on its next run).

Why appsettings is special: the site's real values live in
`C:\apibuild17\appsettings.json` (committed appsettings.json in the repo is a
template with `_comment_*` keys), so it must be copied explicitly, never
overwritten by a publish.

## Ports & processes
- Live API: `C:\apibuild17` → 5285 (HTTP) + 443 (HTTPS, same process), both
  LAN-bound (0.0.0.0). Phones use `http://<server-ip>:5285`; HTTPS
  `https://<server-ip>` exists so Android Chrome can offer the PWA install
  prompt (SW/manifest need HTTPS). Cert: self-signed `masterpos-lan.pfx` in
  `C:\apibuild17` (SANs = each LAN IP + hostname), served via
  `Server:HttpsUrl`/`Server:CertPath`/`Server:CertPassword` in appsettings.
  **If the server's LAN IP changes, regenerate the pfx with the new IP as a
  SAN and update CORS.** Test firewall rules: `MasterPOS API 5285` +
  `MasterPOS HTTPS 443`.
- **HOTEL instance (second process, same box, added 12/15/2026):**
  `C:\apibuild-hotel` → **5286** HTTP only (443 stays with 5285). Fresh QA
  database **`MasterPOS_HotelTest`** (since 12/17/2026 — created empty,
  baselined by the Migrator with all 88 migrations, so a tester starts at
  the setup wizard with everything to build; the restaurant instance keeps
  the original `MasterPOS` data untouched — switching back is one line in
  `C:\apibuild-hotel\appsettings.Local.json` + a restart). **Hotel edition**
  frontend (`npx vite build --mode hotel`). Its
  `appsettings.json` is the live POS config with three changes:
  `Server:Url`→5286, `Server:HttpsUrl` blank (else it fights 443 for the
  cert bind), and **`PrintJobs:Mode = CloudRelay` — MUST stay CloudRelay**:
  the local drainer's fetch is read-then-write, so two LocalQueue processes
  over one database would double-print; exactly one drainer per install =
  the 5285 instance (the hotel instance enqueues, 5285 drains; its printer
  picker reads the Printers CRUD instead of local enumeration — that is the
  CloudRelay contract, not a bug). It also runs `PrintQueueRecoveryService`
  at boot (the CloudRelay twin of the drainer) — a hotel boot can reset a
  `Printing` row the other process is finishing; window is seconds and
  self-corrects. Keep-alive: `C:\apibuild-hotel\watchdog-hotel.ps1` (own
  mutex `Global\MasterPOS_Hotel_Watchdog`, kills ONLY hotel-dir processes)
  via scheduled task **"MasterPOS Hotel API Watchdog"** (every 2 min) +
  `MasterPOS-Hotel-API.cmd` in the user's Startup folder. Refresh with
  **`deploy\deploy-hotel-local.ps1`** (builds `--mode hotel`, parks the
  hotel watchdog mutex, stops only hotel-dir processes, health 5286 + SPA
  hash, confirms 5285 untouched) — run it alongside `deploy-local.ps1` for
  every change that must reach both local surfaces. Both watchdogs and both
  deploy scripts are **path-scoped on purpose**: the POS watchdog's orphan
  branch and deploy-local's stop used to kill every `MasterPOS.Api`, which
  would bounce the hotel instance onto stale binaries. LAN access needs an
  elevated one-off: `netsh advfirewall firewall add rule name="MasterPOS
  Hotel 5286" dir=in action=allow protocol=TCP localport=5286` (localhost
  works without it). Cosmetic known: the login hero copy on 5286 still reads
  the POS marketing text (title/branding are hotel; only the left panel
  copy is shared).
- **PUBLIC TEST URL (12/17/2026): `https://hotel.mpossoftware.com.np`** —
  a Cloudflare NAMED tunnel fronts the hotel instance: config
  `C:\Users\Arfad's\.cloudflared\config.yml` (tunnel
  `196e0e8a-0c00-422b-bb39-2588c38fd6c1`, ingress `hotel.mpossoftware.com.np`
  → `http://127.0.0.1:5286`). Keep-alive (fixed 12/17 after the URL sat at
  Cloudflare 1033/530): the Startup `MasterPOS-Demo-Tunnel.vbs` had a
  VBScript quote-escaping error and had NEVER launched at logon — corrected,
  and the scheduled task **"MasterPOS Tunnel Watchdog"** (every 2 min,
  action `deploy\watchdog-tunnel.ps1`, committed; log
  `C:\MASTERPOS\.deploy\tunnel-watchdog.log`) restarts cloudflared if it
  dies mid-session. TRAPS pinned: Task Scheduler mangles `-File` paths
  containing an apostrophe (stored as `Arfad"s`, task result -196608) — the
  watchdog script therefore lives in the apostrophe-free `deploy\` folder;
  and cloudflared must be started hidden with output redirected (the vbs
  does this). **SLEEP IS THE KILLER (12/18):** the box slept ~15.5h
  (12/17 23:55 → 12/18 15:31), cloudflared did not survive the resume, and
  the every-2-min task never ticked while asleep → URL sat at 1033 the whole
  time. Fixes: the task now has `StartWhenAvailable=true` (missed runs fire
  the moment the machine wakes) and `powercfg /change standby-timeout-ac 0`
  + `hibernate-timeout-ac 0` were applied (no sleep on AC — the box must
  stay plugged for a 24/7 test URL). Verify with
  `https://hotel.mpossoftware.com.np/api/health` → 200.
  **ZOMBIE MODE (12/18 evening):** process alive but edge connections dead
  (530 while `Get-Process` showed cloudflared) — the vbs launched it with
  no log at all, so the cause was invisible. The vbs now passes
  `--logfile C:\MASTERPOS\.deploy\tunnel.log`, and the watchdog PROBES the
  public URL: process down → restart at once; process up but URL failing →
  restart only after 3 consecutive failed probes (~6 min, counter file
  `C:\MASTERPOS\.deploy\tunnel-failcount.txt`, reset on success) so a slow
  response never causes a restart flap. DNS is a proxied CNAME `hotel` → `196e0e8a-…cfargotunnel.com`
  in the **mpossoftware.com.np** zone (that zone is on a Cloudflare account;
  the record was created with a scoped API token that was revoked immediately
  after). Cloud-accessed = this box must stay on; it is NOT a hosted copy.
  `mpos.artechnohub.com.np` in the same config still points at a dead
  port 5290 (leftover, harmless).
- PWA frontend: `manifest.webmanifest`, `sw.js`, `pwa-*.png`,
  `apple-touch-icon.png` in `frontend/public`; SW registration in
  `src/main.tsx` is gated on `window.isSecureContext` (works on https,
  skipped on plain http). Icons are generated from the gold "M" brand mark
  via `Temp\opencode\gen-pwa-icons.js` (Chrome headless screenshot).
- Old installed Windows Service "MasterPOS" still serves :5080 (pid varies) —
  part of the prior installer build; leave it alone unless told otherwise.
- Pre-existing elevated orphan `MasterPOS.Api.exe` processes may exist and can
  only be killed from an elevated shell (Access denied otherwise) — they're
  harmless; don't confusingly "clean them up".

## Auth & test tokens
- JWT key placeholder is `CHANGE_ME_TO_A_UNIQUE_RANDOM_SECRET_AT_LEAST_32_BYTES_LONG`.
- Harnesses mint session tokens directly in browser via `sessionStorage
  setItem('masterpos.token' / 'masterpos.session')` (see Temp\opencode\*.js).
  Auth is intentionally session-scoped since 9/29: a fresh Chrome launch (or
  a new tab) has empty sessionStorage and lands on the login page first —
  deep links like `/dashboard` redirect to /login until the operator signs
  in. Reloads (F5) keep the same tab signed in; closing the browser forgets
  it. Two non-auth keys live in localStorage: `masterpos.server` (the
  server-address preference) and `masterpos.deviceId` (the POS device-lock
  identity, see frontend/src/lib/device.ts — NOT a credential); the legacy
  `localStorage` token/session keys are wiped at module load.
- `mint.ps1` writes `token.txt` AND echoes a status line to stdout — capture
  ONLY the `token.txt` file, never stdout (stdout pollution once produced an
  11-char "token" that caused a confusing 401).

## Licensing (vendor side)
- Issuer keypair lives OUTSIDE the repo at `C:\MASTERPOS-keys\`: `private.pem`
  (keep safe, never ship to a client) + `public.b64`. The public key is written
  into `License:PublicKey` in BOTH `C:\apibuild17\appsettings.json` and the repo
  template `backend/src/MasterPOS.Api/appsettings.json`. The keypair was rotated
  on 9/29/2026 (old signing key discarded): licenses signed with the old key no
  longer validate where the new public key is configured, and any OTHER installs
  that still hold the old public key will report `InvalidSignature` until their
  `License:PublicKey` is updated to the current `public.b64`.
- Renew/extend THIS machine's license self-serve (vendor's own machine):
  `powershell -ExecutionPolicy Bypass -File C:\MASTERPOS-keys\extend-license.ps1 -Preset 7d -Apply`
  preset ∈ `2d|7d|1m|1y`; also `-Days N`, `-Months N`, or `-Expires yyyy-MM-dd`.
  The script reuses Serial/LicensedTo/MachineHash from the current
  `C:\apibuild17\license.dat`, backs up the old file, signs with `private.pem`,
  applies, then queries `/api/license` and prints a restart hint if needed.
  A renewal ALONE needs no API restart (`LicenseService` re-reads `license.dat`
  per request);  a PublicKey ROTATION in appsettings DOES require restarting the
  API (`LicenseService` binds the public key once at startup — until then the
  new license reads as `InvalidSignature`).
- Brand-new client licensing (first-time setup, e.g. 15 days):
  1. Install on the client box, then read its machine fingerprint remotely at
     `http://<client-ip>:5285/api/license` — the response includes `machineHash`
     (the 64-hex MachineGuid hash). Do NOT call `LicenseTool --fingerprint` on
     the client; the endpoint exposes it (added 9/29, needs the current DLLs).
  2. Mint + archive in one command (auto-suggests the next serial, keeps a copy
     under `C:\MASTERPOS-keys\clients\<company>\` for later):
     `extend-license.ps1 -Client -Fingerprint <hex> -To <Company> -Days 15`
  3. Send the written `.dat`; the client applies it on the license screen
     ("Apply renewed license file") or it is dropped into `C:\MasterPOS\` next
     to the API exe. Effective immediately (re-read per request).
- Extend an existing client gradually:
  `extend-license.ps1 -FromLicense "C:\MASTERPOS-keys\clients\<Company>\<serial>.dat" -Preset 1m`
  (or `-Days N` / `-Expires yyyy-MM-dd`) — reuses serial/company/fingerprint,
  writes a new file, re-apply on the client. `-Client`/`-FromLicense` never
  touch this machine's own license (use `-Out <file>` to control the output).
- LicenseTool CLI:
  `dotnet backend/src/MasterPOS.LicenseTool/bin/Release/net8.0/MasterPOS.LicenseTool.dll
  --genkeys --out DIR` / `--fingerprint` /
  `--issue --key private.pem --serial MPOS-XXXX --company NAME --fingerprint <hex>
  --expires yyyy-MM-dd --out license.dat` (PS 5.1 gotcha: pass the DLL as the
  first argument to `dotnet`, else dotnet treats `--issue` as an app name).

## Migrations
- New schema via EF Core (SQL Server 8.0.11). Publish never carries `Migrations`
  folders — run `dotnet ef database update` for dev, or build
  `MasterPOS.Migrator` (Release; a hung elevated Debug exe locks its own bin
  and can't be killed non-elevated) and run it against the real connection string.
- **The committed migration chain CANNOT build a schema from an empty DB.**
  The Sept-11 "rebaseline" was never completed as DDL: `InitialCreate` still
  makes `Inventory.OpeningStock` in the old shape (ProductId/Quantity/UnitCost/
  AsOfDate) while every post-rebase model expects the voucher shape
  (OpeningDate/Status/VoucherNumber/Narration/...), and no migration ever adds
  those columns — `AddFiscalYear`'s backfill then dies with "Invalid column
  name 'OpeningDate'" on ANY clean install (first caught: installer QA on a
  test PC, 9/26). Dev/live DBs only work because they predate the botched
  rebaseline. **The Migrator now detects a fresh database (missing or no
  tables) and baselines the whole current schema via `EnsureCreatedAsync()`,
  then records all 45 migration ids as applied** so future migrations apply
  cleanly; existing DBs use the normal incremental `MigrateAsync()` (no-op
  when up to date). Do not hand-run `Migration failed: ...` chains against a
  fresh DB expecting them to succeed — they can't. A DB that is *partially*
  migrated (some history rows, some tables) is unrecoverable by the migrator;
  just DROP it and let the baseline path rebuild (safe before first-time setup).
- No-DDL changes (like print retention) need no migration.

## Harness folder
`C:\Users\Arfad's\AppData\Local\Temp\opencode\`: `mint.ps1`, `print-flow.js`,
`print-cancel.js`, `print-persist.ps1` (5/5 PASS = POST→persist→Success→
crash-recovery), `smoke-lan.js`. Known benign harness quirks: `print-flow.js`
asserts item name vs a price-prefixed token, and the "reopen table" step uses a
selector (`input.psearch`/`mpos-grid .pcard`) that changed — these FAIL is
expected; the print + cancel + vacancy assertions are the real ones.
