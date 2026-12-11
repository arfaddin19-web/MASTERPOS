# Aqsa Kitchen — website

Static, dependency-free restaurant website. Plain HTML + CSS + JavaScript —
open `index.html` in any browser, no build step and no npm install required.

The visual theme is **green-first**: lime green is the main colour (it also
signals a halal kitchen), over a soft green wash with deep green text and
yellow-green highlights.

## Structure

```
aqsa-kitchen/
├── index.html        Home: hero, signature dishes, story teaser, hours, reviews
├── menu.html         Menu + basket + checkout (area, payment) + pay step + confirmation
├── track.html        Order tracker (deep-linkable: track.html?code=…)
├── about.html        Story, promises, timeline
├── contact.html      Address/hours/map + contact form (front-end only)
├── css/style.css     All styling (colour variables in :root + ordering + tracking)
├── js/config.js      apiBase + site key (the only file to edit per install)
├── js/main.js        Mobile nav, active link, menu filter, form validation
├── js/order.js       Live menu, cart, checkout, online payment (QR + polling)
├── js/track.js       Tracker lookup and status ladder
└── assets/           Logos, favicon, your photos (see assets/README.md)
```

## Preview it

Double-click `index.html`, or serve the folder locally so relative paths and
future fetches behave like production:

```powershell
npx serve aqsa-kitchen
# or
python -m http.server 8080 --directory aqsa-kitchen
```

## Customise

| What                        | Where                                    |
|-----------------------------|------------------------------------------|
| API address + site key      | `js/config.js` — `apiBase` (leave `''` when the site is served by MasterPOS at `/site/`) and `siteKey` (must equal the server's `WebOrders:SiteKey`) |
| Brand colours | `css/style.css` → `:root` — `--brand` lime green (main theme, fills), `--brand-dark` (text), `--accent` yellow-green, `--leaf` soft green background, `--deep`/`--ink` deep green |
| Logo                        | `assets/logo.svg` (and `assets/favicon.svg`) |
| Dishes, prices & pictures | **LIVE from the product master** — Masters → item: upload the photo and tick "Show on website". Nothing is edited on the site itself (pictures are served by `/api/web/products/{id}/image`); the markup in `menu.html` is only the offline fallback |
| Opening hours               | topbar, footer, `index.html` `#hours`, `contact.html` |
| Address / phone / email     | search for `Pokhara-8, Nepal`, `+977 9818167004`, `order@aqsakitchen@gmail.com` across the four HTML files |
| Photos                      | drop into `assets/` — see `assets/README.md` |
| Google map                  | paste the embed inside `.map-box` in `contact.html` |
| Contact form delivery       | `js/main.js` submit handler (currently shows a message only) |

## Online ordering

The basket on `menu.html` posts straight into MasterPOS — the order appears as an
ordinary open Delivery/Takeaway bill in the POS, and the customer pays **cash on
pickup/delivery** or **online with Fonepay/eSewa** when the shop has those
configured in Settings → Payment Modes.

**Server side (already configured on both installs):**

- `WebOrders` section in the API's `appsettings.json` (`Enabled`, `SiteKey`,
  `MaxOrdersPerWindow`) — full reference in `docs/WEB-ORDERING.md`.
- The site must be served BY MasterPOS at `/site/` (the deploy scripts copy it
  there), which is why `apiBase` is `''` and no CORS is involved.
- Dishes only appear once they are published: Masters → item → **Show on website**.
- **Delivery charges are set by the client** in the POS: **Website → Delivery
  areas** (name, areas covered, charge, minimum order). The checkout offers those
  areas as a dropdown and the server prices the bill from the chosen row — the
  site never sends an amount.
- **Payment options** appear only when the shop has them switched on *and*
  configured (Website → Payment options shows the same verdict in words).

**How it behaves:**

| Situation | What the site does |
|---|---|
| Menu loads | live dishes, prices, photos and categories straight from the POS; filter chips rebuild themselves |
| No items published / server off / feature disabled | static sample menu stays visible with a "call us to order" notice — the page never looks broken |
| Delivery selected | area dropdown (with each charge) + address; the order summary shows items + delivery + total |
| Cash order accepted | basket clears, confirmation shows order number, total and 22-character tracking code, plus a **Track this order** link |
| Fonepay / eSewa order accepted | the **pay step** opens: QR image (eSewa also gets an "Open eSewa" button), status polled every 5 s, then the same confirmation once paid |
| Tracking | `track.html?code=…` shows the status ladder, payment state, items, delivery fee and totals |
| `401` | site key mismatch (`js/config.js` vs `WebOrders:SiteKey`) |
| `404` | `WebOrders:Enabled` is false, or the tracking code is wrong |
| `429` | rate limit (orders:20 per5 min per IP; the pay poll has its own, larger budget) |
| `402` | the MasterPOS licence is expired/locked (the whole POS is locked too) |

Cart contents and recent orders live in the browser's `localStorage` — no
account, no server-side session, nothing to clean up. The basket clears when the
ORDER is accepted (not when the money arrives), so an abandoned payment can
never invite a duplicate order.

## Notes

- Placeholder copy, prices, testimonials and timeline — all marked in the page
  as notes so nothing fake looks final.
- Fonts load from Google Fonts; the site still renders fine offline using the
  serif/system fallbacks.
- All media queries use classic `max-width` syntax (no range syntax) so older
  Android WebViews render the mobile layout correctly.
