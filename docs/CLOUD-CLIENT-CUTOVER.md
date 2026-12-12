# Cloud client cut-over (on-prem install → your VPS)

The path from "client is entering data on their own box" to "client runs
MasterPOS in the cloud, integrated with their website". Written for the first
client (**Aqsa Kitchen**, `www.aqsakitchen.com.np`) but written per-client, so
the same list runs for #2, #3, …

Companion documents: `docs/CLOUD-RUNBOOK.md` (what the box looks like),
`docs/WEB-ORDERING.md` (the website integration), AGENTS.md for traps.

## The shape of the result

```
client domain ──DNS──▶ your VPS ──nginx──▶ MasterPOS API (127.0.0.1:5285)
                                               ├── /site/          their website
                                               ├── /api/web/*      ordering (same origin)
                                               └── /               POS (staff login)
                                            └── SQL Server (Docker) — ONE company per box
```

Same origin throughout ⇒ `apiBase: ''`, no CORS, no site changes. One company
per VPS ⇒ tenant resolution is unambiguous by construction.

## Phase 1 — finish data entry (client, on-prem)

Nothing to migrate yet; the local install is the source of truth.

- [ ] Products published: Masters → item → **Show on website** (+ photo + website description)
- [ ] Real **delivery areas** entered in Website → Delivery areas (my test area
      "Lakeside — Rs 150, min Rs 300" is a fixture — replace or delete it)
- [ ] **Fonepay credentials** in Settings → Payment Modes (QR gear); eSewa stays
      off unless they want it (their decision: Fonepay dynamic QR only)
- [ ] Company name, branch, fiscal year, VAT, printers as they want them on day one

## Phase 2 — cut over to the cloud

- [ ] **Backup** the local DB (`Settings → Backup`, or `BACKUP DATABASE`) — the
      file is the migration; nothing is transformed on the way over
- [ ] **Provision the VPS**: SQL in Docker, API, nginx, systemd, `api.env`,
      backups, watchdog, hardening — see CLOUD-RUNBOOK §First-boot (today this
      is a manual checklist; a `vps-provision.sh` is the obvious next tool)
- [ ] **Restore** the backup on the VPS (runbook §Database: `RESTORE DATABASE
      [MasterPOS] FROM DISK=…`, SA password from `api.env`)
- [ ] **Licence** — licences are MACHINE-BOUND, so the client's local licence
      does not travel: read `machineHash` from the new box's `/api/license`,
      then `extend-license.ps1 -Client -Fingerprint <hex> -To "<Company>" -Days N`
- [ ] **Slug**: set `Companies.Slug` to the exact DNS label you will serve —
      for `aqsakitchen.com.np` that is **`aqsakitchen`**, NOT the derived
      `aqsa-kitchen` (Setup/Onboarding derive a hyphenated slug from the name;
      pass an explicit slug or update the row)
- [ ] **Enable ordering**: `WebOrders__Enabled="true"` + `WebOrders__SiteKey`
      in `/etc/masterpos/api.env` (site key must match `aqsa-kitchen/js/config.js`)
- [ ] **Ship**: `deploy\deploy-cloud.ps1` (API + site; runs the Migrator for
      any pending migration first — see runbook §Database)
- [ ] **Print**: the VPS has no printers — install the **print agent** on their
      LAN (`POST /api/print/agent/enroll-codes` → agent installer, unchecked
      `agent` task) so KOTs and receipts still print at the counter
- [ ] **DNS + TLS**: A record → VPS; `certbot --nginx -d <apex> -d www.<apex>`
      (one cert, all SANs); vhost `server_name <apex> www.<apex>` with
      `www → apex`301 — see "the www trap" below
- [ ] **Verify** (runbook probes): `/api/health`, `/site/menu.html`,
      `/api/web/menu`, `/api/web/checkout-options`, and one real order placed
      through the site then cancelled from the panel

## The `www` trap (why the redirect matters)

Tenant resolution reads the **first DNS label** of the host and deliberately
rejects `www` (pinned by `HostLoginTests`). On `www.aqsakitchen.com.np`:

- website ordering still works (falls back to "the box's only company" — safe
  while there IS only one), but
- **staff login fails** — the host names no tenant, the server answers
  "Organisation code is required", and the form no longer has an org field.

So: serve the **apex** and301-redirect `www` to it. Then the label is
`aqsakitchen`, the tenant resolves, staff log in with username + password only,
and the slug must be exactly `aqsakitchen` to match.

## Phase 3 — after cut-over

- [ ] Local box becomes dev/backup (keep it until the client has run a full
      trading day on the cloud, then decide)
- [ ] Nightly backups + monitoring verified on the new box (runbook §Backups/§Monitoring)
- [ ] Website live: run one real order end-to-end (site → POS → panel → cancel/refund)
