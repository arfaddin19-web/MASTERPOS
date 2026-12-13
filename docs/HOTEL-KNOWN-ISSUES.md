# MPOS Hotel — Known Issues & Gap Register (INTERNAL)

Not for hotel staff. Companion to `HOTEL-USER-MANUAL.md` (the clean handbook):
everything developer-facing, review-related or decision-pending lives HERE so
the manual stays usable at the front desk.

Sources: *MPOS Hotel User Manual – Process Review* (Round 1, 12/12/2026) and
*Round 2 – Review of the revised manual* (12/12/2026). Every item below was
verified against the code before classifying — file/line references are from
that verification pass.

---

## 1. Fix backlog — software defects (R2.8: "fix in the software, not in the manual")

**Status: F1, F2, F3, F4, F5, F6 FIXED on 12/12–13/2026** (code + tests).
F1–F5 shipped to BOTH targets before the trial VPS expired (12/13 — see AGENTS.md
deploy note); **F6 shipped LOCAL only**. The rest remain open.

| # | Severity | Item | Detail / code evidence |
|---|---|---|---|
| F1 | ~~High~~ **FIXED 12/12** | ~~Meal-plan dropdown offers MA and P~~ | Frontend `MEAL_PLANS` + `MealPlan` type aligned to the backend enum `{EP, CP, MAP, AP}` (`hotel.ts:135-136` vs `Enums.cs:202-205`); comment added pinning the two must stay in sync. Pinned by the rate-plan save path (manual §2.9). |
| F2 | ~~High~~ **FIXED 12/12** | ~~POS room-charge removal is a hard delete~~ | `OrderService.RemovePaymentAsync` now: (a) resolves the folio charge and **refuses when the folio is not Open** (`"…already settled — it can no longer be corrected at the counter."`), (b) posts a **linked reversal** (`Amount = -charge`, `SourceChargeId = original`) instead of `_db.FolioCharges.Remove`. Guard runs BEFORE `_db.OrderPayments.Remove` so a refusal can't leave a pending delete in the change tracker. Pinned by `HotelRoomChargeTests`: updated `Removing_the_room_charge_payment_reverses_its_folio_charge_with_a_linked_row` + new `Removing_a_room_charge_after_the_bill_has_settled_is_refused`. |
| F3 | ~~High~~ **FIXED 12/12** | ~~Direct check-out has no balance guard~~ | `CheckOutAsync` now computes the OPEN folio's balance (same 0.009 tolerance as `SettleAsync`) and throws `"The bill still has a balance of {x:0.00} due — settle it (Front Desk → Guest Bills) before checking out."` Settled folios (the settle path calls this after settling) and no-folio stays pass untouched. Pinned by new `Direct_check_out_refuses_while_the_bill_still_has_a_balance` (refuse → pay off → succeed). |
| F4 | ~~High~~ **FIXED 12/12** | ~~Reopen-audit dead end: no reverse-settlement action~~ | `ReopenAsync` no longer throws when a charged folio has settled: closed folios (settled/void) are **skipped** — their audit charges stay exactly as posted (closed history, never reversed) — while every open folio reverses normally, the day-end row is removed and the date rolls back. A re-run never re-touches the closed folios (they are no longer in-house), so nothing double-bills. This dissolves Round-2 R2.1's impossible workaround: reopen is usable at any time. The reopen prompt now says "(bills already settled are left untouched)". Pinned by `HotelNightAuditReopenTests.Reopening_reverses_open_folios_and_leaves_settled_ones_untouched` (two guests — one settled, one open; refuses-blank-reason kept in the same test). |
| F5 | ~~Medium~~ **FIXED 12/12 (labels only)** | ~~"Blocks audit" pills block nothing~~ | `NightAuditPage.tsx` pill text `Blocks audit` → **`Resolve first`** — honest about being advisory. Making them a real gate is still open as product decision **D2**. |
| F6 | ~~Medium~~ **FIXED 12/13** | ~~Reports omit folio non-room charges entirely~~ | New `HotelReportService.FolioOtherRevenueAsync` sums manual folio charges (`SourceOrderId == null`, `ChargeType != Room`, by `PostedAtUtc` in range — negatives included so it is a true net) and feeds: **Revenue by Department** → one `{Type} (folio)` row per non-zero type (Laundry/Service/Restaurant/Other) with VAT at the company rate; **VAT summary** → new `FolioNet`/`FolioVat` fields + a *Guest folio charges* row, with both Totals extended. The two exclusions keep every rupee counted once: POS room-charge mirrors are already the Restaurant & Bar sale, and Room charges are already the Rooms row (reservation-accrued). Pinned by `HotelReportCoverageTests` (2, own throwaway DBs): exact folio rows/totals, and the no-double-count trap (a `SourceOrderId` charge lands ONLY in Restaurant & Bar). Frontend: `HotelVatSummaryDto.folioNet/folioVat`, VatView + CSV row, hint updated. |
| F7 | Medium | **Night audit's automatic no-show charges no fee — silent revenue leak** | `RunAsync` (`FrontDeskServices.cs:942-945`) sets `Status = NoShow` directly, bypassing `PriceCancellationAsync` (only called from `SetStatusAsync:319-328`). Because "first verdict sticks" (`:341`), the fee can NEVER be priced later. Also: No-show rows are read-only in the UI (ReservationsPage shows no actions for them) → a wrongly flipped guest cannot be re-statused or checked in without a code fix. Decide: price per policy on auto-flip, or make pills a real gate so staff mark manually. |
| F8 | Medium | **No fee-waive action** | `CancellationFeeAmount` has no reset path anywhere (grep: only set in `PriceCancellationAsync`). Wrongly charged fee = permanent. Needs a permissioned, reason-required waive/reverse. |
| F9 | Medium | **Check-in FX staleness: silently accepts months-old rates** | `ToBaseCurrencyAsync` (`FrontDeskServices.cs:670-680`): latest rate on-or-before arrival, **fallback to ANY latest rate** if none qualifies; refusal (`:682`) only when the currency has zero rates at all. No freshness/staleness warning (R2.7). Add a warning at check-in when the applied rate's date is older than N days. Note the error message text ("No exchange rate entered on or before {date}") can also be misleading given the fallback at :676. |
| F10 | Medium | **Overpayment / change: records the full tender** | `SettleAsync` (`FolioServices.cs:207-227`) records `request.Amount` in full; balance goes negative (credit with no refund path) → cash drawer won't reconcile (R2.5). Fix: record only the balance and calculate change (or a change field). |
| F11 | Low | **No availability check at booking; Tentative holds never expire** | Booking stores room TYPE + count only (`NewBookingPage` has no availability call — grep confirmed). Shortage discovered at check-in. Hold expiry: no code anywhere ages out Tentative. |
| F12 | Low | **Check-in date rules inconsistent** | `ReservationsPage.tsx:113` shows the **Check in** link for any Tentative/Confirmed row regardless of date; `CheckInPage` lists only today's arrivals. No explicit early-check-in option (R2.3). |
| F13 | Low | **Nightly-rate override needs no permission/reason; posting is flat** | Rate editable in booking form; audit posts `stay.NightlyRate` flat per night (`FolioServices.cs:282-283`) — plan day-of-week/season rates are NOT re-applied per night. Document behavior (manual §7) done; permission+reason for overrides still open (R1 2.5). |
| F14 | Low | **Cancellation/no-show fees can be charged on a Tentative hold** | `SetStatusAsync` prices for any status flip regardless of guarantee/deposit (R1 2.6). Decide: fees only on Confirmed/guaranteed. |
| F15 | Low | **Foreign-registration refinements** | Chip condition `nationality && !idNumber && !visaNumber` (`CheckInPage.tsx:35`) — quick-create sets only name+phone (no nationality → no warning); **recording an ID number clears the flag**, so Round-1's "visa-free guests wrongly flagged" was overstated (R2.6: nationality-aware visa rule can come OFF the to-do list). Still open: nationality required at quick-create, warning-only (never blocks), domestic ID never prompted, Foreign Guest Register has no date range (`HotelReportService.cs:118-129` — standing guest list, not a per-stay register). |
| F16 | Low | **Permissions granularity** | Void/refund/reopen/rate-override all ride the normal feature permissions — no manager-level permission; Reports sit under `HotelFrontDesk` (route→feature table in `RequireHotelPermissionAttribute`). |
| F17 | Low | **UX/wording** | No combined "Confirm & check in" walk-in flow (3 screens); Reservations list has no Cancelled/NoShow filter pill; Room Board vs Housekeeping pill names differ; `Clear OOO` leaves housekeeping state untouched; FX margin subtracted from published (direction unconfirmed — see D1). |

## 2. Product decisions needed (Round-1 1.1/1.5 + R2.4/R2.5)

| # | Decision |
|---|---|
| D1 | **FX margin direction** — applied = published × (1 − margin%) lowers the NPR value of a foreign currency. Confirm intended direction + name the rate type (bank buy/sell). Add **currency to payments** (foreign cash is currently a manual conversion; everything posts in base). |
| D2 | **Night-audit gate** — should "Blocks audit" become a real gate (R1 wanted hard block + manual no-show; software today = no gate + fee-less auto no-show)? And should the auto-flip price the no-show fee per policy (F7)? |
| D3 | **Advance on cancel/no-show** — advances stay recorded and are reversible (✕) only pre-check-in; the cancellation fee is just a number on the booking (shown as `Fee …` + in the Cancellations report) with **no automatic collection path**. Define: is the fee collected from the advance, taken as new money, or waived? (Manual §4.4 documents current behavior.) |
| D4 | **Overpayment/change handling** (F10) and **excess-advance refund** (no folio-side refund exists; advance reversal only pre-check-in). |

## 3. Feature requests — not built at all (Round-1 section 3, grep-verified absent)

Master folio (one folio per room / pointer) · service-charge setting ·
minibar check at check-out · city-ledger invoicing for "Credit to company" ·
stay changes (extend / move room — early end exists via Settle) · guest
category presets + nationality→category mapping (SAARC) · housekeeping staff
app / check-out notification · (from competitive benchmark §8: channel
manager, booking engine, payment gateway, e-check-in, staff mobile apps,
banquet, automated notifications).

These are a separate product tier — scope separately from the finish push.

## 4. Verified code facts (the "could not be checked here" of Round 2)

Round-2 note: *"The claim that every statement was re-verified against the
code… could not be checked here."* It was — key evidence:

- Night audit gate: none — `NightAuditPage.tsx:126` (button), `FrontDeskServices.cs:936` (`RunAsync`).
- Auto no-show, no fee: `FrontDeskServices.cs:942-945` vs fee pricing only at `:319-328, 339-383`.
- Settle records the payment itself: `FolioServices.cs:207-227` (balance check `:227`).
- Direct check-out, no balance guard: `FrontDeskServices.cs:792-820`.
- Void/refund on closed folio refused: `FolioServices.cs:346, 381, 411`.
- Reopen settled-folio refusal: `FrontDeskServices.cs:990-1000`.
- POS removal deletes both rows: `OrderService.cs:963-976`.
- Flat posting of booked rate: `FolioServices.cs:282-283`.
- FX: on-or-before + fallback + zero-rate refusal: `FrontDeskServices.cs:670-684`.
- Reports scope: `HotelReportService.cs:141-145, 169-181`; foreign register no dates `:118-129`.
- Meal-plan mismatch: `hotel.ts:135-136` vs `Enums.cs:205` vs `HotelMasterServices.cs:14-17`.
- Foreign chip condition: `CheckInPage.tsx:35`.
- Manual corrections-by-reversal holds on folios (opposite rows, `SourceChargeId`/`RefundOfPaymentId`) — the ONLY break is F2.

## 5. Round-1/2 items already folded into the manual (no further action)

Doc-only fixes shipped in Revisions 2–3: 1.1, 1.2, 1.4 (flow), 1.5, 1.6,
1.7 (wording), 2.5 (posting rule documented), 2.8 (chip behavior), 4
(wording/setup order/pills/Clear-OOO/filters/meal-plan values). Round-2
corrections applied: R2.1 (impossible workarounds removed from manual — and
now dissolved in software by F4), R2.2 (bad cross-ref — Appendix C dissolved
into this file), R2.3 (developer notes stripped from manual), R2.6 (visa
overstated, reports wider).
