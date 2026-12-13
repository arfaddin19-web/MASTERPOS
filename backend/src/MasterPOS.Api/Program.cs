using System.IdentityModel.Tokens.Jwt;
using System.Text;
using MasterPOS.Api;
using MasterPOS.Api.Auth;
using MasterPOS.Api.Licensing;
using MasterPOS.Api.Persistence;
using MasterPOS.Api.Printing;
using MasterPOS.Api.Sales;
using MasterPOS.Api.Web;
using MasterPOS.Application;
using MasterPOS.Application.Auth;
using MasterPOS.Application.Common;
using MasterPOS.Application.Printing;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Printing;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

// ASP.NET Core's JWT handler otherwise silently remaps well-known claims on
// validation — "sub" becomes the long ClaimTypes.NameIdentifier URI — so
// HttpCurrentUserContext's FindFirst("sub") would never match what
// JwtTokenService actually put on the token. Disabling this keeps the
// claims exactly as issued on both sides.
JwtSecurityTokenHandler.DefaultMapInboundClaims = false;

// Explicit ContentRootPath, not the default Directory.GetCurrentDirectory():
// running the exe directly from a prompt cd'd into its own folder works
// fine either way, but Windows' Service Control Manager starts a service
// with its working directory set to C:\Windows\System32 — with the
// default, the app would look for appsettings.Local.json and wwwroot
// there and find neither, which is exactly what made this work standalone
// but not as the installed service. AppContext.BaseDirectory is always the
// directory the running assembly actually lives in, regardless of how the
// process was launched.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});

// Lets `sc.exe create` register this exe as a real Windows Service on a
// packaged client install (installer\MasterPOS.iss does that registration —
// this just makes the app speak the Windows Service Control Manager
// protocol when it's actually launched as one). A no-op everywhere else —
// `dotnet run`, the test suite, Docker — so safe to call unconditionally.
builder.Host.UseWindowsService(options => options.ServiceName = "MasterPOS");

// installer\MasterPOS.iss writes the per-client connection string, JWT
// signing key, and backup directory here at install time — appsettings.json
// itself stays a committed placeholder (see its own _comment_* keys). Added
// after CreateBuilder's own default chain, so this is the highest-priority
// source of all (beats appsettings.{Environment}.json *and* env vars) —
// deliberately: it's the one file an on-site install is meant to hold the
// real answer in, so an admin edits it directly rather than an env var
// quietly overriding what it says.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);

// Local-server-per-client model: the connection string comes from
// appsettings (per-install, edited during on-site setup) or an env var —
// never hardcoded, since every client's SQL Server instance differs.
// Blank counts as missing: appsettings.Cloud.json ships an intentionally
// empty Default so a cloud install must take its connection string from its
// secret store (ConnectionStrings__Default) — `??` alone would let "" through
// and fail later at first query with a cryptic provider error instead of
// this message at boot.
var connectionString = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(connectionString))
    connectionString = Environment.GetEnvironmentVariable("MASTERPOS_CONNECTION_STRING");
if (string.IsNullOrWhiteSpace(connectionString))
    throw new InvalidOperationException(
        "No database connection string configured. Set ConnectionStrings:Default " +
        "in appsettings.json (cloud host: leave it blank in appsettings.Cloud.json and " +
        "supply ConnectionStrings__Default from your secret store) or the " +
        "MASTERPOS_CONNECTION_STRING environment variable.");

// SaveChangesInterceptor writes the IRD field-level change trail (AuditTrail)
// and guards against hard-deleting master data — see AuditTrailInterceptor.
// Registered as a service so the AddDbContext factory below can resolve it
// per-scope: the interceptor's injected IHttpContextAccessor then attributes
// each change to the authenticated user of the request that made it.
builder.Services.AddSingleton<AuditTrailInterceptor>();
builder.Services.AddDbContext<MasterPosDbContext>((sp, options) => options
    .UseSqlServer(connectionString)
    .AddInterceptors(sp.GetRequiredService<AuditTrailInterceptor>()));

builder.Services.AddApplication();
builder.Services.AddScoped<ITokenService, JwtTokenService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserContext, HttpCurrentUserContext>();
// Tenant value for the DbContext's global HasQueryFilter (Phase 1). Distinct
// from ICurrentUserContext on purpose: that interface THROWS outside a
// request, this one returns null (= run unscoped) for background scopes and
// the anonymous login/setup paths, which must see every company.
builder.Services.AddScoped<ITenantProvider, HttpContextTenantProvider>();
// Branch value for the DbContext's global branch filter (branch = mini-company).
// Same contract as ITenantProvider: null = unscoped for background/anonymous.
builder.Services.AddScoped<IBranchProvider, HttpContextBranchProvider>();

// TENANT RESOLUTION STRATEGY (roadmap §4.2 rule 2: mode forks live at the
// edges, chosen at startup). OnPrem (the default) resolves nothing and login
// keeps its original username-only lookup; Cloud demands an org code on the
// login form and resolves it to a CompanyId. Registering the strategy HERE —
// rather than branching inside AuthService — is what keeps the auth service
// mode-blind and makes OnPrem byte-for-byte identical to today.
var deploymentMode = builder.Configuration["Deployment:Mode"] ?? "OnPrem";
if (string.Equals(deploymentMode, "Cloud", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddScoped<ITenantResolver, CloudTenantResolver>();
else
    builder.Services.AddScoped<ITenantResolver, OnPremTenantResolver>();
// Per-device identity (X-Device-Id header) — the key the POS terminal lock
// binds sessions/bills to. Null header = legacy client, enforcement no-ops.
builder.Services.AddScoped<IDeviceContext, HttpDeviceContext>();
// Public website ordering (aqsa-kitchen): the two /api/web endpoints. Scoped
// like every other service — it resolves the tenant and mints the website
// service principal PER REQUEST, so nothing about the caller can leak between
// concurrent orders.
builder.Services.AddScoped<WebOrderIngestService>();
builder.Services.AddScoped<BookingIngestService>();

// Direct-to-printer slip delivery: the POS posts plain text slips to a
// persisted SQL Server queue (PrintJobs) and a background service drains it,
// sending each as a raw ESC/POS stream to the Windows printer (default or
// named) — no browser print dialog anywhere, and nothing is lost to a
// restart. RawPrinter is the singleton Win32 wrapper; the queue itself is a
// scoped Application service (IPrintJobService), resolved per-operation
// inside the hosted service via its IServiceScopeFactory.
builder.Services.AddSingleton<RawPrinter>();

// MODE GATE (roadmap §4's print row + protocol §8): the in-process drainer
// is an ONPREM/LocalQueue component only. The effective mode is computed
// ONCE into the PrintQueueMode singleton — Cloud is a hard CloudRelay (a
// cloud process must never winpool: no printers, winspool is Windows-only),
// otherwise PrintJobs:Mode decides (default LocalQueue = today's behaviour,
// byte-for-byte; an OnPrem install may set CloudRelay to hand printing to
// an agent on another box). The agent lease endpoint reads the SAME
// singleton for its 409 gate, so "exactly one drainer per install" cannot
// drift apart between the two call sites. OnPrem stays tenant-safe without
// a GROUP BY because it is single-company BY CONSTRUCTION (setup rejects a
// second company, POST /api/onboarding is Cloud-gated 403).
var printQueueMode = PrintQueueMode.Resolve(
    builder.Configuration["PrintJobs:Mode"], deploymentMode);
builder.Services.AddSingleton(printQueueMode);

// PRINT DISPATCH STRATEGY (§4.2 rule 2 — same fork pattern as ITenantResolver
// above). Keyed on the SAME PrintQueueMode singleton above rather than on
// Deployment:Mode — those two forks used to disagree, and the disagreement
// only bites once an OnPrem install runs PrintJobs:Mode=CloudRelay (the
// unified print path in docs/PARITY-PLAN.md): that process drains NOTHING
// locally, an agent does, so resolving the printer against THIS machine's
// installed printers would validate against the wrong machine. Keying both
// forks on one value makes them agree by construction:
//
//   LocalQueue → this process drains it → validate the name HERE
//                (today's proven OnPrem behaviour, byte-for-byte)
//   CloudRelay  → an agent drains it     → store the name unvalidated, and
//                LocalPrinters() comes from the Printers CRUD instead of
//                this machine (shop-side names — already how Cloud works,
//                so a local install picking printers sees the SAME picker)
//
// The cloud guarantee survives: Cloud is forced to CloudRelay above, so a
// Cloud process always gets CloudEnqueueDispatcher and still never touches
// winspool (roadmap Phase 2).
if (printQueueMode.IsLocalQueue)
    builder.Services.AddSingleton<IPrintDispatcher, LocalPrintDispatcher>();
else
    builder.Services.AddSingleton<IPrintDispatcher, CloudEnqueueDispatcher>();
if (printQueueMode.IsLocalQueue)
    builder.Services.AddHostedService<BackgroundPrintService>();
else
    // CloudRelay boot recovery (protocol §6.4): clears abandoned in-flight
    // rows (a previous LocalQueue era's Printing, or expired leases) — the
    // one-shot twin of the drainer's own startup reset, registered only
    // where the drainer isn't.
    builder.Services.AddHostedService<PrintQueueRecoveryService>();
// The agent protocol itself (enroll / long-poll lease / ack) — available in
// BOTH modes: on LocalQueue it answers 409 to leases (see controller).
builder.Services.AddScoped<IPrintAgentService, PrintAgentService>();
// PrintJobs is only the queue (work in flight); a daily sweep keeps the
// completed/failed history (default 30 days, see "PrintJobs:RetentionDays")
// from accumulating forever. Runs in BOTH modes: pure SQL, no printer, and
// deliberately global — expiring every company's rows on the same install-
// wide schedule is the shared-host behaviour we want (see backend/README
// "Background services and tenancy").
builder.Services.AddHostedService<PrintJobRetentionService>();

// Stale open-order drafts (abandoned POS bills) are auto-cancelled on a schedule
// so the "Open (n)" list only ever shows work in flight -- see
// StaleOpenOrderCleanupService. Same rules as a hand cancel (never orders with
// payments, never kitchen-released items), install-wide like the retention sweep
// above, config "Orders:StaleOpenDays" (default 7, 0 = off). Runs in BOTH modes:
// pure EF, no printer, no request context.
builder.Services.AddHostedService<StaleOpenOrderCleanupService>();

// AUTH RATE LIMITING (public-internet hardening, roadmap Phase 6 pulled
// forward by cloud exposure): the "auth" policy throttles credential
// endpoints (login, agent enrollment) per CLIENT IP — see the policy for
// why the client identity comes from the LAST X-Forwarded-For entry and
// why header-less callers are unlimited.
// WEBSITE ORDERING options, loaded ONCE at boot (WebOrderOptions is a
// singleton: the values decide whether an install accepts website orders at
// all, so reading them per-request would make one config change behave
// differently across a single burst of traffic). The rate-limiter policy below
// and the /api/web controller both read this one instance.
var webOrderOptions = WebOrderOptions.Load(builder.Configuration);
builder.Services.AddSingleton(webOrderOptions);

// BOOKING ENGINE options, loaded ONCE at boot for the same reason
// WebOrderOptions is: whether the public /book page exists is configuration,
// not per-request state. Disabled (the default) → 404 on /api/booking/*.
var bookingEngineOptions = BookingEngineOptions.Load(builder.Configuration);
builder.Services.AddSingleton(bookingEngineOptions);

// PASSWORD RESET (emailed OTP) options, loaded ONCE at boot for the same
// reason WebOrderOptions is: SMTP credentials are configuration, not
// per-request state. Shipped EMPTY on purpose -- there is no mailer anywhere
// in this product and no default an operator could accidentally send from.
// Until Auth:Smtp is filled in, the forgot-password endpoint throws one
// uniform "not configured" error for EVERY username (decided before the
// account lookup, so it cannot become a username oracle) and points at the
// administrator reset instead.
var smtpOptions = new SmtpOptions();
builder.Configuration.GetSection("Auth:Smtp").Bind(smtpOptions);
builder.Services.AddSingleton(smtpOptions);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, ct) =>
    {
        context.HttpContext.Response.ContentType = "application/json";
        await context.HttpContext.Response.WriteAsync(
            """{"message":"Too many attempts — please wait a moment and try again."}""", ct);
    };
    options.AddPolicy("auth", context =>
    {
        // Client identity = the LAST X-Forwarded-For entry: our nginx
        // APPENDS the TCP peer ($proxy_add_x_forwarded_for), so the last
        // entry is the address nginx actually saw — an attacker can prepend
        // fake entries but cannot forge the one our proxy adds. Requests
        // WITHOUT the header (the test suite's TestServer, direct LAN calls
        // to an OnPrem box, loopback) are NOT limited: on the VPS Kestrel
        // binds 127.0.0.1 so nothing external can reach it without going
        // through nginx (which always adds the header).
        var forwarded = context.Request.Headers["X-Forwarded-For"].ToString();
        if (string.IsNullOrWhiteSpace(forwarded))
            return RateLimitPartition.GetNoLimiter("direct");

        var entries = forwarded.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var client = entries[^1];
        return RateLimitPartition.GetFixedWindowLimiter(client, _ =>
            new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromSeconds(15),
                QueueLimit = 0,
            });
    });

    // WEBSITE ORDERING (POST /api/web/orders): one order per basket, so the
    // window is measured in MINUTES, not seconds, and the partition is the
    // real client — the same X-Forwarded-For rule as "auth" (see that policy
    // for why the LAST entry is the trustworthy one). Unlike "auth" this one
    // DOES apply to header-less callers (the LAN case): an ordering endpoint
    // must be rate limited on a direct connection too, because that is exactly
    // how this app is reached inside a shop. The permit count is config so a
    // busy lunch rush — or the test suite, which posts from one address — can
    // be tuned without a rebuild.
    options.AddPolicy("weborders", context =>
    {
        var forwarded = context.Request.Headers["X-Forwarded-For"].ToString();
        string client;
        if (string.IsNullOrWhiteSpace(forwarded))
        {
            client = context.Connection.RemoteIpAddress?.ToString() ?? "local";
        }
        else
        {
            var entries = forwarded.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            client = entries[^1];
        }

        return RateLimitPartition.GetFixedWindowLimiter(client, _ =>
            new FixedWindowRateLimiterOptions
            {
                PermitLimit = webOrderOptions.MaxOrdersPerWindow,
                Window = TimeSpan.FromMinutes(5),
                QueueLimit = 0,
            });
    });

    // PAYMENT STATUS POLLING (POST /api/web/orders/{code}/payment/status).
    // Deliberately a SEPARATE, much larger budget than the order window: the
    // checkout polls every 5 seconds while a customer waits on a QR, which is
    // 60 requests in the same 5 minutes an ORDER window of 20 would refuse —
    // sharing it (the first design) turned a paying customer into a 429 after
    // ~100 seconds. The poll cannot become an oracle either: a reference only
    // resolves against the tracking code the caller already holds.
    options.AddPolicy("webpoll", context =>
    {
        var forwarded = context.Request.Headers["X-Forwarded-For"].ToString();
        string client;
        if (string.IsNullOrWhiteSpace(forwarded))
        {
            client = context.Connection.RemoteIpAddress?.ToString() ?? "local";
        }
        else
        {
            var entries = forwarded.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            client = entries[^1];
        }

        return RateLimitPartition.GetFixedWindowLimiter(client, _ =>
            new FixedWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromMinutes(5),
                QueueLimit = 0,
            });
    });
});

var jwtSection = builder.Configuration.GetSection("Jwt");
// Blank counts as missing (same rule as the connection string below):
// appsettings.Cloud.json ships an intentionally blank SigningKey so a cloud
// install CANNOT boot with the committed placeholder — a publicly-known key
// would let anyone forge tokens for every tenant. The real key arrives via
// the Jwt__SigningKey environment variable from the host's secret store.
var signingKey = jwtSection["SigningKey"];
if (string.IsNullOrWhiteSpace(signingKey))
    throw new InvalidOperationException(
        "No Jwt:SigningKey configured. Every install must set its own — see appsettings.json " +
        "(cloud host: leave it blank in appsettings.Cloud.json and supply Jwt__SigningKey " +
        "from your secret store).");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtSection["Issuer"],
            ValidateAudience = true,
            ValidAudience = jwtSection["Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
        };
    });
builder.Services.AddAuthorization();

// Per-site license (file-based, RSA-signed, machine-bound). Registered before
// the pipeline below so the license middleware and AuthController can both
// resolve it. See MasterPOS.Licensing for the format and the issuing tool in
// MasterPOS.LicenseTool.
builder.Services.AddSingleton<LicenseService>();

// CORS for the frontend. The SPA shipped in wwwroot is same-origin (no CORS
// involved), but a frontend served from elsewhere — the Vite dev server, a
// different host, a WebView origin — needs an explicit policy. Origins come
// from configuration ("Cors:AllowedOrigins", a string array) so each install
// states its own; authentication is NOT weakened by this, the endpoints stay
// bearer-guarded and CORS only relaxes the browser's cross-origin read rules.
var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? Array.Empty<string>();
if (corsOrigins.Length > 0)
{
    builder.Services.AddCors(options =>
    {
        options.AddPolicy("Frontend", policy => policy
            .WithOrigins(corsOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod());
    });
}

// Where Kestrel listens. Defaults to all interfaces on the LAN so phones and
// other POS devices on the same network can reach the API + print queue at
// http://<server-ip>:5285 — see "Server:Url" in appsettings.json.
//
// When Server:HttpsUrl is set (e.g. "https://0.0.0.0:443"), a second HTTPS
// endpoint is added so Android/iOS can access the app over HTTPS and install
// it as a PWA (Chrome requires HTTPS for the install prompt).
var httpUrl = builder.Configuration["Server:Url"] ?? "http://0.0.0.0:5285";
var httpsUrl = builder.Configuration["Server:HttpsUrl"];
var certPath = builder.Configuration["Server:CertPath"];
var certPassword = builder.Configuration["Server:CertPassword"];

builder.WebHost.ConfigureKestrel(options =>
{
    var httpPort = 5285;
    if (Uri.TryCreate(httpUrl, UriKind.Absolute, out var httpUri) && httpUri.Port > 0)
        httpPort = httpUri.Port;
    options.ListenAnyIP(httpPort);

    if (!string.IsNullOrEmpty(httpsUrl) && !string.IsNullOrEmpty(certPath))
    {
        var httpsPort = 443;
        if (Uri.TryCreate(httpsUrl, UriKind.Absolute, out var httpsUri) && httpsUri.Port > 0)
            httpsPort = httpsUri.Port;
        var password = !string.IsNullOrEmpty(certPassword) ? certPassword : "";
        options.ListenAnyIP(httpsPort, listenOpts =>
        {
            listenOpts.UseHttps(certPath, password);
        });
    }
});

builder.Services.AddControllers()
    .AddMvcOptions(o =>
    {
        // GLOBAL agent-token guard (protocol §4.3): a typ=agent JWT is
        // refused on every controller except PrintAgentController — one
        // registration protects all present and future actions.
        o.Filters.Add<AgentTokenGuardFilter>();

        // GLOBAL website-token guard: the mirror rule for typ=web. Without it
        // a visitor's session token (same signing key) would be accepted by
        // every [Authorize] staff endpoint as the tenant's service user.
        o.Filters.Add<WebTokenGuardFilter>();
    })
    .AddJsonOptions(o =>
    {
        // Every persisted timestamp is UTC wall-clock (DateTime.UtcNow /
        // SYSUTCDATETIME), but EF loads datetime2 columns as Kind=Unspecified,
        // so System.Text.Json used to emit them WITHOUT the 'Z' suffix. The
        // browser then parsed them as local time, skewing every elapsed-time
        // and wall-clock display by the machine's UTC offset. Emit true UTC.
        o.JsonSerializerOptions.Converters.Add(new UtcDateTimeJsonConverter());
        o.JsonSerializerOptions.Converters.Add(new UtcNullableDateTimeJsonConverter());
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "MasterPOS API", Version = "v1" });
    // Full names avoid schema-id collisions between same-named DTOs in
    // different feature namespaces (e.g. Reports.PurchaseReturnDto vs
    // Purchase.PurchaseReturnDto).
    options.CustomSchemaIds(type => type.FullName ?? type.Name);

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.ApiKey,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Paste just the token — Swagger adds the \"Bearer \" prefix.",
    });
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" },
            },
            Array.Empty<string>()
        },
    });
});

var app = builder.Build();

// Deployment mode (see "Deployment:Mode" in appsettings.json). Phase 0 only
// logs it — the value is not yet read by any strategy, so OnPrem and Cloud
// behave identically today. Phase 1 wires ITenantResolver / IPrintDispatcher /
// ILicenseSource selection to this key; until then this line is the tripwire
// that shows WHICH mode a host actually booted in (a cloud box accidentally
// running OnPrem defaults is the failure this is meant to make visible).
// Deployment mode (see "Deployment:Mode" in appsettings.json), read once for
// the boot banner. The strategies it selects — ITenantResolver above, and
// later IPrintDispatcher / ILicenseSource — are registered before Build();
// this line is the tripwire showing WHICH mode a host actually booted in (a
// cloud box accidentally running OnPrem defaults is the failure it exists to
// make visible).
app.Logger.LogInformation("MasterPOS starting in {DeploymentMode} mode", deploymentMode);

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// A packaged install (installer\publish.ps1) copies the built frontend
// (frontend/dist) into wwwroot before publishing, so this one process
// serves both the API and the UI on one port — the client opens a single
// URL, nothing else to run. In dev (`npm run dev`) wwwroot doesn't exist —
// Vite serves the frontend separately instead — so this is skipped rather
// than erroring on a missing directory.
//
// UseDefaultFiles/UseStaticFiles run first, as plain (non-endpoint-routing)
// middleware, so a real static file — a JS chunk, a CSS file, an icon —
// gets served immediately and nothing after this point ever sees that
// request. This isn't just style: without an explicit UseRouting() call,
// ASP.NET Core's minimal-hosting model inserts routing/endpoint-execution
// at a position that (confirmed live, twice, moving UseStaticFiles around
// didn't change it) put it BEFORE static files regardless of where
// UseStaticFiles appeared in source — every non-API request, including a
// request for a real, existing .js file, fell through to the SPA fallback
// and got served index.html with a text/html content type, which browsers
// correctly refuse to execute as a JS module ("Failed to load module
// script"). Calling UseRouting() explicitly, at this exact point, removes
// that ambiguity — everything before it is plain middleware that always
// runs in source order, full stop.
var webRootPath = Path.Combine(app.Environment.ContentRootPath, "wwwroot");
var servesFrontend = Directory.Exists(webRootPath);
if (servesFrontend)
{
    // The SPA shell and the service worker must ALWAYS be revalidated. Neither
    // carried a Cache-Control header, so browsers fell back to heuristic
    // freshness (10% of the file's age — for sw.js that was ~6 days) and kept
    // serving a stale index.html: a client hard-refreshed the counter and still
    // ran the previous UI. Hashed files under /assets/ keep their normal
    // caching — their name changes whenever their content does.
    app.Use(async (ctx, next) =>
    {
        ctx.Response.OnStarting(() =>
        {
            var path = ctx.Request.Path.Value ?? string.Empty;
            var isHtml = (ctx.Response.ContentType ?? string.Empty)
                .StartsWith("text/html", StringComparison.OrdinalIgnoreCase);
            // The Aqsa Kitchen site at /site/ ships UNSHED files (js/order.js,
            // css/style.css) that change with every deploy, so they must
            // revalidate too: heuristic freshness served a stale order.js on
            // 12/10/2026 and the live menu silently rendered with no pictures
            // while the API was already returning imagePath for16 dishes.
            var isSite = path.StartsWith("/site/", StringComparison.OrdinalIgnoreCase);
            if (isHtml || isSite || path.Equals("/sw.js", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Response.Headers["Cache-Control"] = "no-cache, must-revalidate";
            }
            return Task.CompletedTask;
        });
        await next();
    });
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

app.UseRouting();

// License gate: while this site has no valid license, every /api request is
// refused with 402 — except the license status/upload endpoints themselves,
// login (so the SPA can show the expiry message instead of a form), and the
// first-run setup API (a fresh install is set up before a license exists).
// Static files (the SPA) still load so the lock screen can render.
var licenseService = app.Services.GetRequiredService<LicenseService>();
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value ?? "";
    if (path.StartsWith("/api", StringComparison.OrdinalIgnoreCase)
        && !path.StartsWith("/api/license", StringComparison.OrdinalIgnoreCase)
        && !path.StartsWith("/api/auth/login", StringComparison.OrdinalIgnoreCase)
        && !path.StartsWith("/api/setup", StringComparison.OrdinalIgnoreCase)
        // Health is exempt so an uptime probe always gets the TRUTH about the
        // process + database even while the site is license-blocked: "locked"
        // and "down" must be separately alertable states, not one 402.
        && !path.StartsWith("/api/health", StringComparison.OrdinalIgnoreCase)
        && licenseService.NeedsBlocking())
    {
        var state = licenseService.GetState();
        context.Response.StatusCode = StatusCodes.Status402PaymentRequired;
        await context.Response.WriteAsJsonAsync(new
        {
            code = "license-required",
            message = state.Message,
            status = state.Status,
        });
        return;
    }
    await next();
});

if (corsOrigins.Length > 0)
    app.UseCors("Frontend");

// No HTTPS redirection: every install runs on the client's own local
// network with no public exposure and no internet-issued certificate to
// redirect to (see README "Deployment model") — the same reasoning that
// already put auth on a bearer JWT instead of a cookie.
app.UseAuthentication();
app.UseAuthorization();
// After UseRouting (endpoint metadata must exist for [EnableRateLimiting]),
// before the endpoints run.
app.UseRateLimiter();
app.MapControllers();

// Only requests that are neither a real static file above nor a real
// controller route land here — SPA client-side routes like /masters on a
// reload. Excludes "api/*" explicitly so a *mistyped* API path still 404s
// instead of silently getting index.html back.
if (servesFrontend)
{
    app.MapFallbackToFile("{*path:regex(^(?!api/).*$)}", "index.html");
}

app.Run();

// Exposed so integration tests can spin the app up via WebApplicationFactory<Program>.
public partial class Program { }
