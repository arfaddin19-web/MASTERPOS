# Website ordering (aqsa-kitchen → MasterPOS)

The shop's marketing site (`aqsa-kitchen/`) takes an order and it lands in
MasterPOS as an ordinary open bill — same order-number series, same pricing,
same kitchen flow — plus a `Web.Orders` side row carrying a tracking code.
The customer pays **cash on pickup/delivery**; nothing is charged online.

```
browser  ──GET  /api/web/menu──────────────▶  published items (Product.IsOnlineVisible)
         ──POST /api/web/orders  {siteKey…}─▶  Party → Order → OrderLines → Web.Orders
                                                              │
                              POS "Open orders" list shows it as a normal
                              Delivery/Takeaway bill; cashier collects cash
                              and closes it exactly like a counter bill.
```

## Endpoints

| Route | Auth | Notes |
|---|---|---|
| `GET /api/web/menu` | none, but404 unless `WebOrders:Enabled` | Only items that are Active + `TrackInPos` + `IsOnlineVisible` (and not Consumable/Raw). Prices straight from `Product.SalePrice`. |
| `GET /api/web/products/{id}/image` | same | The dish's picture, streamed from `Data/product-images`. Applies the **same publication filter** as the menu, so an unpublished item's photo is unreachable (404) — the id may not become an oracle. |
| `POST /api/web/orders` | same, **plus** `siteKey` must match `WebOrders:SiteKey` (constant-time) and `[EnableRateLimiting("weborders")]` | Creates the order inside ONE transaction: every line is validated against the live menu BEFORE anything is written, so a rejected line can never leave a half-built bill. |

### Dish pictures are synced from the product master

There is **no photo upload on the website** — by design. The picture a dish
shows on the site is `Product.ImagePath`, the same file the operator uploads in
Masters → item (one photo per product, edited once, shown in the POS **and** on
the site). `WebMenuItemDto.ImagePath` tells the site which items have one; the
public route above serves the bytes.

Two things make that safe and fast:

- **The POS route is `[Authorize]`** (`GET /api/masters/products/{id}/image`),
  so the anonymous site could never use it — hence the dedicated `/api/web/`
  route, which streams the file with `Cache-Control: public, max-age=3600`.
- **It is deliberately NOT under the `weborders` rate limit**: a menu page fires
  one request per row, and that policy is sized for *orders* (20/5 min) — sharing
  it would blank the thumbnails after the second page view.

Menu rows render a letter tile behind each photo, so a slow or missing file
degrades to a tidy initial instead of a hole (`js/order.js` + `.menu-row__thumb`).

Request shape (`backend/src/MasterPOS.Application/Web/WebOrderDtos.cs`):

```jsonc
{
  "siteKey": "<must match server>",
  "customerName": "Ram Bahadur",
  "phone": "9841…",                    // the customer is matched on this
  "fulfilment": "pickup" | "delivery", // → OrderType Takeaway / Delivery
  "address": "…",                      // required when delivery
  "customerNote": "no chilli",
  "items": [ { "productId": "…", "quantity": 2, "note": null } ]   // 1..30
}
```

Success → `{ orderNumber, trackingCode, orderType, grandTotal, status, placedAtUtc }`.

## Configuration — `WebOrders` section

```jsonc
"WebOrders": {
  "Enabled": false,        // default OFF: both routes answer 404
  "SiteKey": "",           // must match aqsa-kitchen/js/config.js; empty = fail closed
  "CompanyId": "",         // blank → request host (Cloud), else the install's only company
  "BranchId": "",          // blank → the company's primary branch, else its only branch
  "MaxOrdersPerWindow": 20 // orders per 5 minutes per client IP
}
```

Loaded ONCE at boot into the `WebOrderOptions` singleton (Program.cs) — the
rate-limiter policy and the controller read the same instance.

## How an anonymous request becomes a real bill

`IOrderService`/`IPartyService` read company/branch/acting-user off the
request's claims, and a website customer has none. `WebOrderIngestService`
(Api/Web) therefore:

1. resolves the **tenant** — `WebOrders:CompanyId` → request host via
   `ITenantResolver` → the install's only company (error if ambiguous);
2. resolves the **branch** — configured → primary → only;
3. **ensures a website service user** exists (`Auth.Users` username
   `website`, role `Website` with no permissions, random unloginable password
   hash) — `Order.CashierUserId` is non-null, so a real FK row is mandatory;
4. **impersonates** that principal on the request (`companyId`, `sub`,
   `branchId` claims) so every existing service, the EF tenant filter and the
   audit trail behave exactly as they do at the counter;
5. runs Party → `CreateAsync` → `AddLineAsync` ×N → `Web.Orders` insert inside
   **one transaction**, then returns the priced bill.

The principal is minted server-side from configuration, carries no
permissions (there is no `[Authorize]` to satisfy) and dies with the request.

## Publishing a dish

Masters → item → **Show on website** (+ optional website description), i.e.
`Product.IsOnlineVisible`. Nothing else reaches the public menu. Items not
published make the site fall back to a "call us to order" notice.

## The website

| File | Role |
|---|---|
| `js/config.js` | `apiBase` (`''` = same origin — the supported setup), `siteKey`, `currency` |
| `js/order.js` | fetches/rebuilds the menu, cart in localStorage, checkout, confirmation, recent orders |
| `menu.html` | menu + basket drawer + checkout form + confirmation |
| `css/style.css` | ordering block at the bottom (drawer, qty steppers, notice) |

If the menu fetch fails (server off, feature disabled) the static sample menu
stays on screen with a "call us" notice — the site never looks broken.

## Deployment

- **Migration** `20261204171702_AddWebOrdering` (purely additive: 2 columns on
  `Masters.Products` + 3 tables in `Web`) — applied to the live `MasterPOS` on
  12/09/2026. Check with `dotnet ef migrations list`.
- `deploy\deploy-local.ps1` step 6/8 copies `aqsa-kitchen` → `wwwroot\site`;
  `deploy\deploy-cloud.ps1` stages the same folder into the publish before
  packing, so both targets serve it **same-origin** (`http://<server>:5285/site/`,
  cloud `https://<tenant-host>/site/`) — no CORS anywhere.
- Enable per install by adding the `WebOrders` section to the live
  `appsettings.json` (local) / `WebOrders__*` env vars in `/etc/masterpos/api.env`
  (cloud). The site key must match on both sides.
- **Caching (bit us 12/10/2026):** `/site/*` files are un-hashed, so they must
  revalidate. Program.cs now sends `Cache-Control: no-cache, must-revalidate`
  for every `/site/` path (it already did for HTML and `sw.js`), and `sw.js`
  returns early for `/site/` — without both, the SPA's service worker served
  the previous `js/order.js` stale-while-revalidated and the live menu rendered
  with **no pictures** while the API was already returning `imagePath` for every
  dish. Symptom to recognise: `GET /api/web/menu` has `imagePath` but the page
  has zero `.menu-row__thumb`.

## Verifying

```powershell
# menu + site
Invoke-WebRequest http://127.0.0.1:5285/api/web/menu          # 200 []
Invoke-WebRequest http://127.0.0.1:5285/site/menu.html        # 200

# gates (no writes)
# wrong siteKey -> 401, empty basket -> 400 "Your basket is empty."
```

Tests: `backend/tests/MasterPOS.Tests/WebOrderTests.cs` (13) — disabled=404,
wrong key=401, menu only published items, order becomes an open bill with a
22-char tracking code attributed to the `website` user, repeat customer
matched by phone (no duplicate Party), unpublished item / missing address /
empty basket all rejected with nothing written, branded-host tenant
resolution, never-500 on an unresolvable host, and the three picture routes
(published → bytes + content type + cache header, unpublished → 404,
pictureless → 404).

## Deliberately not built yet (next slices)

- **Staff ops board** for `Web.FulfilmentStatus` (Received → Preparing → …);
  today the bill is visible in the ordinary POS open-orders list only.
- **Tracking page** for the customer (the code is returned but nothing reads it).
- **Delivery zones / fees** (`Web.DeliveryZones` exists, no setup UI, zone never sent).
- **Online payment** (eSewa/Khalti) — cash only, by decision.
- **Stock-aware menu** — stock is only asserted at close-bill, so an oversold
  dish opens fine and fails when the cashier settles it.
- **License interaction** — `/api/web` is NOT exempt from the402 license gate,
  so a locked site stops taking orders (consistent with the POS being locked).
