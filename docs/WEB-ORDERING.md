# Website ordering (aqsa-kitchen → MasterPOS)

The shop's marketing site (`aqsa-kitchen/`) takes an order and it lands in
MasterPOS as an ordinary open bill — same order-number series, same pricing,
same kitchen flow — plus a `Web.Orders` side row carrying a tracking code.
The customer pays **cash on pickup/delivery**, or **online with Fonepay/eSewa**
when the shop has those configured.

```
browser ──GET  /api/web/menu ──────────────▶ published items (Product.IsOnlineVisible)
        ──GET  /api/web/checkout-options ──▶ delivery areas + payable methods
        ──POST /api/web/orders {siteKey…} ─▶ Party → Order → OrderLines (+Delivery Charge line) → Web.Orders
        ──POST /api/web/orders/{code}/payment/status ─▶ provider poll → OrderPayment
        ──GET  /api/web/orders/{code} ─────▶ the customer's tracking view
                                                              │
                              POS "Open orders" shows it as a normal Delivery/Takeaway
                              bill; the panel moves Received → Preparing → Out for
                              delivery → Delivered, and cancelling cancels the bill.
```

## Endpoints

### Public (`/api/web`, anonymous, `WebOrders:Enabled` → else 404)

| Route | Auth | Notes |
|---|---|---|
| `GET /api/web/menu` | none | Only items that are Active + `TrackInPos` + `IsOnlineVisible` (not Consumable/Raw). Prices straight from `Product.SalePrice`. |
| `GET /api/web/products/{id}/image` | none | The dish's picture, streamed from `Data/product-images`, with the menu's publication filter (an unpublished item's photo is 404 — the id must not become an oracle). `Cache-Control: public, max-age=3600`, **not** rate limited (one request per row). |
| `GET /api/web/checkout-options` | none | Delivery areas (name + charge + minimum) and the payment methods the shop actually offers. |
| `POST /api/web/orders` | **siteKey** (constant time) + `weborders` rate limit | One transaction: every line validated against the live menu first, then Party → bill → delivery-charge line → `Web.Orders`. |
| `POST /api/web/orders/{code}/payment` | siteKey + `weborders` | Starts a Fonepay QR / eSewa intent for that order; the provider is called FIRST and the attempt stored second, so a customer is never shown a QR we are not polling. |
| `POST /api/web/orders/{code}/payment/status` | siteKey + **`webpoll`** | Polls one attempt; idempotent, records the money exactly once. |
| `GET /api/web/orders/{code}/payment/qr.png?reference=…` | none | PNG of the **stored** payload (never re-minted), `Cache-Control: no-store`. |
| `GET /api/web/orders/{code}` | none — the code IS the credential | The tracking view: status ladder, payment, items, delivery fee, totals. |

### Admin (`/api/website`, `[Authorize]`, SPA route `/website`)

| Route | Notes |
|---|---|
| `GET/POST/PUT/DELETE /api/website/delivery-zones` | The delivery AREAS the checkout offers — name, areas covered, charge, minimum order, sort. This is where the client sets pricing by distance. |
| `GET /api/website/orders` | Web orders newest first (both status ladders + whatever the provider last said). |
| `PATCH /api/website/orders/{id}/fulfilment` | Received → Preparing → OutForDelivery → Delivered, or **Cancelled — which also cancels the POS bill** through `OrderService.CancelAsync` (its guards apply: payments, kitchen-released lines). |
| `POST /api/website/orders/{id}/refund` | Takes the money back: every payment on the bill is removed through `RemovePaymentAsync` (same reversal the counter uses) and the web row becomes `Refunded`. Refuses when nothing was recorded, and a closed bill refuses with the service's own message. |

Two rate-limit policies, deliberately separate: `weborders`
(`WebOrders:MaxOrdersPerWindow`, default 20/5 min per IP) for orders and
payment STARTS, and `webpoll` (120/5 min) for the status poll — sharing the
order window with a 5-second poll turned a paying customer into a 429 after
~100 seconds (found live,11 Dec).

## Checkout: delivery charge by area

The customer picks their **delivery area** from a dropdown; the fee is read
from that row SERVER-SIDE — the request carries only the area's id, never an
amount. The charge then goes on the bill as a real **`Delivery Charge`**
Service line (created automatically on first use, or reusing an existing
product with that name), so the counter, the KOT and the journal all see it,
and `Web.Orders.DeliveryFee` snapshots it for the tracker and the panel.

Minimum order is checked against the shelf-price subtotal BEFORE anything is
written: *"The Lakeside area needs a minimum order of 300 — your basket adds
up to 25."* With no areas configured the checkout simply does not offer
delivery.

Areas are managed in **Website → Delivery areas** (`WebsiteHomePage.tsx`);
there is no code change involved in changing a price.

## Checkout: how you pay

`paymentMethod` is `cash` | `fonepay` | `esewa`. Cash means no money moves
online — the rider or counter collects, and `Web.PaymentStatus` stays
`Pending` until somebody settles the bill at the POS.

For the two online providers the order is created FIRST (`paymentRequired:
true`), then:

1. `POST …/payment` mints the provider handle (Fonepay PRN / eSewa booking)
   and stores a `Web.PaymentAttempts` row (Initiated) **with the QR payload**;
2. the site renders that stored payload as a PNG (eSewa also gets a "open
   eSewa" button with the provider's own payment URL) and polls every 5s;
3. on `Paid` the attempt flips, `OrderService.AddPaymentAsync` records the
   money through the SAME path the counter uses (so Day End, journal and
   reports see it identically), `Web.PaymentStatus` → `Paid`.

A provider rejection marks the ATTEMPT Failed but leaves the order `Pending`
— the customer can simply try again (a retry mints a new attempt; references
are unique per company+method). There is **no webhook**: confirmation is
poll-only, exactly like the POS.

Availability has ONE rule, used by checkout-options, order placement and
payment start alike: the mode must be `IsEnabled` **and**
`IsDynamicQrEnabled` in Settings → Payment Modes. The panel's Payment options
tab shows the same verdict in words (*"Switched on, but QR credentials are
not configured yet"*).

### Confirmation without webhooks

The gap webhooks would close: a customer pays, closes the tab, and the
5-second poll dies with them — money taken, order still `Pending`. Instead of
a public callback endpoint (which needs provider configuration and a
internet-reachable server), the two reads that care **reconcile on load**:

- `GET /api/web/orders` (staff panel) and `GET /api/web/orders/{code}`
  (the tracker) first call `RefreshPendingPaymentsAsync(3)` — at most three
  attempts, only those **older than 15 s** and **not checked in the last
  60 s** (an attempt's `ModifiedAtUtc` doubles as "checked at");
- each check is best-effort: a provider that is unreachable, unconfigured or
  slow is skipped and retried on the next read, never breaking the page;
- a settled attempt records the money through `AddPaymentAsync`, exactly as
  the customer's own poll would.

So a paid-but-unobserved order becomes `Paid` the next time anybody looks —
staff or customer — with no provider setup. A true webhook remains possible
later for instant confirmation while nobody is looking.

## Order tracking

`GET /api/web/orders/{code}` + `track.html` (deep-linkable as
`?code=…`, which the confirmation uses). The22-char code is the credential —
lookup is tenant-scoped and compared **ordinally** (SQL Server's default
collation is case-insensitive; these codes are not). The page draws the
ladder (Received → Preparing → Out for delivery → Delivered), the payment
state, the lines with the delivery fee broken out, and the totals.

Status only moves when staff move it in the panel — so the tracker's value
depends on the Website → Orders screen being used.

## Dish pictures are synced from the product master

There is **no photo upload on the website** — by design. The picture a dish
shows is `Product.ImagePath`, the file the operator uploads in Masters → item
(one photo per product, edited once, shown in the POS **and** on the site).
Menu rows render a letter tile behind each photo, so a slow or missing file
degrades to a tidy initial instead of a hole (`js/order.js` + `.menu-row__thumb`).

## Request shapes

`backend/src/MasterPOS.Application/Web/WebOrderDtos.cs`:

```jsonc
// POST /api/web/orders
{
  "siteKey": "<must match server>",
  "customerName": "Ram Bahadur",
  "phone": "9841…",                     // the customer is matched on this
  "fulfilment": "pickup" | "delivery",
  "address": "…",                       // required when delivery
  "customerNote": "no chilli",
  "paymentMethod": "cash" | "fonepay" | "esewa",
  "deliveryZoneId": "<required when delivery — id from checkout-options>",
  "items": [ { "productId": "…", "quantity": 2, "note": null } ]   // 1..30
}
// → { orderNumber, trackingCode, orderType, grandTotal, status, placedAtUtc,
//     paymentMethod, deliveryFee, paymentRequired }
```

## Configuration — `WebOrders` section

```jsonc
"WebOrders": {
  "Enabled": false,        // default OFF: every route answers 404
  "SiteKey": "",           // must match aqsa-kitchen/js/config.js; empty = fail closed
  "CompanyId": "",         // blank → request host (Cloud), else the install's only company
  "BranchId": "",          // blank → the company's primary branch, else its only branch
  "MaxOrdersPerWindow": 20 // orders per 5 minutes per client IP (NOT the poll)
}
```

Loaded ONCE at boot into the `WebOrderOptions` singleton (Program.cs) — the
rate-limiter policies and the controller read the same instance.

## How an anonymous request becomes a real bill

`IOrderService`/`IPartyService` read company/branch/acting-user off the
request's claims, and a website customer has none. `WebOrderIngestService`
(Api/Web) therefore:

1. resolves the **tenant** — `WebOrders:CompanyId` → request host via
   `ITenantResolver` (never `ResolveAsync`: the LOGIN resolver throws
   "Organisation code is required." when a host carries no tenant) →
   the install's only company (error if ambiguous);
2. resolves the **branch** — configured → primary → only;
3. **ensures a website service user** (`Auth.Users` username `website`, role
   `Website` with no permissions, random unloginable password hash) —
   `Order.CashierUserId` is non-null, so a real FK row is mandatory;
4. **impersonates** that principal on the request (`companyId`, `sub`,
   `branchId` claims) so every existing service, the EF tenant filter, the
   audit trail and the Fonepay/eSewa credential lookups behave exactly as they
   do at the counter;
5. runs Party → `CreateAsync` → `AddLineAsync` ×N → (delivery line) →
   `Web.Orders` insert inside **one transaction**.

The principal is minted server-side from configuration, carries no
permissions (there is no `[Authorize]` to satisfy) and dies with the request.

## Publishing a dish

Masters → item → **Show on website** (+ optional website description), i.e.
`Product.IsOnlineVisible`. Nothing else reaches the public menu.

## Stock — the menu never offers what close-bill would refuse

`GET /api/web/menu` carries `available` + `stock` per dish, computed by
`IOrderService.GetStockAsync` with **exactly** the rules `CloseBillAsync`
enforces (same `StockLedgerEntries` sums, same `Company.AllowNegativeStock`
switch, same split: plain Service = nothing behind it, Recipe = its BOM
ingredients, everything else = the product itself). The order route repeats
the check against the QUANTITY REQUESTED (grouped, so two lines of the same
dish count together), so:

- an out-of-stock dish loses its **Add** button and reads *Sold out*;
- ordering it anyway → `400 "'X' is out of stock right now."` with nothing written;
- a shop with `AllowNegativeStock = true` (the local install) sees everything
  available, exactly as its own close-bill behaves.

The company id is a **parameter** of `GetStockAsync`, not read from
`ICurrentUserContext`: the menu request is anonymous, and that context throws
without a principal (found the hard way — the menu500'd).

## Payment status is DERIVED, not just stored

`Web.Orders.PaymentStatus` only moves when the WEBSITE learns something (a
provider confirming a QR). A cash order settled at the counter teaches the
website nothing, so `WebOrderStatus.EffectivePayment` derives the displayed
value: a stored `Refunded`/`Failed` wins, otherwise **fully paid on the bill**
reads as `Paid` whoever collected it. The tracker and the panel both use it —
otherwise a customer who paid cash would be told "Pending" forever.

## The website

| File | Role |
|---|---|
| `js/config.js` | `apiBase` (`''` = same origin — the supported setup), `siteKey`, `currency` |
| `js/order.js` | live menu, cart, checkout (areas + payment + summary), online payment step with QR and polling, confirmation |
| `js/track.js` | the tracker (`track.html?code=…`) |
| `menu.html` | menu + basket drawer + checkout + pay + confirmation |
| `track.html` | order tracker |
| `css/style.css` | ordering + tracking blocks at the bottom |

If the menu or checkout-options fetch fails the site falls back to a "call us"
notice — it never invents a menu, a fee or a payment method.

## Deployment

- **Migrations**: `20261204171702_AddWebOrdering` (12/09) and
  `20261210180046_AddWebCheckout` (`Web.Orders.PaymentMethod` +
  `DeliveryFee`, new `Web.PaymentAttempts`) — both applied to the live
  `MasterPOS` (11/12) and to the cloud DB (via a freshly shipped
  linux-x64 Migrator). Check with `dotnet ef migrations list`.
- `deploy\deploy-local.ps1` step 6/8 copies `aqsa-kitchen` → `wwwroot\site`;
  `deploy\deploy-cloud.ps1` stages the same folder before packing, so both
  targets serve it **same-origin** — no CORS anywhere.
- Enable per install: `WebOrders` section in the live `appsettings.json`
  (local) / `WebOrders__*` env vars in `/etc/masterpos/api.env` (cloud).
  The site key must match on both sides.
- **Caching (bit us 12/10/2026):** `/site/*` files are un-hashed, so they must
  revalidate. Program.cs sends `Cache-Control: no-cache, must-revalidate` for
  every `/site/` path (it already did for HTML and `sw.js`), and `sw.js`
  returns early for `/site/` — without both, the SPA's service worker served
  the previous `js/order.js` stale-while-revalidated and the live menu
  rendered with **no pictures** while the API was already returning
  `imagePath`. Symptom: menu JSON has `imagePath` but the page has zero
  `.menu-row__thumb`.
- **License:** `/api/web` is NOT exempt from the402 license gate, so an
  expired license locks ordering exactly as it locks the POS (seen live on
  11/12 when this machine's licence lapsed).

## Verifying

```powershell
# public surface (no auth)
Invoke-WebRequest http://127.0.0.1:5285/api/web/menu              # 200 [...]
Invoke-WebRequest http://127.0.0.1:5285/api/web/checkout-options  # 200 {deliveryEnabled, zones, methods}
Invoke-WebRequest http://127.0.0.1:5285/api/web/orders/AAAAAAAAAAAAAAAAAAAAAA   # 404 + message

# admin surface (needs a staff token)
Invoke-WebRequest http://127.0.0.1:5285/api/website/delivery-zones -Headers @{Authorization="Bearer $token"}
```

Tests: `WebOrderTests.cs` (13) and `WebCheckoutTests.cs` (11) — disabled=404,
wrong key=401, menu only published items, order → open bill with tracking
code attributed to the `website` user, repeat customer matched by phone,
branded-host tenant resolution, never-500 on an unresolvable host, the three
picture routes, checkout options hiding unconfigured providers, the delivery
charge landing as a `Delivery Charge` line, delivery-without-area and
under-minimum refused before any write, payment-method gating, the tracking
code as the only key, area CRUD (incl. duplicate-name refusal), staff status
moves where **cancelling also cancels the POS bill**, an out-of-stock item
reported and refused, a counter-paid bill reading as Paid then Refunded, and
**a payment that cannot be checked never breaking the tracker or the panel**
(the reconciliation sweep's contract).

## Deliberately not built yet (next slices)

- **Full ops board** — the panel lists orders with a status filter and
  action buttons; a card-per-column board with times and sounds is not built.
- **True payment webhooks** — reconciliation (above) covers the practical gap
  without provider setup; a webhook would only add confirmation while nobody
  at all is looking, and needs each provider's callback configuration.
- **Khalti** — needs merchant credentials and API docs.
- **Delivery zones with live distances** — areas are manual by the client's
  choice; a Google Distance Matrix integration would need an API key and the
  shop's coordinates.
