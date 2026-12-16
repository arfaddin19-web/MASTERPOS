# MPOS Hotel — User Manual (Operations Handbook)

End-to-end guide for hotel staff, from first-time setup through a guest's arrival,
stay, and departure, to night audit and reporting.

- **Edition:** MPOS Hotel (the hotel build — the POS build does not show the
  Front Desk / Hotel menus).
- **Screens are permission-gated:** each menu item needs its own permission
  (see §10). If a menu item is missing or you see *"Your role doesn't have
  access to this page."*, ask your administrator to grant the feature.
- **Revision 3 (12/12/2026):** written for front-desk use. Known limitations
  and pending improvements are kept in the internal
  *Hotel Known Issues & Gap Register* — this handbook describes only how the
  software behaves today.

---

## Table of contents
1. [The daily cycle at a glance](#1-the-daily-cycle-at-a-glance)
2. [One-time setup (Hotel menu)](#2-one-time-setup-hotel-menu)
3. [Booking a reservation](#3-booking-a-reservation)
4. [Managing reservations](#4-managing-reservations)
5. [Arrival — check-in](#5-arrival--check-in)
6. [In-house — room board, bills, POS charges, housekeeping](#6-in-house)
7. [Night audit — closing the business day](#7-night-audit--closing-the-business-day)
8. [Departure — check-out](#8-departure--check-out)
9. [Reports](#9-reports)
10. [Roles & permissions](#10-roles--permissions)
11. [Error messages & troubleshooting](#11-error-messages--troubleshooting)

- [Appendix A — Screen index (routes)](#appendix-a--screen-index-routes)
- [Appendix B — Status vocabulary](#appendix-b--status-vocabulary)

---

## 1. The daily cycle at a glance

```
 SETUP (once)          DAILY OPERATIONS
 ─────────────         ─────────────────────────────────────────────
 Currencies      →     New Booking ──→ Reservations ──→ Check-in
 Exchange rates                                      │
 Floors & Amenities                                  ▼
 Room Types            Room Board ◄── in-house ── Guest Bill (folio)
 Rooms                                │            ├─ Add charge
 Guest Categories                    │            ├─ POS "Room" charge
 Cancellation Policies               │            └─ Add payment / settle
 Rate Plans                          ▼
 Guests                Housekeeping ◄─┤
                       Night Audit ───┤  (close the day, post room nights)
                                      ▼
                       Check-out ──→ Reports
```

**Golden rules**
- A guest is always **booked first** (even walk-ins — use *Walk-in check-in*,
  which starts a booking). Every booking carries a room type.
- Every rupee a guest owes lives on their **folio** (Guest Bill) — the POS
  restaurant/laundry charges, room nights, and payments all land there.
- **Night audit** should be run once per business day: it posts the room
  charges and moves the date forward (§7).
- Corrections on a folio are **never deletes** — voids, refunds and removed
  POS room-charge payments all post a matching opposite line with a
  mandatory reason, so the printed bill and reports keep both sides.

---

## 2. One-time setup (Hotel menu)

Do this once when the hotel goes live. The order below follows the data
model's real dependencies (room types before rooms, room types and currencies
before rate plans, currencies before guest categories). Independent steps —
Floors, Amenities, Cancellation Policies — can be done at any time.

### 2.1 Currencies — `Hotel → Currencies`
1. The installer seeds an **NPR base currency** automatically; you only add
   foreign currencies here.
2. **+ form (right panel):** Code (3 letters, e.g. `USD`), Symbol (`$`),
   Name (`US Dollar`), Decimal Places (2).
3. Leave **Base currency** off for foreign currencies (base = rate 1, only one
   per hotel).
4. **Create Currency** → row shows an Active pill. Use **Deactivate** to retire
   a currency without losing history.

### 2.2 Exchange Rates — `Hotel → Exchange Rates`
1. Pick the currency chip (e.g. USD).
2. Enter **Date**, **Published rate** (NPR for 1 unit of the foreign
   currency), and **Margin below published (%)** (default 1.5). The
   **Applied rate** previews automatically as *published × (1 − margin%)*.
3. **Save rate.**
4. The right card explains usage: bills and check-in conversion use the
   applied rate for that day; **the rate used is saved on every bill**, so
   old bills never change; missing days fall back to the last entered rate.
5. You can delete a wrong day's rate (✕ → confirm). The rate source label is
   NRB (central-bank published rate).
- **Enter a fresh rate every day you have foreign guests.** Check-in applies
  the most recent rate on or before the arrival date and does **not** warn
  when a rate is old — a stale rate converts silently.
- Foreign cash tendered at the counter is converted by hand: payments are
  recorded in the base currency (NPR).

### 2.3 Floors & Blocks — `Hotel → Floors & Blocks`
- **New Floor / Block** card → type a name (`Ground Floor`, `A-Wing`) →
  **Add Floor / Block**.
- Inline **Edit** renames a row and shows an Active/Inactive toggle.

### 2.4 Amenities — `Hotel → Amenities`
- Same screen pattern: `Wi-Fi`, `Balcony`, `AC`… → **Add Amenity**.
- Amenities become selectable chips on Room Types (§2.5).

### 2.5 Room Types — `Hotel → Room Types`
1. **+ New type** → fill the **Room type** card:
   - Name (`Deluxe Room`), Short code (`DLX`), **Bed type**
     (Single / Double / Twin / King), Max adults, Max children.
   - **Revenue account** — pick the income account if you want room revenue
     posted to that ledger account.
2. In the **Amenities** card, click the amenity chips to attach them; toggle
   **Extra bed allowed** if relevant.
3. **Save.** Then either:
   - **Add room** — jump to the Rooms screen, or
   - **Generate rooms** — modal with *From number / To number* → **Generate**
     creates one room per number for this type (existing numbers are skipped).
4. **Deactivate type** when a type is retired (history is kept).

### 2.6 Rooms — `Hotel → Rooms`
- **Manual:** right form → Room Number, Room Type (required), Floor / Block,
  Notes, **Smoking room** toggle → **Create Room**.
- **Bulk:** **Generate…** modal → From #, To #, optional Prefix (`A-`),
  Room Type, Floor / Block → **Generate** (e.g. 101→120 = 20 rooms).
- Filters (Room Type, Floor / Block) help find rooms; Status column shows
  Active/Inactive.

### 2.7 Guest Categories — `Hotel → Guest Categories`
- Categories group guests by currency for pricing, e.g. `Foreign — USD`,
  `Domestic — NPR`.
- **New Guest Category** → Name + (optional) **Code** + Currency →
  **Create Category**.
- **Add presets** (top of the list) seeds the three nationality presets in
  one click: **DOMESTIC** (NPR), **SAARC** (NPR) and **INTERNATIONAL**
  (USD — the currency is created if the hotel doesn't have it yet). It is
  **idempotent**: pressing it again never duplicates anything, so it is
  safe even if some categories were made by hand first (a hand-made name
  collision is renamed with the code in brackets). Preset categories show
  their **code badge** next to the name.
- **Nationality mapping:** when a NEW booking leaves the guest category
  blank, the desk's guest nationality picks one — Nepali → **Domestic**;
  Indian / Bangladeshi / Sri Lankan / Pakistani / Bhutanese / Maldivian /
  Afghan → **SAARC**; any other nationality → **International**. A
  category chosen explicitly on the booking always wins, and a **blank
  nationality maps to nothing** (the booking stays uncategorised exactly
  as before — the system never guesses "foreign" from an empty field).
- Without presets nothing changes: the mapper only finds categories whose
  code exists, so hotels that never press **Add presets** keep today's
  behaviour.

### 2.8 Cancellation Policies — `Hotel → Cancellation Policies`
- **New Policy** → Name (`Standard 24h`), **Free Cancel Unit** (Days/Hours) +
  **Free Cancel Value** (e.g. 1 day / 24 hr),
  **Late Cancel Charge** (None / First Night / % of Stay / Fixed) + Value,
  **No-Show Charge** (same four options) + Value.
- Toggle **Default policy** — the fallback when a rate plan has none.
- **How fees are priced:** at the moment a booking is cancelled or marked
  no-show, **once**, from the booking's policy (or the default):
  - Only **Confirmed** bookings are priced — dropping a **Tentative** hold
    is always free (a hold carries no guarantee).
  - A **cancellation inside the free window** is free; outside it, the Late
    Cancel Charge applies.
  - A **no-show is always outside the free window** — but if the policy's
    *No-Show Charge* is **None**, the no-show is free (None means none).
  - Re-statusing later never re-prices.

### 2.9 Rate Plans — `Hotel → Rate Plans`
1. **+ New plan** → **Plan** card:
   - Plan name, **Meal plan**, **Guest category** (required — sets the
     currency), Company/agent (optional, for corporate rates),
     Valid from / Valid to, Cancellation policy,
     **Priority (lower wins)** when several plans match.
2. **Days:** toggle the days of week the plan applies to; **Tax inclusive**
   (on by default), **Default plan** toggle.
3. **Rate per night:** enter a price for **each room type** (this is why you
   create room types first). At least one rate is required.
4. **Save.** **Copy plan** duplicates a plan for quick seasonal variants.
- **Meal plan:** **EP** (no meals), **CP** (breakfast), **MAP** (half board),
  **AP** (full board).
- The rate typed here is the plan's base price; what a booking charges is the
  rate quoted on the booking (§7).

### 2.10 Guests — `Hotel → Guests`- **+ New guest** → Contact (name*, phone*, email, nationality, city, DOB),
  **ID and visa** (Passport / National ID / Driving License / Other + number,
  visa type/number/expiry), Notes and flags.
- Flags: **VIP** (shown as an amber chip) and **Do not rent** (red — requires
  a reason; the front desk will see it on the guest).
- The right **Visit history** card is calculated from bills — stays, last
  stay, total spent. You never type it.
- Guests can also be created on the fly from the booking screen — but that
  quick-create captures **name, phone and (optionally) nationality**; add ID
  and visa details here afterwards (§5 explains why that matters).

### 2.11 Hotel billing settings — `Settings → Modules` (hotel builds only)
A **Hotel billing** block appears at the bottom of Settings → Modules:

- **Service charge (%)** — posted onto every guest folio when the bill
  settles (0 = off). The guest sees it in the balance *before* settling; the
  real line lands on the bill at settle/check-out and flows into the reports.
- **Minibar check at check-out** — when **Yes**, settling a bill asks staff
  to confirm the minibar was checked; the server refuses the settle without
  that confirmation.

Both are company-wide and saved with **Save Modules**.

**Nav visibility switches:**

- **Website** (Features column, all builds) — **Yes** shows the **Website**
  heading in the nav; **No** hides it. The heading is the only way into the
  `/website` panel (orders, delivery areas, payment options), so keep it
  **Yes** while the shop's online ordering is live.
- The header's **outlet picker** (next to the FY chip) follows
  **Settings → Company → Business has branches?** — **No** (single
  location) removes the picker from the header and hides the branch list
  on that tab; the footer stops showing the branch name too. Set it back to
  **Yes** when a second location is added.

### 2.12 Online booking page — `/book` (public)
The hotel's own booking page, no sign-in needed — share the URL
`http://<server>:5285/book` (or the LAN IP) on Google/social media.

- **Disabled until enabled:** the page and its API answer *not found* until
  the operator sets `"BookingEngine": { "Enabled": true }` in
  `appsettings.Local.json` and restarts the API.
- **Price the default rate plan first** (§2.9): the page offers only the room
  types that plan has a rate for — an unpriced type is simply not listed.
- Guests pick dates → see each type's **rate and worst-night availability**
  (the same numbers the front desk sees) → enter name + phone →
  **Confirm booking**. It lands as a normal **Confirmed / Online**
  reservation in the arrivals list; nothing is charged online, and the phone
  matches repeat bookers to the same guest record.
- Limits enforced by the server: 1–5 rooms, arrival from today up to 366
  days ahead, and the availability gate refuses overbooking.

### 2.13 Banquet setup — `Hotel → Banquet`
The masters behind `Front Desk → Banquet`:

- **Halls** — name (unique), capacity, optional location/notes. Deactivate a
  hall you no longer rent out (existing bookings keep it).
- **Packages** — name, list price, description (e.g. "Wedding Pack A —
  decor + dinner"). The list price is a reference: **every booking carries
  its own negotiated rate**.

- **The bell (hotel builds):** the header's 🔔 shows what needs attention —
  computed alerts that clear themselves when the state does (**arrivals due
  today**, **overdue departures**, **night audit behind**) plus one-off
  **events** like a new online booking or **a room that needs cleaning
  after a check-out**, refreshed every minute. Each event jumps to **its own
  screen** (a cleaning event opens the Housekeeping screen); **Mark all
  read** clears the events only. Nothing to configure — alerts are derived
  from live data, so they can never go stale.

> **Setup checklist:** Currencies ✓ → Exchange rate ✓ → Floors ✓ → Amenities ✓
> → Room Types ✓ → Rooms ✓ → Guest Categories ✓ → Cancellation Policies ✓
> → Rate Plans ✓. Then you are ready to take bookings.

---

## 3. Booking a reservation

**Path:** `Reservations → New booking` (the **New booking** button on the
Room Board / Reservations screens).

### Step 1 — Guest (card "Guest")
1. **Search guest** (type ≥ 2 characters — name, phone or ID) → **Select**
   from the results.
2. No guest yet? **+ New guest** modal → name + phone (+ **nationality**,
   recommended — it powers the foreign-registration warning) → **Create Guest
   and select** (add ID/visa details later from `Hotel → Guests`).
3. Set **Guest category** (auto-filled when you pick a rate plan),
   **Company or agent** (optional), and **Source** (Walk-in / Phone / Online /
   Agent / Other — shown live as a chip at the top).

### Step 2 — Stay (card "Stay")
1. **Rate plan** — picking it auto-fills the guest category and the nightly
   rate for the room types in that plan.
2. **Arrival** (default today) and **Departure** (default tomorrow) — departure
   must be after arrival.
3. **Room type**, **Rooms** count, **Nightly rate** (adjust here if you quote
   a different price), **Adults** / **Children**.

### Step 3 — Advance and notes (optional)
- **Advance deposit** — this is a *proposal* only. Actual money is recorded
  with **Take advance** on the booking (see §4.3); collected money can never be
  overwritten by this field.
- **Special requests** and **Notes** for the desk.

### Step 4 — Summary and confirm
- The right **Summary** card shows: rate plan, `rate × nights × rooms`,
  advance, **Balance**, and the plan's cancellation-policy chip.
- **Confirm booking** → status **Confirmed**, toast
  `Reservation R##### created.`, you land on the Reservations list.
- **Save as hold** → status **Tentative** (e.g. a phone enquiry not yet
  confirmed).

> **Walk-in with no booking?** Go to `Front Desk → Check-in` and use the
> **Walk-in check-in** button — it opens New Booking. After confirming you
> land on the Reservations list; use the row's **Check in** link (or return to
> `Front Desk → Check-in`) to complete arrival.

> **Availability is checked while you book:** as soon as a room type and
> dates are chosen, the Stay card shows **"N of M free for these dates"**
> (worst night — green/amber/red, with any out-of-order rooms noted).
> **Confirm booking** and **Save as hold** are disabled when fewer rooms are
> free than requested — including holds, so two holds can never claim the same
> room. Shortages surface HERE, not at check-in. Holds count against
> availability until their arrival date passes — the night audit then marks
> them NoShow automatically (§7), freeing the rooms.

---

## 4. Managing reservations

**Path:** `Front Desk → Reservations`.

### 4.1 The list
- **Range:** *Arrivals From – To* date pickers (default today → +30 days) —
  change them to see next month's bookings.
- **Status filter pills:** All / Tentative / Confirmed / Checked in /
  Cancelled / No-show.
- Columns: No., Guest (with company/agent), Arrival, Departure, Nights, Rooms,
  Status. A red `Fee …` line under a status means a cancellation/no-show fee
  was charged.

### 4.2 Row actions
| Status | Available actions |
|---|---|
| Tentative | **Edit**, **Confirm**, **Check in**, **No-show**, **Cancel** |
| Confirmed | **Edit**, **Check in**, **No-show**, **Cancel** |
| Checked in (with a stay) | **Open Bill** |
| No-show | **Undo no-show** (back to Confirmed), **Waive fee** (if one was charged) |
| Cancelled | **Waive fee** (if one was charged) |
| Checked out | *(history, read-only)* |

- The **Check in** link works for any Tentative/Confirmed row — including a
  booking arriving later (early check-in). The Check-in screen itself only
  lists *today's* arrivals.
- **Edit** (`/front-desk/reservations/:id`) lets you change dates, adults,
  rooms (multiple room lines with **+ Add room**), notes, and status
  (Confirmed ⇄ Tentative). Summary shows nights, room total, advance,
  cancellation fee, balance → **Save changes**.

### 4.3 Taking an advance (deposit)
On the Edit screen, card **"Advance taken"**:
1. Enter **Amount** received and **Tendered by** (Cash / Card / FonePay QR /
   Credit to company / Bank transfer / Other).
2. **Take advance** → green pill shows the collected total; each entry lists
   mode, reference, time, amount.
3. Mistake? The **✕** on an entry reverses it (with a confirmation).

The **Advance deposit** form field can no longer overwrite what was actually
collected — only this card records real money. Advances can be reversed from
this screen **only while the booking is not checked in**; after arrival there
is no refund action on the booking (the folio has its own payment/refund
flow, §6.3).

### 4.4 Cancelling / no-show
- **Cancel** or **No-show** on the row → the system prices the fee **once**
  from the booking's cancellation policy (§2.8): the free-cancel window
  applies only to cancellations; a no-show is always outside it, but a policy
  with *No-Show Charge = None* charges nothing. Shown as `Fee …` under the
  status and in the Cancellations report.
- The fee is **recorded on the booking** — it is not collected
  automatically. If the guest pays it (or you recover it from an advance),
  record the money as an advance on the booking (§4.3) so the total received
  stays true.
- Re-statusing later **never re-prices** — the first verdict sticks.
- **Wrongly marked?** Use **Undo no-show** on the row to put the booking back
  to Confirmed. **Wrongly charged?** Use **Waive fee** on the row — the
  reason is mandatory, the fee drops to zero, and the reason is recorded on
  the booking (the charge and its waiver both stay on record).
- The night audit's automatic no-show of overdue arrivals prices the fee the
  **same way** as the manual button (§7) — a policy with *No-Show Charge =
  None* charges nothing either way.
- A **Tentative** hold can be cancelled or no-showed **freely** — fees apply
  only to **Confirmed** bookings.

---

## 5. Arrival — check-in

**Path:** `Front Desk → Check-in`.

1. **Left card — "Arriving today · N":** select the arriving guest
   (name · room type · nights · category/company). Empty? No arrivals today —
   a walk-in starts via **Walk-in check-in**.
2. **Guest details** appear read-only: name, phone, nationality, passport,
   visa expiry, departure. An amber chip **"Foreign registration pending"**
   appears when the guest **has a nationality but no ID number and no visa**
   on file:
   - **Recording the guest's ID number (passport etc.) clears the flag.**
   - The quick-create on the booking screen captures name, phone and
     (optionally) nationality — leave nationality blank and no warning can
     appear; ID/visa still go in `Hotel → Guests`.
   - It is a **warning only** — check-in is never blocked, and domestic
     guests' ID is not prompted.
   Treat it as your cue to complete the guest's ID/visa record.
3. **Assign room:** room-number chips show only **Vacant rooms of the
   reserved type** (the type is shown next to each room). (No chip?
   *No vacant room of type X* — rare now that bookings check availability
   (§3); it can still happen if a room went out of order after booking —
   free one up or change the booking's room type.)
4. **Right card — Stay:** shows rate plan, nights, advance paid, balance.
5. Optional: **Print registration card** — opens a printable Guest
   registration card (reservation no., guest, ID/visa, room, dates, rate plan,
   totals, guest & staff signature lines). Print it for the guest's file.
6. **Check in** → toast `Guest checked in.` The guest now appears on the
   Room Board as **Occupied** and on the Check-out list; their **folio
   (Guest Bill)** is auto-created; the foreign-currency conversion for the
   stay is locked in here.
   - A foreign-priced stay with **no exchange rate at all refuses to check
     in**; otherwise the most recent rate on or before the arrival date is
     used. The screen warns you before that happens: a red chip
     **"No exchange rate — check-in will be refused"** when the currency has
     none, an amber **"No rate on or before arrival — the latest rate will be
     applied"** when only newer rates exist, and an amber **"FX rate from
     {date} — enter a fresh rate"** when the applicable rate is **older than
     7 days**. Heed the amber chips — an old rate converts the whole stay at
     that value.

---

## 6. In-house

### 6.1 Room Board — `Front Desk → Room Board`
- Live status pills: **All · Vacant clean · Vacant dirty · Occupied · Out of
  order** (+ **Refresh**, **New booking**).
- Rooms grouped by floor (unassigned floors collect under *Unassigned floor*).
- Tile states: **Out of order** (black) · guest name = **Occupied** (red) ·
  **Vacant dirty** (amber) · **Vacant clean** (green). Overdue guests show
  **Due out**. Occupied tiles have an **Open Bill** shortcut. The status
  pills on top use the same colours (Occupied red, Out of order black).
- Empty board? *"Add them under Hotel → Rooms."*
- The Housekeeping screen uses slightly different words for the same states
  (Waiting/Clean) — they describe the same rooms.

### 6.2 Guest Bills (folios) — `Front Desk → Guest Bills`
- Filter chips **Open / Settled / Void / All** + bill count.
- Columns: Room, Guest, Status, Charges, Paid, Balance → **Open bill**.

### 6.3 The Guest Bill (folio detail) — the money hub
Open a bill from Guest Bills, Room Board, Check-in, or Check-out.

**Bill table:** Item / Qty / Rate / Amount. Room nights appear as `Room`
lines; POS charges appear with their department as a sub-label. Negative
lines (reversals) show red.

**Adding charges (while the bill is Open) — card "Add charge":**
- Type: **Room / Restaurant / Laundry / Service / Other** → Description, Qty,
  Unit price → **Post charge.**
- *This is for manual/minor charges.* Restaurant bills normally arrive here
  automatically from the POS (§6.4).

**Paying and finishing — right card "Bill total":**
- Shows **Total bill · Service charge (when pending) · Advance · Payments ·
  Balance due** and the payment history (refunds show a red **Refund**
  label with a **Refund** button).
- **Service charge:** when the hotel has one configured (§2.11), the balance
  already **includes** it before settling — the totals show a
  *Service charge (N%)* row with the pending amount, and the real line posts
  onto the bill when it settles (or when the guest checks out), so reports
  and the printed bill always carry it.
- Two buttons, one flow — **do not double-enter the same money**:
  1. **Add payment** — records a payment against the bill (partial or full)
     without closing it. Payment mode chips (Cash / Card / FonePay QR /
     Credit to company / Bank transfer / Other) → **Amount** → optional
     **Reference**.
  2. **Settle & check out** — the single finish button. It **records the
     tendered amount as the final payment AND settles the bill and checks the
     guest out in one step** (you never click Add payment first for the same
     money — that would post it twice). Enabled only when the Amount entered
     is **≥ Balance due**. If the hotel requires a **minibar check** (§2.11),
     a confirmation prompt appears first — the server refuses the settle
     without it.
- **Change is automatic:** the settle records **only what the bill is owed** —
  tender more and the excess appears as **Change due** above the buttons and
  goes back to the guest; nothing surplus is ever recorded on the bill.
- **Excess advance** (already paid more than the charges): the balance is
  already zero — settle with any amount and it records nothing; the prepaid
  surplus stays as credit on the bill (advances can only be reversed on the
  booking screen before check-in — §4.3).
- **Excess credit refund:** when the balance goes **negative** (overpaid), an
  **Excess credit** row appears with a **Refund excess** button — the reason
  is mandatory and the money goes back in the tender currently selected on
  the payment-mode chips (default Cash). The bill returns to zero and the
  refund shows as a negative row, like every other correction.
- **Print bill** (any time) — browser print of the guest's bill.

**Corrections (open folios only):**
- **Void** on a charge line — prompt asks *Reason for voiding this charge?*
  (mandatory) → a linked negative **Reversal** line appears on the bill; the
  original keeps a **Voided** pill. Each original can be corrected once.
- **Refund** on a payment — reason mandatory.
- **Void folio** — only allowed when the folio is open **and has no payments**
  yet (a folio with money must be refunded first; a **Settled** folio is
  closed history and cannot be changed at all).
- **Once a bill is Settled it is permanent** — check everything before
  settling.

### 6.4 Charging the restaurant/POS to the room
This is how a dinner at the hotel restaurant reaches the guest's bill:

1. At the POS counter, build the order as usual.
2. On payment, choose the **Room** chip (hotel edition only; enable it under
   *Settings → Payment Modes* if it's hidden).
3. A card appears: *"Charge to room — lands on the guest's folio and is
   collected at check-out."* → **Select in-house room…** → pick
   `{room number} · {guest name}` (only checked-in guests are listed).
4. Complete the payment. The charge posts to that guest's folio **atomically
   with the payment** (single transaction) and shows on their bill at
   check-out.

Guard rails: paying with Room without choosing a room →
*"A room charge must be charged to an in-house room."*; no one checked in →
*"No guest is checked in — only an in-house room can take a charge."*

**Removing a room-charge payment at the counter** corrects the guest's bill
with a linked **reversal** line — the original charge stays for history and a
negative row nets it to zero (the same rule as bill voids). This works only
while the folio is still **open**; once the bill is settled the removal is
refused with a clear message, because a settled bill is permanent.

### 6.5 Housekeeping — `Front Desk → Housekeeping`
- Pills: **Waiting / Clean / Occupied / Out of order.**
- **After check-out:** rooms awaiting cleaning → **Mark clean**.
- **The bell rings for housekeeping:** every check-out writes a
  **"Room … needs cleaning"** notification (unread, naming the room and the
  guest who left) — tapping it in the 🔔 opens **this screen**. It appears
  whether the guest settled at the counter or checked out from the bill.
- **Daily service · occupied rooms:** per-room Done/Pending status →
  **Mark clean** when serviced.
- **Vacant · clean:** **Mark dirty**, **Mark inspected** (final QC), or
  **Out of order** (prompts for a maintenance note).
- **Out of order side card:** shows the note; **Clear OOO** returns the room
  to **Vacant** — its cleaning state is left as it was, so re-check the
  clean/dirty pill after clearing.
- Every change toasts `Room updated.`
- **On a phone** the two panes stack vertically (no sideways scrolling) and
  each row's buttons drop to their own line under the room name.

### 6.6 Stay changes (extend / move / end early)
While the bill is **Open**, the Guest Bill header carries two actions:

- **Extend stay** — prompts for a new expected check-out (`yyyy-mm-dd`; must
  be later than the current date and in the future). It moves the stay **and
  the booking's departure together**, so availability and the occupancy
  reports follow the new date.
- **Move room** — shows the **vacant, clean** rooms as chips; click one to
  move the guest. The bill follows (its room number changes), the old room
  becomes **Vacant + Dirty** for housekeeping, the new room becomes
  **Occupied**. Occupied rooms and rooms not yet cleaned are refused, as is
  moving to the room the guest is already in.
- **End stay early** — just settle at the bill (§6.3) or check out (§8)
  before the expected date; the booking's departure **closes to the day the
  guest actually leaves**, so reports count only the nights kept (a same-day
  in-out keeps the earliest legal date: departure = arrival + 1).

### 6.7 Banquet — `Front Desk → Banquet`
Event bookings against the halls/packages from §2.13:

- **Date range + status pills** (All / Booked / Confirmed / Completed /
  Cancelled) filter the list; each row shows date, time, event, hall,
  customer, pax, rate and status.
- **+ New booking** opens the form: event, hall (required), optional
  package, date, optional start/end times, expected guests, **rate**,
  **advance** (the agreed terms — the desk collects the money outside the
  folio flow), customer, phone, notes.
- **The hall can only hold one live booking per date** — the server refuses
  a double-book with the existing event's name; cancelling a booking frees
  the date again.
- **Status flow:** Booked → **Confirm** → **Complete** (after the event), or
  **Cancel** from either of the first two (with a confirmation). Finished and
  cancelled bookings are terminal — edit is refused, create a new one instead.
- The advance can never exceed the rate; end time must be after start time.

### 6.8 Group Bills (master folio) — `Front Desk → Group Bills`
One named account for a family, group or wedding party that covers several
room bills and settles them **once**:

- **Creating:** from **+ New group bill** on the Group Bills screen (tick the
  open bills it covers) or straight from a Guest Bill with the **Group bill**
  button (prompts for a name). A bill already on a group can't join another.
- **The detail screen** shows every member room (charges, paid, balance),
  the **group total**, and one tender box: enter what the party hands over —
  it is applied to the rooms **in room order**: a room whose share is
  covered **settles immediately** (and its guest checks out), the next takes
  a partial payment until the money runs out, and anything left stays due.
  **Change is never recorded on the group** — surplus goes back to the guest
  (same rule as a single bill).
- **Add bill / Leave** manage membership while bills are open; a **settled**
  bill stays with its group forever (closed history), and each bill keeps its
  own printed bill, payments and reports — the group is the account, not a
  replacement.
- The minibar confirmation (if the hotel requires it) and the Company tender
  apply to the whole group settle.

### 6.9 City Ledger — `Front Desk → City Ledger`
The corporate-account side of **"Credit to company"**:

- **Charging a company:** on a guest bill, pick the **Company** payment
  chip — a **Company (city ledger)** dropdown appears and is required.
  Choose the company; the payment is charged to that company's account
  instead of being treated as money in hand.
- **The ledger screen** lists every company with activity:
  **Charged · Received · Outstanding** (most-owed first). **Open** a company
  to see its entries: each *Charged* line is a guest bill (with its room),
  each *Received* line a receipt.
- **Recording a receipt:** when the company actually pays (cash, bank
  transfer, QR…), enter the amount and tender on the open company's panel →
  **Record receipt**. The receipt cannot exceed the outstanding balance, and
  cannot be taken in *Company* mode (that would cancel itself out).
- Deleting a company does not erase its debt — it stays as
  *(removed company)* until settled.

---

## 7. Night audit — closing the business day

**Path:** `Front Desk → Night Audit`. Run it **once per day** (typically after
midnight), before the new day's work begins.

### Checklist (top card) — what each item means

> The red **"Resolve first"** pills are **advisory — they do not stop the
> audit.** The **Run night audit** button stays enabled and the run proceeds
> regardless. Resolve pending items first for a clean close; the table says
> exactly what happens if you don't.

| Item | Pill when pending | What happens if you run anyway |
|---|---|---|
| **Arrivals not checked in** | `Resolve first` (red) | Arrivals whose date is **before** the business date (yesterday or earlier, still Tentative/Confirmed) are **automatically marked NoShow** — a **Confirmed** booking gets the policy's no-show fee priced exactly like the manual button (policy *None* = free), an expired **Tentative** hold flips **free** (§4.4). Arrivals dated **today** are left untouched; they become overdue tomorrow. |
| **Departures not checked out** | `Resolve first` (red) | Not checked out and not blocked — their room nights still post and they remain in-house. Settle them first for a clean close. |
| **Exchange rate** | `Needs entry` (amber) | Nothing — the audit does not use exchange rates. Enter the rate for today's foreign check-ins instead (§2.2). |
| **Dirty rooms** | `Note` (amber) | Nothing — housekeeping catches up. |
| **Last night's note** | — | Informational. |

The header pill reads **"N item(s) to resolve"** (amber) or
**"Ready to close"** (green) — a summary of the checklist, not a gate.

### Running it
1. Card **Tonight's posting** shows how many room nights and the total to be
   posted.
2. **Run night audit** → toast
   `Night audit run. Business date is now {date}.`
   - Posts one room-night charge per in-house room onto each folio, for every
     night from check-in up to the night being closed — at the **rate quoted
     on the booking, flat** (a rate plan's weekday/season variations are not
     re-applied night by night).
   - A night is never charged twice: re-running (or running after a reopen)
     skips nights that already have a positive, un-reversed room charge.
   - Marks yesterday's unchecked arrivals NoShow with the policy's no-show
     fee priced (see table) and
     advances the **business date**, locking the closed day.
   - **Run it once per day — a second run is refused.** Because the
     business date advances with every run, an accidental double-click
     cannot close tomorrow early either: it comes back as
     `The night audit has already been run for {date} — {next date} has not
     started yet.` Nothing is posted twice; simply run again when that day
     actually arrives.
3. Green pill **Closed for today** appears; **Open hotel reports** jumps to
   the reports screen.

### Undo — `Reopen last audit`
- Click **Reopen last audit** → enter the mandatory reason
  (*"Why reopen the last night audit? It reverses the room charges that audit
  posted (bills already settled are left untouched)."*).
- It posts linked negative reversals of that audit's room charges on every
  **open** bill (originals stay on the bill), removes the day-end row, and
  rolls the business date back so you can run the audit again.
- **Settled bills are left exactly as they are** — a closed bill keeps the
  charges the guest already paid, and a re-run never re-charges those rooms
  (those guests have checked out). You can therefore reopen even after some
  guests have settled; only the still-open bills are corrected.
- No-shows it marked are **not** auto-reverted (it never recorded which ones
  it flipped); re-status those by hand on the Reservations list.

---

## 8. Departure — check-out

**Two supported paths:**

### Path A — settle at the bill (the correct path for any balance)
1. `Front Desk → Guest Bills` → open the guest's bill (or **Open Bill** from
   the Room Board / Check-out list).
2. Review charges with the guest (print via **Print bill**).
3. Enter the final tender (mode + amount ≥ balance) and click
   **Settle & check out** — it records the payment, settles the bill and
   checks the guest out in one step (§6.3). No separate "Add payment" first.
4. The bill becomes **Settled** (permanent).

### Path B — check-out list (prepaid stays only)
`Front Desk → Check-out` shows all in-house guests
(Room, Guest, Checked in, Expected out):
- **Open Bill** to settle first (Path A), or
- **Check out** directly.

> **The direct Check out button checks the balance:** if money is still owed
> it refuses with *"The bill still has a balance … settle it (Front Desk →
> Guest Bills) before checking out."* — an unpaid balance can never be
> stranded on an open bill. Settle at the bill first (Path A); direct
> check-out is for stays already fully settled.

**After departure:** the room shows as **Vacant dirty** on the Room Board →
housekeeping **Mark clean** (→ Vacant clean) → optionally **Mark inspected** →
the room is bookable again.

**Leaving early?** Settle here before the expected date — the booking's
departure closes to the day the guest actually leaves (§6.6), so occupancy
and revenue count only the nights kept.

---

## 9. Reports

**Path:** `Reports → Hotel Reports → …` — **every report is its own
sub-heading** in the Reports dropdown (Daily Occupancy & Revenue, Arrivals
& Departures, In-house Guests, Foreign Guest Register, Revenue by
Department, Cancellations & No-shows, VAT Summary), each opening that
report directly (`/hotel/reports/{id}`); the screen keeps its side panel
too, and `/hotel/reports` opens the hub. Any report can be
**Export**ed as CSV; ranged reports default to the 1st of the month → today.

| Report | What it answers | Range |
|---|---|---|
| **Daily occupancy and revenue** | Occupancy %, ADR, RevPAR, room revenue per day — KPI cards + daily table | Yes |
| **Arrivals and departures** | Who arrived / left on given dates, with statuses | Yes |
| **In-house guests** | Who is in which room right now | No |
| **Foreign guest register** | Passport & visa details of guests who **stayed in the range** (guests on file with a passport or visa; no range = the standing list of everyone on file) | Yes — the inspection register |
| **Revenue by department** | **Rooms + Restaurant & Bar + guest-folio charges** — each folio charge type that moved money (Laundry, Service, Other, manual Restaurant) shows as its own `(folio)` row — net, VAT, gross | Yes |
| **Cancellations and no-shows** | Lost business, with fees charged | Yes |
| **VAT summary** | **Rooms + Restaurant & Bar + Guest folio charges** net sales and VAT (IRD filing) | Yes |

- **Coverage note:** manual folio charges (Laundry / Service / Other /
  Restaurant billed to the room) are included in both reports above — as
  `(folio)` rows in Revenue by Department and as the *Guest folio charges*
  line in the VAT summary. A POS "Charge to room" sale counts **once**, as
  the Restaurant & Bar sale it already is — never twice. Room revenue stays
  on the Rooms row (accrued from reservations).
- **Run report** re-fetches; **Export** downloads
  `daily-occupancy-and-revenue.csv` etc.
- Status pills everywhere: Tentative (grey), Confirmed (amber), CheckedIn
  (ink), CheckedOut (green), Cancelled/NoShow (red).
- The Night Audit screen links straight to these after posting.

---

## 10. Roles & permissions

Hotel features are granted **per role** in `Settings → Roles` (section
**HOTEL** in the matrix — View / Create / Edit / Delete columns):

| Feature | Controls |
|---|---|
| Room Types, Rooms, Amenities (via Rooms) | `Hotel → Rooms / Room Types / Floors & Blocks / Amenities` |
| Rate Plans | `Hotel → Rate Plans` |
| Guest Categories | `Hotel → Guest Categories` |
| Currencies & Rates | `Hotel → Currencies`, `Hotel → Exchange Rates` |
| Cancellation Policies | `Hotel → Cancellation Policies` |
| Guests | `Hotel → Guests` |
| Reservations | New Booking, Reservations list/edit |
| Front Desk | Room Board, Check-in, Check-out, Guest Bills, **Reports** |
| Housekeeping | Housekeeping screen |
| Night Audit | Night Audit screen |
| Banquet | Banquet Setup (halls & packages) + Front Desk → Banquet |

Notes:
- After a role change, **the user must sign out and back in** to see the new
  menu items.
- Access is enforced **server-side** too — a hidden menu item is not the only
  guard; the API returns 403 for anything the role lacks.
- Void, refund and reopen-audit follow the **same** feature permissions as
  their screens — there is no separate manager-level permission. Reports are
  part of the **Front Desk** feature. Grant these deliberately.
- The hotel menus only exist in the **MPOS Hotel edition** build.

---

## 11. Error messages & troubleshooting

| Message / symptom | Meaning & fix |
|---|---|
| *"Your role doesn't have access to this page."* | Missing permission — ask admin (§10), then re-login. |
| *"Select or create a guest."* on booking | Guest card is empty — search or create first. |
| *"Departure must be after arrival."* | Fix the date range. |
| *"Enter at least one room rate."* | Rate plan has no price for any room type — save room types first. |
| *"No vacant room of type X."* at check-in | Bookings check availability (§3), but a room can still be taken after booking (e.g. marked out of order) — free one up or change the booking's room type. |
| *"Foreign registration pending"* chip | Guest has nationality but no ID number & no visa — record the guest's ID in `Hotel → Guests` (it clears the flag). Warning only (§5). |
| *"A room charge must be charged to an in-house room."* (POS) | Room chip used without selecting a room — pick the in-house room. |
| *"No guest is checked in…"* (POS Room chip) | Nobody in-house; use a normal tender instead. |
| *"A reason is required."* on Void/Refund/Reopen | Corrections always need a typed reason. |
| Can't void a folio | It has payments (refund them first) or it's Settled (permanent history). |
| *"The bill still has a balance … before checking out."* | Direct **Check out** refused because money is owed (§8) — settle at the bill first (Path A). |
| *"The guest's bill … is already settled — it can no longer be corrected at the counter."* | You tried to remove a room-charge payment after the bill settled — settled bills are permanent; the charge stays. Correct the POS side separately if needed. |
| Night audit "Resolve first" items pending | They do **not** stop the audit (§7). Resolve them first for a clean close; overdue arrivals auto-flip to NoShow (priced per policy) when you run. |
| Room charge posted twice? | The audit never double-charges; if a mistake was made, **Reopen last audit** (reason), then run again. |
| Audit ran on the wrong day | **Reopen last audit** (reason) → correct the state → run again. Settled bills are left untouched by the reopen (§7). |
| Bill total looks wrong after a correction | Corrections add a linked reversal line (red) — the original stays; both are in the printed bill and reports. |
| Guest handed more money than the balance | The settle records only the balance — the excess shows as **Change due** and goes back to the guest (§6.3). |
| Wrong cancellation/no-show fee | **Waive fee** on the reservation row — reason required; the fee drops to zero and the reason is recorded (§4.4). |
| Guest wrongly marked no-show | **Undo no-show** on the row puts the booking back to Confirmed (§4.4). |
| Menu items missing after a role edit | Sign out and back in. |
| `Reservation R#####` number skipped | Numbers are never reused (cancelled bookings keep theirs) — normal. |

---

## Appendix A — Screen index (routes)

**Front Desk**
| Screen | Route |
|---|---|
| Room Board | `/front-desk/room-board` |
| Reservations | `/front-desk/reservations` |
| Edit reservation | `/front-desk/reservations/:id` |
| New Booking | `/front-desk/new-booking` |
| Check-in | `/front-desk/check-in` |
| Check-out | `/front-desk/check-out` |
| Guest Bills (list) | `/front-desk/folios` |
| Guest Bill (detail) | `/front-desk/folio/:stayId` |
| City Ledger | `/front-desk/city-ledger` |
| Group Bills | `/front-desk/master-folios` |
| Online Booking (public) | `/book` |
| Housekeeping | `/front-desk/housekeeping` |
| Night Audit | `/front-desk/night-audit` |
| Banquet | `/front-desk/banquet` |
| Reports | `/hotel/reports/:reportId?` |

**Hotel setup**
| Screen | Route |
|---|---|
| Rooms | `/hotel/rooms` |
| Room Types | `/hotel/room-types` |
| Floors & Blocks | `/hotel/floors` |
| Amenities | `/hotel/amenities` |
| Rate Plans | `/hotel/rate-plans` |
| Guest Categories | `/hotel/guest-categories` |
| Guests | `/hotel/guests` |
| Currencies | `/hotel/currencies` |
| Exchange Rates | `/hotel/exchange-rates` |
| Cancellation Policies | `/hotel/cancellation-policies` |
| Banquet (halls & packages) | `/hotel/banquet` |

## Appendix B — Status vocabulary

**Reservation:** Tentative (hold) → Confirmed → CheckedIn → CheckedOut,
plus Cancelled and NoShow.
**Folio:** Open → Settled (permanent history), or Void (never any payments).
**Room occupancy:** Vacant / Occupied / OutOfOrder.
**Housekeeping:** Dirty / Clean / Inspected.
**Payment modes:** Cash, Card, FonePay QR, Credit to company, Bank transfer,
Other, and **Room** (hotel edition — charge to folio).
**Meal plans:** EP (no meals), CP (breakfast only), MAP (half board —
breakfast + dinner), AP (full board).
