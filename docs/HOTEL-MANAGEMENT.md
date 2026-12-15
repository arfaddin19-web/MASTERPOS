# Hotel Management Software (HMS / "MPOS Hotel") — module map + punch list

Living document. Read this before touching hotel code. Updated 12/01/2026 from a
full backend + frontend audit (no code was changed during the audit).

**In one line:** HMS is a module *inside* the MasterPOS monorepo (not a separate
project), shipped as a separate frontend **edition** (`VITE_EDITION=hotel`), with
its own SQL schema (`Hotel.*`), 72 API routes, 11 permission features and two
frontend areas (`/hotel/*` setup screens + `/front-desk/*` operations).

---

## 1. Build & run the hotel edition

- Frontend: `cd frontend; npx vite build --mode hotel` — layers
  `frontend/.env.hotel` (`VITE_EDITION=hotel`) on `.env`. Brand becomes
  **MPOS Hotel**; nav/routes gated on `IS_HOTEL` (`frontend/src/lib/edition.ts`).
  Modes: `pos` (default), `hotel`, `canteen`.
- `installer\publish.ps1` builds the **POS** edition only (`npx vite build`,
  no `--mode`). A hotel installer/dist needs `--mode hotel` explicitly.
- Backend: no hotel-specific wiring. Controllers are auto-discovered
  (`Program.cs` `MapControllers`), services registered in
  `backend/src/MasterPOS.Application/DependencyInjection.cs` (lines 106–127,
  16 scoped services).
- `.publish-hms\` at the repo root is a stale Oct-2026 publish snapshot, not source.
- `.dist-pos-20261127\` is stale build output, not source.

---

## 2. Source map

### Backend
| Layer | Path |
|---|---|
| Entities (15 files / 18 classes) | `backend/src/MasterPOS.Domain/Hotel/` |
| Enums (BedType…FolioPaymentMode) | `backend/src/MasterPOS.Domain/Common/Enums.cs` lines 165–213 |
| Services + DTOs | `backend/src/MasterPOS.Application/Hotel/` — `HotelMasterServices.cs`, `FrontDeskServices.cs`, `FolioServices.cs`, `HotelReportService.cs` + 4 DTO files |
| EF configs | `backend/src/MasterPOS.Infrastructure/Persistence/Configurations/Hotel/` — `HotelConfigurations.cs`, `FrontDeskConfigurations.cs`, `FolioConfigurations.cs` |
| DbContext DbSets | `MasterPosDbContext.cs` lines 148–170 (`HotelCurrencies` … `FolioPayments`) |
| Controllers | `HotelMastersController`, `HotelFrontDeskController`, `HotelFolioController`, `HotelReportsController` (all `backend/src/MasterPOS.Api/Controllers/`) |
| Migrations | `20261010172904_AddHotelModule`, `20261011053456_AddHotelFrontDesk`, `20261011062702_AddHotelFolio`, plus `20261011122150_AddRatePlanPriorityCompany` and the hotel slice of `20261120193611_AddChildEntityCompanyTenancy` |

### Frontend
| Area | Path |
|---|---|
| Setup screens (10 tabs) | `frontend/src/pages/hotel/` — `HotelPage.tsx` (shell) + `CurrenciesTab`, `ExchangeRateTab`, `RoomTypesTab`, `RoomsTab`, `NameLookupTab` (floors + amenities), `GuestCategoriesTab`, `GuestsTab`, `RatePlansTab`, `CancellationPoliciesTab`, `HotelReportsPage` |
| Operations (11 files) | `frontend/src/pages/frontdesk/` — `RoomBoardPage`, `ReservationsPage`, `ReservationEditPage`, `NewBookingPage`, `CheckInPage`, `CheckOutPage`, `FoliosPage`, `FolioPage`, `HousekeepingPage`, `NightAuditPage`, `shared.tsx` |
| API client (67 functions) | `frontend/src/api/hotel.ts` — **the only file allowed to contain `/hotel/*` paths** |
| Routes | `frontend/src/App.tsx` lines 163–183 |
| Nav | `frontend/src/nav.ts` lines 59–88 (two sections: `Front Desk` + `Hotel`) |
| Permission features | `frontend/src/api/types.ts` lines 840–851 |
| Styles | `frontend/src/styles/hms.css` (design system, imported globally in `main.tsx`) |

---

## 3. Database (`Hotel` schema, 21 tables)

**Masters:** `Currencies` (filtered unique → one base currency/company),
`ExchangeRates`, `Amenities`, `RoomTypes`, `RoomTypeAmenities`,
`FloorBlocks`, `Rooms`, `GuestCategories`, `CancellationPolicies`,
`RatePlans`, `RatePlanRates`.

**Front desk:** `Guests`, `Reservations`, `ReservationRooms`, `RoomStays`,
`RoomStatuses` (1 row/room: occupancy + housekeeping), `HotelDayEnds`
(night-audit ledger; latest row = current business date).

**Folio:** `Folios` (unique per company+RoomStay), `FolioCharges`,
`FolioPayments`.

Conventions: `NEWSEQUENTIALID()` PKs, audit columns defaulted to
`SYSUTCDATETIME()`, string enums + CHECK constraints, `CompanyId` on **all 21**
tables (global tenant query filter + `EnsureCompanyIdIndexes` convention),
FKs `Restrict`, soft-delete-filtered unique natural keys.

> **Banquet leftover:** `AddHotelModule` created `dbo.BanquetHalls/Packages/Bookings`;
> `AddHotelFrontDesk` drops them again. No Banquet code exists in this tree —
> harmless, but don't be surprised reading the migration history.

---

## 4. API — 79 routes, all under `api/hotel`

| Controller | Prefix | Routes |
|---|---|---|
| `HotelMastersController` | `api/hotel` | 40 — currencies, exchange-rates, amenities, room-types, floor-blocks, rooms (+ `POST rooms/generate`), guest-categories, cancellation-policies, rate-plans |
| `HotelFrontDeskController` | `api/hotel` | 19 — guests (+ `/{id}/history`), reservations, `front-desk/room-board|stays|arrivals|check-in|check-out`, `housekeeping/rooms/{id}`, `night-audit`, `night-audit/run` |
| `HotelFolioController` | `api/hotel` | 6 — `folios`, `folios/{id}`, `folios/stay/{stayId}`, `/{id}/charges`, `/{id}/payments`, `/{id}/settle` |
| `HotelReportsController` | `api/hotel/reports` | 7 — `occupancy`, `arrivals-departures`, `in-house`, `foreign-guests`, `revenue-department`, `cancellations`, `vat-summary` |

Standard verb pattern per master: `GET list`, `GET {id}` (some), `POST`,
`PUT {id}`, `PATCH {id}/active`. `AppException` → 400/404.

`frontend/src/api/hotel.ts` matches the backend 1:1. Backend routes the SPA
never calls: `GET currencies/{id}`, `GET room-types/{id}`, `GET rooms/{id}`,
`GET rate-plans/{id}`, `PATCH rooms/{id}/active`.

---

## 5. Permissions & gating

- **11 features** (`PermissionFeature` in `Domain/Common/Enums.cs`, ids 39–49):
  `HotelRoomType, HotelRoom, HotelRatePlan, HotelGuestCategory, HotelCurrency,
  HotelCancellationPolicy, HotelGuest, HotelReservation, HotelFrontDesk,
  HotelHousekeeping, HotelNightAudit`.
- Grouped under section `"Hotel"` in `Application/Auth/PermissionFeatures.cs`;
  seeded to **Admin only** by `DefaultRolesService.EnsureHotelPermissionsAsync`
  (runs at setup / login / roles-list). Unlike Appointment/OpeningBalance it
  writes **no explicit no-access rows** for other roles.
- Frontend gates: `RequireAuth module="Hotel"` (any Hotel feature viewable)
  **and** `IS_HOTEL` build flag; nav sections gated by `module: 'Hotel'`
  (Front Desk) or per-item `feature` (Hotel).
- **✅ Server-side enforcement (12/2/2026).** `[RequireHotelPermission]` on all
  four controllers resolves the route's first segment after `api/hotel/` to its
  feature (one table, `RequireHotelPermissionAttribute.HotelRouteFeatures`), then
  checks the caller's ROLE row inside their own company for the verb's action
  (GET→View, POST→Create, PUT/PATCH→Edit, DELETE→Delete). 403 with
  `"You don't have permission to perform this action."` — no Admin bypass by
  name: the matrix is the single source of truth, exactly like the UI.
  A new hotel endpoint that isn't mapped fails `HotelPermissionCoverageTests`
  (reflection over the four controllers) rather than shipping unenforced.
- **✅ Roles editor shows them (12/2/2026):** the `p.module !== 'Hotel'` filter
  in `RolesTab.tsx` is gone; the matrix renders section header rows (BILLING,
  MASTERS, … HOTEL) so hotel features are grantable/deniable per role.
- **No module toggle** — `Company` has no `HotelEnabled` flag; hotel is
  always compiled in and hidden purely by edition + permission.
- `AgentTokenGuardFilter` does block agent tokens (`typ=agent`) from all endpoints.

---

## 6. Status — what's DONE

Backend (no TODO/FIXME/stub anywhere in the hotel folders):
- All masters CRUD end-to-end, incl. room bulk-generate (≤500) and rate-plan rate grid.
- Guests (+ stay/spend history), reservations (`R00001` numbering), room board,
  arrivals, check-in (auto-creates the folio), check-out, housekeeping, night audit
  (no-show marking + idempotent room-night posting + `HotelDayEnds`).
- Folios: charges, payments, settle (balance guard → checks the stay out),
  room-charge posting.
- 7 report endpoints (occupancy/ADR/RevPAR, arrivals-departures, in-house,
  foreign guests, revenue by department, cancellations, VAT).
- Tenant scoping (CompanyId on all 21 tables + global query filter + SaveChanges stamping).

Frontend:
- 9 wired setup tabs, 10 front-desk/ops pages, all live-wired to real endpoints.
- 3-layer route guard, edition branding, `hms.css` design system.
- `HotelReportsPage.tsx` (467 lines, 7 reports + CSV export) — **routed 12/2/2026**
  at `/hotel/reports/:reportId?` with a Front Desk nav entry.

---

## 7. PUNCH LIST (priority order — this is the finish plan)

> **SHIPPED 12/2–3/2026, FINISHED 12/13/2026** — **the whole punch list is
> done**, including the hotel installer build (`publish.ps1 -Edition hotel` +
> `MasterPOS-Hotel.iss`, compiled to `MasterPOS-Hotel-Setup.exe`; rebuilt
> 12/15 from `4d1d615`, QA checklist in `HOTEL-INSTALLER-QA.md`, the run
> itself on a test PC). The 12/13 finish work (process-review fixes,
> decisions, user manual) is tracked in `HOTEL-KNOWN-ISSUES.md` and
> `HOTEL-USER-MANUAL.md`; full suite green against the 13-failure baseline,
> classifier exit 0.
> New since the audit: `RequireHotelPermissionAttribute` + coverage test,
> `/hotel/reports/:reportId?` route + nav, setup seeding
> (`SetupService.SeedHotelDefaultsAsync`), **`PaymentMode.RoomCharge`** (POS bill
> → guest folio, atomic with the folio charge, reversal on payment removal,
> migration `AddRoomChargePaymentMode`), **reservation advances**
> (`Hotel.ReservationPayments` + take/reverse endpoints + booking UI, migration
> `AddReservationAdvances`), **folio corrections** (void charge / refund payment /
> void folio — opposite-row reversals linked by `SourceChargeId` /
> `RefundOfPaymentId`, migration `AddFolioCorrections`), **cancellation/no-show
> fees** (policy-priced once at the status flip, migration `AddCancellationFee`),
> **FX conversion to base at check-in**, **loyalty accrual on folio payments**,
> **night-audit undo**, race-safe reservation numbering, per-feature Front Desk
> gating, folio status filters, editable reservation date range, housekeeping
> notes + Inspected, exchange-rate delete, registration-card printing,
> NightAudit → reports link.

### P0 — blocks shipping ✅ DONE
1. ✅ **Hotel reports are unreachable** → route `/hotel/reports/:reportId?`
   (added BEFORE `/hotel/:tab?`, so it wins the match), nav item under Front
   Desk, sidebar links retargeted from `/reports/hotel/:id`, NightAudit
   "Reports after posting" now links there. Verified in-browser with live data.
2. ✅ **Server-side permission enforcement** → `[RequireHotelPermission]`.
3. ✅ **Roles editor shows Hotel features** → section-header rows, filter removed.
4. ✅ **Zero tests** → `HotelPermissionTests` (4), `HotelRoomChargeTests` (3),
   `HotelAdvanceTests` (4) = 11, all green. **The "thin" note below is now
   CLOSED (12/15):** masters CRUD is pinned by `HotelMastersCrudTests` (4)
   and night-audit posting by `HotelNightAuditPostingTests` (2) — the pass
   also found and fixed the exchange-rate delete/re-enter 500 and the
   audit's dead double-run guard (see `HOTEL-KNOWN-ISSUES.md`).

### P1 — first-run / obvious gaps ✅ DONE
5. ✅ **No setup seeding** → `SetupService.SeedHotelDefaultsAsync` seeds NPR base
   currency → "Standard" guest category → "Standard Plan" (rate plan), on both
   the wizard and Cloud onboarding paths, only when the company has no currency.
   Deliberately no rates (they are per room type; none exists yet).
6. ✅ `NightAuditPage` placeholder → link to hotel reports.
7. ✅ `Print registration card` → works: self-contained printable card (guest,
   ID/visa, room, dates, financials, signature lines) in its own window.
8. ✅ `pages/frontdesk/shared.tsx` `PendingNote` → deleted.
9. ✅ Nav entry for `/hotel/guests` added (also fixed the mis-indented
   Exchange Rates line while there).

### P2 — revenue integrity
10. ✅ **POS → folio charge transfer** — new `PaymentMode.RoomCharge` (+ EF CHECK
    constraint, migration `AddRoomChargePaymentMode`, journal → Sundry Debtors).
    `AddPaymentAsync` resolves the in-house stay + folio BEFORE writing money,
    then records the payment and posts the `FolioCharge` (`SourceOrderId`) in ONE
    transaction; `RemovePaymentAsync` takes the charge back. Frontend: a **Room**
    chip (hotel edition only) with an in-house-room picker. Pinned by
    `HotelRoomChargeTests` (3).
11. ✅ **Advance/deposit collection** — new `Hotel.ReservationPayments` table
    (migration `AddReservationAdvances`), `Reservation.AdvanceAmount` now mirrors
    the collected total (an edit form can no longer overwrite it), take/reverse
    endpoints under `reservations/{id}/advances`, and an "Advance taken" card on
    the booking screen. Pinned by `HotelAdvanceTests` (4).
12. ✅ **Folio corrections** — void a wrongly-posted charge, refund a payment,
    void a folio. Every correction posts the OPPOSITE row (never a delete),
    linked by `FolioCharge.SourceChargeId` / `FolioPayment.RefundOfPaymentId`,
    so the audit trail, the printed bill and the revenue reports keep both
    sides; each original can be corrected exactly once; a reason is mandatory;
    a **settled** folio is closed history (refused, not silently reopened) and
    a folio with payments must be refunded before it can be voided. The two
    amount CHECKs relaxed `>= 0` / `> 0` → `<> 0` (migration
    `20261202170224_AddFolioCorrections`) — service code still only ever posts
    positives outside a correction. UI: Void/Refund buttons on the bill.
13. ✅ **Cancellation/no-show fees** — `Reservation.CancellationFeeAmount` is
    priced ONCE at the status flip from the booking's rate-plan policy
    (falling back to the company default): `FirstNight` / `PercentOfStay` /
    `FixedAmount`, free inside the policy's free window (a no-show never is),
    and **re-statusing never re-prices** — the first verdict sticks. Shown on
    the booking screen and under the status on the reservations list;
    collected like any other money against the booking (the advance flow).
    Migration `20261202172839_AddCancellationFee`. Pinned by
    `HotelCancellationFeeTests` (3).
14. ✅ **Reservation numbering** — still `R{count+1}` (the filtered unique index
    only covers live rows, so numbers are never reissued) but now race-safe:
    `CreateAsync` retries with count+attempt on a duplicate-number
    `DbUpdateException`, so two simultaneous bookings can't 500 at the desk.

### P3 — polish
15. ✅ **FX applied to postings** — a rate plan priced in a foreign guest
    category's currency now converts to BASE money **at check-in**
    (`HotelFrontDeskService.ToBaseCurrencyAsync`): booking currency → guest
    category's currency → base; rate = latest published on-or-before the
    arrival date (the "carried forward" rule the Exchange Rate screen
    documents); **a booking with no rate refuses to check in** instead of
    posting a foreign number as rupees. Base/unpriced bookings pass through
    untouched, so nothing changes for a single-currency install.
    (`rateSource:'NRB'` on the entry screen is still hard-coded — cosmetic.)
16. ✅ `FoliosPage` Open-only → **Open / Settled / Void / All** status chips +
    a Status column; `ListAsync` gained an `All` branch (null still means Open,
    so nothing else changed).
17. ✅ `ReservationsPage` — real **From/To date inputs** (the window used to be
    hard-coded today→+30d, so next month's bookings were invisible) and every
    `<a href>` in the front-desk pages swapped for router `<Link>` (no more full
    page reloads losing SPA state): Reservations, Folios, Check-in, Check-out,
    Room Board.
18. ✅ `HousekeepingPage` — **the out-of-order note is actually saved now**
    (prompt → `notes`, it used to be display-only) and a **Mark inspected**
    action was added for clean rooms.
19. ✅ `NameLookupTab` inline edit no longer silently reactivates a deactivated
    name — it carries the row's own `isActive` and shows an Active/Inactive
    toggle in the edit row.
20. ✅ Unused API exports: `deleteExchangeRate` **wired** (delete button on each
    entered rate, with confirm); `setGuestActive` and `getFolio` removed.
21. ✅ **Frontend gating now matches the server** — every Front Desk route and
    nav item carries ITS OWN feature (`HotelFrontDesk` / `HotelReservation` /
    `HotelHousekeeping` / `HotelNightAudit`), mirroring
    `RequireHotelPermission`'s route→feature table exactly, so a role that may
    only run housekeeping no longer sees (or can load) the reservation screens
    they would 403 on anyway. The masters screen stays module-gated — its own
    tabs already gate per feature, and the route must be reachable for
    `HotelPage` to redirect to the first allowed tab.
22. ✅ **Night-audit undo** — `POST api/hotel/night-audit/reopen` (reason
    required) reverses the room-night charges that audit posted (linked
    negative rows — originals stay, so history is kept), removes the day-end
    row and rolls the business date back so the audit can run again.
    Refuses while any folio it charged has **settled** (closed history →
    reverse the settlement first). `PostRoomChargesAsync`'s idempotency guard
    now counts only *positive, un-reversed* nights, so reopen-then-rerun
    charges the night exactly once instead of silently skipping it.
    No-shows the audit marked are NOT auto-reverted (it never recorded which
    ones it flipped) — re-status those by hand. UI: "Reopen last audit" on the
    Night Audit screen. Pinned by `HotelNightAuditReopenTests` (2, each on its
    own throwaway database — the audit is company-wide state, so sharing the
    fixture DB would make them order-dependent).
    **Hotel installer: SHIPPED 12/13/2026** — `publish.ps1 -Edition hotel`
    (vite `--mode hotel`, default `pos` unchanged) + `MasterPOS-Hotel.iss`
    (identity-only variant of MasterPOS.iss, same AppId/install slot),
    compiled clean to `Output\MasterPOS-Hotel-Setup.exe`. **Rebuilt 12/15
    from `4d1d615`** (bundles every 12/15 feature + migration; SHA256 in the
    checklist) with a step-by-step test-PC checklist:
    **`docs/HOTEL-INSTALLER-QA.md`** — the run itself still needs a test PC
    (cannot run on this machine).

---

## 8. Competitive benchmark — Aegis HMS & Sarvanam (visited 12/2/2026)

Researched because these two are the top hotel softwares in Nepal. Sources:
`aegishms.com` (product tier pages + module pages, client-rendered — must be opened in a
real browser) and `sarvanam.com` (WordPress, server-rendered), plus both SoftwareSuggest
listings. No login/demo was available on either site, so this is marketing-site depth.

### Aegis HMS (aegishms.com — Lalitpur, Kathmandu; cloud **and** on-prem)
- **Tiers:** Aegis Core → Elite → Infinity → full Aegis HMS (module bundling), plus Aegis
  Restro (restaurant-only).
- **Modules:** Front Office, Housekeeping, POS, Banquet, Inventory (main + sub store,
  auto-reorder), Finance, F&B Costing, Payroll, Foreign Exchange Encashment,
  Sales & Marketing, Fixed Assets, Waiter App.
- **Apps:** Aegis Pulse (live analytics/reporting), Aegis Pulse247, Aegis Ops (approval
  workflow — approve finance vouchers + inventory requests + assign housekeeping tasks from
  a phone), Aegis Order (order app: menu/table/online/order tracking/KDS/delivery sync),
  Waiter App, **E-Checkin** (digital signature, ID-card scanning, kiosk mode, QR check-in,
  pre-arrival forms, paperless registration, compliance).
- **Front office pitch:** reservations + occupancy forecasting, night audit, revenue
  analysis, meal/room occupancy reports, tourism/manager insights, receipt + forecast reports.
- **POS pitch:** restaurant/bar/spa/retail, discounts, inventory — **"integrate directly
  with guest folios for hassle-free checkout."**
- **Finance pitch:** P&L, trial balance, day book, bank/stock/ledger reconciliation, ageing,
  creditor/debtor follow-up, statutory **Annex 10/13** reports; payroll auto-posts to finance.
- **Integrations named:** channel managers, booking engines, door locks, WiFi, passport
  scanners, interactive TV, QR payment systems, payment gateway.
- **Also:** loyalty/membership program, customer engagement tool, notifications, role-based
  user management, API documentation, mobile apps throughout.

### Sarvanam (sarvanam.com — Naxal, Kathmandu; est. 2016; cloud PMS + restaurant POS; **ASP.NET/Blazor + SQL Server** stack, same as ours)
- **Headliners we don't have:** **Channel Manager** (Booking.com/Agoda/Expedia/200+ channels,
  real-time rate+availability sync, rate parity, dynamic pricing), **Booking Engine**
  (commission-free direct bookings, eSewa/Khalti/NPR payments, mobile-first), **Payment
  Gateway** (cards, eSewa, Khalti, multi-currency + automatic reconciliation).
- **Mobile app** for PMS: reservations, housekeeping, billing, guest services, analytics,
  staff notifications, voice-enabled assistant.
- **Restaurant:** multi-outlet POS, waiter tablet app, **customer self-ordering** (QR digital
  menu, multi-language, dietary filters), kitchen display, instant kitchen alerts,
  **room-service integration → charges to the guest folio**, NPR/VAT (IRD-compliant) billing.
- **Ops breadth:** inventory + **recipe/waste tracking**, automated purchase orders,
  **document management** (version control), **maintenance work orders**, automated
  notifications, role-based access/audit trail, BI reporting, multi-property.
- **Adjacent:** travel/tour-package management (itinerary, ticketing, CRM), HR/payroll with
  shift scheduling, OTA/digital-marketing services.
- Claims: IRD certified, 300+ restaurants, 4.5/5 on SoftwareSuggest, 24/7 support.

### Gap matrix — their table stakes vs our module
| Capability | Aegis | Sarvanam | **Us** |
|---|---|---|---|
| POS/restaurant charge → guest folio | ✔ marketed | ✔ room-service charging | ❌ **P2 #10 — biggest credibility gap** |
| Channel manager / OTA sync | integration | ✔ headline feature | ❌ |
| Booking engine (direct, commission-free) | integration | ✔ headline feature | ❌ |
| Payment gateway (eSewa/Khalti/cards) + auto reconciliation | ✔ | ✔ | ❌ |
| Mobile/staff apps (housekeeping, waiter, approvals) | ✔ 4 apps | ✔ PMS app | ❌ responsive web only |
| Contactless e-check-in (QR, ID scan, signature, kiosk) | ✔ | partial (mobile check-in) | ❌ (dead Print button) |
| Banquet / event module | ✔ full module | ✔ event & catering | ❌ dropped in migration |
| Loyalty / membership | ✔ | — | ⚠ field exists, never accrues |
| Finance posting from folio (P&L, trial balance, statutory) | ✔ core module | ✔ accounting module | ⚠ `RevenueAccountId` unused |
| Recipe/F&B costing tied to outlets | ✔ F&B costing | ✔ recipe mgmt | ❌ |
| Advance/deposit collection | ✔ (booking flows) | ✔ | ❌ **P2 #11** |
| Multi-property | ✔ | ✔ | ⚠ tenant = company; no property concept |
| Maintenance work orders / document management | ✔ maintenance | ✔ both | ❌ |
| Automated notifications/alerts | ✔ | ✔ | ❌ |
| Reports: occupancy forecast, meal occupancy, revenue analytics | ✔ | ✔ BI | ⚠ 7 reports exist but **unrouted (P0 #1)** |
| Role-based access to hotel screens | ✔ | ✔ | ⚠ matrix exists, **not enforced (P0 #2/#3)** |
| Night audit | ✔ | implied | ✔ we have it |
| Housekeeping status/assignment | ✔ | ✔ | ✔ (no staff assignment) |

**Read of the market:** both leaders sell *integration* (POS→folio, OTA, payments) and
*mobility* (staff apps), not CRUD masters. Our masters/front-desk depth is genuinely
competitive; what makes us look unfinished is the unwired reports, unenforced permissions,
and — above all — no path for an F&B bill to reach the room folio.

**Implication for the finish plan:** keep P0 (reports route, permission gate, roles UI,
tests) as-is; then promote **POS → folio charge transfer** and **advance/deposit payment**
to the top of P2, because those two are the features a Nepali hotelier will compare first.
Channel manager / booking engine / payment gateway are the next product tier — bigger than
a "finish" push, should be scoped separately.

---

## 9. Conventions for hotel work

- New API paths go in `frontend/src/api/hotel.ts` only (grep guard: `/hotel/` appears nowhere else under `frontend/src/api`).
- New permission features must be added in FOUR places: `Domain/Common/Enums.cs`,
  `Application/Auth/PermissionFeatures.cs` (section "Hotel"), `DefaultRolesService`
  seeding, and `frontend/src/api/types.ts` `PERMISSION_FEATURES` — then re-login to see them.
- Any table touched by tenant rules must keep `CompanyId` (see `TenantAuditTests`,
  `TenantOwnershipInvariantTests`) — all 21 hotel tables are already covered.
- Tests: point at a FRESH test DB name (see AGENTS.md "Build & test"); the
  committed migration chain can't build an empty DB from zero — the fixture baselines it.
