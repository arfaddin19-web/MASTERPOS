# MasterPOS Cloud Runbook (VPS)

*Created 11/24/2026 from the live provisioning of the trial VPS. This is
the operational record: how the cloud box is laid out, how to deploy, how to
recover. **No secrets live in this file** — every credential is on the
server itself (see below) or in the team's password manager.*

## The box

| | |
|---|---|
| Provider / IP | `163.47.151.148` (user `mposvm`, SSH key `~/.ssh/mposvps_ed25519` on the deploy machine) |
| OS / size | Ubuntu 24.04.5 LTS, 2 vCPU, 4 GB RAM, 50 GB NVMe |
| Public entry | nginx `:80` → `127.0.0.1:5285` (the API; systemd `masterpos-api`) |
| Database | Docker `mssql` (SQL Server 2022, Developer) on `127.0.0.1:1433`, data in the `sqldata` volume, memory-capped 2048 MB |
| TLS | **Let's Encrypt via certbot** for `163.47.151.148.sslip.io` (HTTP-01 through nginx, auto-renewal installed, HTTP 301 → HTTPS). Certbot now co-owns the vhost — it edits `/etc/nginx/sites-available/masterpos` in place (keeps the proxy block, adds the TLS + redirect sections); redeploys of the app never touch nginx. A real domain swaps in by re-running `certbot --nginx -d <domain>` |

**Where secrets live (never in this repo):** `/etc/masterpos/api.env`
(`chmod 600 root:root`) holds `ConnectionStrings__Default` (incl. the SA
password) and `Jwt__SigningKey`; the SA password was set at container
creation. Values are **quoted** in that file so both systemd (its
EnvironmentFile parser) and bash (`source`) can read them — unquoted
values with `;`/spaces break bash sourcing silently.

Also in that file since **12/09/2026**: `WebOrders__Enabled`,
`WebOrders__SiteKey`, `WebOrders__MaxOrdersPerWindow` — the public
website-ordering gate (`GET /api/web/menu`, `POST /api/web/orders`). The
site key must equal `aqsa-kitchen/js/config.js`'s `siteKey`; blank/absent
`Enabled` answers 404 on both routes. Backup from that change:
`/etc/masterpos/api.env.bak-weborders`. Full model: `docs/WEB-ORDERING.md`.

## Hardening (applied 11/24/2026, verified)

- **ufw active**, default deny incoming; only `22/tcp`, `80/tcp`,
  `443/tcp` allowed (MSSQL 1433 + API 5285 are also bound to
  `127.0.0.1` — defence in depth).
- **SSH is key-only**: `PasswordAuthentication no`, `PermitRootLogin no`
  in `/etc/ssh/sshd_config.d/60-masterpos-hardening.conf` (config tested
  with `sshd -t` before reload; key login re-verified afterwards —
  recovery path is the provider's console if the key is ever lost).
- **nginx security headers** (http scope, inherits both vhosts):
  `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`,
  `Permissions-Policy`, HSTS `max-age=31536000`.
- **Auth rate limiting** (code, ships with the deploy that includes it):
  login + agent-enroll are limited to 30 req / 15 s per client IP —
  partitioned by the **last** `X-Forwarded-For` entry (what our nginx
  appended, unforgeable through the proxy); header-less callers (tests,
  direct LAN) are unlimited. Pinned by `AuthRateLimitTests`.

## Branded per-client hostnames (11/24/2026)

Each client can log in from **their own address** with no org code — Cloud
mode resolves the tenant from the request's Host label
(`kathmanducafe.mpossoftware.com` → company slug `kathmanducafe`).

**The org-code field no longer exists at all** (owner decision 2026-12-06,
`docs/PARITY-PLAN.md` D4): every cloud client has a subdomain, a local
install is single-company, so the login form is Username + Password on both.
The *server* still accepts `org` and still answers
`Organisation code is required.` when a Host names no tenant — but the form
now shows guidance instead ("Open your own MasterPOS address — for example
clienta.mpossoftware.com.np"), because there is no box left to type it into.
Pinned by `HostLoginTests` (server) and `LocalOrgLoginTests` (form).

**Adding a client's hostname:**
1. DNS: an `A` record for the client's label → `163.47.151.148`
   (works today under `sslip.io`, e.g.
   `vps-trial-traders.163.47.151.148.sslip.io`; on the future
   `mpossoftware` domain: `kathmanducafe.mpossoftware.com`).
   **Behind Cloudflare (the `mpossoftware.com.np` zone):** one wildcard
   record `*.demo` (A → `163.47.151.148`, proxied) covers every client
   under `…demo.mpossoftware.com.np`; a single record only certifies itself.
2. Certificate (once per hostname — HTTP-01 through nginx; Cloudflare
   proxies `/.well-known` to the origin, so it works with the orange cloud
   on):
   `sudo certbot --nginx -d <hostname> [<hostname2> …] --non-interactive
   --agree-tos --register-unsafely-without-email`
   (LE rate limit: 5 certificates/week per registered base name — put all
   SANs for a client on ONE cert; a real domain can later move to
   DNS-01 wildcard.)
3. Nothing else: nginx's `server_name _` already accepts every hostname and
   proxies `Host` through (`proxy_set_header Host $host`) — which is exactly
   what the resolver reads.
4. **Cloudflare real-IP** (installed 11/24): `/etc/nginx/cloudflare-real-ip.conf`
   sets `set_real_ip_from` (CF's published ranges) + `real_ip_header
   CF-Connecting-IP`, so `$remote_addr` — and therefore the auth rate
   limiter's XFF partition — sees the TRUE client, not Cloudflare's edge.
   Spoof-proof: the substitution only applies when the TCP peer IS a
   Cloudflare range. Verified through the proxy: health 200,
   30×401 → 3×429.

## Layout on the server

```
/opt/masterpos/app/            the deployed API (linux-x64, self-contained)
/opt/masterpos/app/Data/       runtime state INSIDE the app dir: product pictures (carried across swaps!)
/opt/masterpos/app.prev/       previous deploy (one-generation rollback)
/opt/masterpos/migrator/       MasterPOS.Migrator (linux-x64)
/opt/masterpos/backups/        nightly .bak files, 7-day retention
/etc/masterpos/api.env         secrets + ASPNETCORE_ENVIRONMENT=Cloud + Server__Url=127.0.0.1:5285
/etc/systemd/system/masterpos-api.service
/etc/nginx/sites-available/masterpos   (proxy: Host/X-Forwarded-*, 90 s read timeout for agent long-polls)
~/bin/watchdog.sh              cron */2 — 3 failed health checks → systemctl restart
~/bin/backup.sh                cron 02:30 — BACKUP DATABASE → docker cp → host + prune >7 d
/var/log/masterpos/            watchdog/backup logs (dir owned by mposvm)
```

## Deploying (from the Windows dev machine)

```powershell
.\deploy\deploy-cloud.ps1              # frontend + API + tar + scp + swap + health
.\deploy\deploy-cloud.ps1 -SkipFrontend  # API only
```

The script publishes `linux-x64` into **`C:\MASTERPOS\.deploy\cloudapp`** —
an apostrophe-free path on purpose: an MSBuild 8.0.424 bug
(**MSB3094**, Copy-transform collapses to 1 destination) breaks any publish
whose OUTPUT path contains `'` (this machine's `%TEMP%` is under
`C:\Users\Arfad's\`). Strips `appsettings.Local.json`/
`appsettings.Development.json` from the output (the Local file outranks
even env vars in Program.cs), keeps `appsettings.Cloud.json`, swaps
`app` → `app.prev`, restarts, polls `/api/health`.

The swap also **carries runtime state into the new tree**: `Data/` (product pictures — the
only place they live) and `license.dat` are not in the tar, so the script copies them from the
live `app/` into `app.new/` BEFORE the swap (copy, not move — `app.prev` keeps its own copy for
rollback). Without that carry-over the NEXT deploy's `rm -rf app.prev` destroys every uploaded
picture: this exact bug wiped 42 images on 11/24/2026 (DB rows kept, files gone, unrecoverable).
Any new runtime file written under the app dir must be added to the carry-over list in
`deploy-cloud.ps1`.

**Health:** `curl http://127.0.0.1:5285/api/health` →
`{"status":"ok","database":"ok","mode":"Cloud","version":"…"}` (public:
`http://163.47.151.148/api/health`).

## Database / migrations

- Fresh server: the **Migrator baselines** an empty DB (EnsureCreated +
  records all migrations), exactly like on-prem.
- **After a deploy that adds migrations**, run the migrator BEFORE traffic:
  ```bash
  # from the deploy machine
  ssh mposvm@163.47.151.148 "sudo bash -s" <<'EOF'
  set -a; . /etc/masterpos/api.env; set +a
  /opt/masterpos/migrator/MasterPOS.Migrator "$ConnectionStrings__Default"
  EOF
  ```
  (Ship a new migrator build the same way the deploy ships the API:
  `dotnet publish backend/src/MasterPOS.Migrator -r linux-x64 --self-contained
  -o C:\MASTERPOS\.deploy\migrator` → tar → scp → extract.)
- Restore: `sudo docker exec mssql /opt/mssql-tools18/bin/sqlcmd -S localhost
  -U sa -P '<in api.env>' -C -Q "RESTORE DATABASE [MasterPOS] FROM
  DISK='/var/opt/mssql/backups/…'"` (take a `.bak` from
  `/opt/masterpos/backups/` first — copy it into the container with
  `docker cp`).

## First-boot sequence (fresh server, what was actually run)

1. SSH key installed; passwordless sudo for `mposvm` (trial box).
2. `apt install docker.io`; `docker run mcr.microsoft.com/mssql/server:2022-latest`
   with `ACCEPT_EULA`, `MSSQL_PID=Developer`, `MSSQL_MEMORY_LIMIT_MB=2048`,
   `-p 127.0.0.1:1433:1433`, `-v sqldata:/var/opt/mssql`, restart policy.
3. `vps-provision.sh`-equivalent: nginx + site, `/etc/masterpos/api.env`
   (quoted), systemd unit.
4. `deploy\deploy-cloud.ps1`.
5. Run the migrator (above).
6. `POST /api/setup` (first tenant) → org-code login → done.
7. `~/bin/backup.sh` run once by hand to prove it; crontabs installed.

## Verification snapshot (11/24/2026, all green)

- Public `GET /api/setup` → 200 (slug `vps-trial-traders`),
  `POST /api/auth/login` with org → 200 Admin token,
  `GET /api/health` → 200 ok/Cloud, `GET /` → SPA HTML.
- `deploy-cloud.ps1` ran twice back-to-back → `DEPLOY_OK` both times.
- Backup produced `MasterPOS_20261124_*.bak`; watchdog exercised healthy.
- **TLS:** `https://163.47.151.148.sslip.io/api/health` → 200 with a valid
  LE cert (`ssl_verify=0`), HTTP → 301 → HTTPS, auto-renewal scheduled
  (certbot co-owns the nginx vhost; app deploys never touch it).
- **WAN agent QA** (`Temp\opencode\agent-vps-qa.ps1`, 8/8 PASS): local tray
  agent → public TLS → nginx → API → MSSQL — cross-network enrollment,
  heartbeat `Online` on the admin status page, full
  enqueue → lease → ack → `Success`, offline-agent `Pending` survives →
  restart resolves, revocation drops it from the status page.
- **Load** (`Temp\opencode\load-cloud.js`): 20 workers × 30 s mixed
  = 4,339 requests, **141.7 rps, 0 errors**, GET p50 29 ms, login p50
  651 ms; VPS post-test 2.2 GB RAM free, MSSQL inside its 2048 MB cap.

## Backups (two tiers)

1. **On the VPS:** `~/bin/backup.sh` (cron 02:30 UTC) — full
   `BACKUP DATABASE` into the `sqldata` volume → `docker cp` to
   `/opt/masterpos/backups/` (chmod 644 — `docker cp` lands root-owned),
   7-day retention. Tested by hand at provisioning.
2. **Off-box on the deploy machine:** `deploy\backup-pull.ps1` (Task
   Scheduler "MasterPOS VPS Backup Pull", daily 09:15 local = after the
   VPS's nightly run) — scp's any new `.bak` to
   `C:\MASTERPOS\.deploy\vps-backups\` with **30-day local retention**
   (`.deploy/` is gitignored). First run pulled all 3 existing backups.
   Upgrade path: swap scp for `aws s3 sync` once an S3/minio endpoint
   exists.

**Restore drill (passed 11/24):** ad-hoc `backup.sh` → `docker cp` the
`.bak` into the container → `RESTORE DATABASE [MasterPOS_RestoreTest]
FROM DISK=… WITH REPLACE, MOVE 'MasterPOS' TO '…/MasterPOS_RestoreTest.mdf',
MOVE 'MasterPOS_log' TO '…/MasterPOS_RestoreTest_log.ldf'` (the **MOVE is
mandatory** — the backup's internal file paths point at the LIVE
database's files and SQL refuses to overwrite them) → verified
`TABLES=101` against the restored copy → dropped the scratch DB.
Note: the three backups taken *before* the migrator ran restore an empty
shell by design (they predate the schema) — tonight's nightly is the
first with content.

## Monitoring

`deploy\health-monitor.ps1` (Task Scheduler "MasterPOS VPS Health
Monitor", every 5 min **from this machine** — a second vantage point, so
it catches whole-VPS-down which the server's own watchdog cannot): checks
`https://…/api/health` for `status:ok`, logs only state *changes*, and
maintains **`C:\MASTERPOS\.deploy\monitor.ALERT`** while 3+ consecutive
checks fail (~15 min down). Healthy runs clear it. Upgrade path: the
same check into healthchecks.io / an uptime SaaS for real notifications
(no contact channel configured yet).

## Follow-ups (still open)

- Off-box backup upload to object storage (needs an S3-compatible
  endpoint — local two-tier pull is in place meanwhile);
  true blue/green (zero-downtime) instead of stop-swap;
  structured-log/alert sink; rate limits on **reports + per-tenant
  quotas** (auth limiting ships with the next deploy; full
  `AddRateLimiting` sweep is Phase 6); `License:PublicKey` blanking
  already ships in `appsettings.Cloud.json` (Phase 5 replaces it with
  subscription state).
