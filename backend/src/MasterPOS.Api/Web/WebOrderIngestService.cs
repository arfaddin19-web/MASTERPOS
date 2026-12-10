using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using MasterPOS.Application.Auth;
using MasterPOS.Application.Common;
using MasterPOS.Application.Masters;
using MasterPOS.Application.Sales;
using MasterPOS.Application.Web;
using MasterPOS.Domain.Auth;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Web;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Api.Web;

/// <summary>Where a published item's picture sits on disk and how to label it
/// for the browser — the website menu's thumbnail source.</summary>
public sealed record PublishedImage(string FullPath, string ContentType);

/// <summary>
/// The bridge between the public website and the POS: turns
/// <c>POST /api/web/orders</c> into an ordinary open MasterPOS bill, exactly as
/// if a cashier had keyed it — same order number series, same pricing and
/// offers, same business-day guard, same stock rules — plus a
/// <see cref="WebOrder"/> side row carrying the tracking code.
///
/// THE IMPERSONATION TRICK (and why it is safe): <see cref="IOrderService"/>
/// and <see cref="IPartyService"/> read <see cref="ICurrentUserContext"/> —
/// company, branch, acting user — off the request's claims, because on a
/// website order there IS no logged-in person to read. So this service
/// resolves the tenant itself (config → request host → the install's only
/// company), resolves its branch, ensures a dedicated *website service user*
/// exists, and then builds that principal for the scope of this request
/// before calling the ordinary services. Nothing about the principal can be
/// influenced by the caller: it is minted server-side from configuration,
/// carries no permissions of its own (there is no [Authorize] to satisfy), and
/// dies with the request. The alternative — reimplementing order creation
/// without the guards — would fork order numbering and pricing, which is the
/// kind of duplication that rots.
///
/// ATOMICITY: everything after the impersonation runs inside ONE transaction
/// on the request's scoped DbContext, so a rejected line can never leave a
/// half-built order behind (the customer would see an error while the kitchen
/// saw a bill with three of their five items).
/// </summary>
public sealed class WebOrderIngestService
{
    private const string ServiceUsername = "website";
    private const string ServiceRoleName = "Website";
    private const string ServiceFullName = "Website Orders";

    private const int MaxItems = 30;
    private const decimal MaxQuantity = 99m;
    private const int MaxNoteLength = 300;      // Order.Note
    private const int MaxLineNoteLength = 120;  // OrderLine.Note
    private const int MaxAddressLength = 400;  // WebOrder.DeliveryAddress
    private const int MaxCustomerNoteLength = 500;
    private const int MaxPhoneLength = 30;
    private const int MaxNameLength = 120;
    private const int TrackingCodeLength = 22;
    private const string TrackingAlphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    private readonly MasterPosDbContext _db;
    private readonly IOrderService _orders;
    private readonly IPartyService _parties;
    private readonly IPasswordHasher<User> _passwordHasher;
    private readonly ITenantResolver _tenantResolver;
    private readonly WebOrderOptions _options;
    private readonly IHttpContextAccessor _http;

    public WebOrderIngestService(
        MasterPosDbContext db,
        IOrderService orders,
        IPartyService parties,
        IPasswordHasher<User> passwordHasher,
        ITenantResolver tenantResolver,
        WebOrderOptions options,
        IHttpContextAccessor http)
    {
        _db = db;
        _orders = orders;
        _parties = parties;
        _passwordHasher = passwordHasher;
        _tenantResolver = tenantResolver;
        _options = options;
        _http = http;
    }

    /// <summary>Published menu: online-visible, active, POS-sellable items
    /// for one company. Anonymous callers get exactly this — never raw
    /// <c>Products</c>.</summary>
    public async Task<IReadOnlyList<WebMenuItemDto>> GetMenuAsync(CancellationToken ct = default)
    {
        var companyId = await ResolveCompanyIdAsync(ct);

        var items = await (
            from p in _db.Products.AsNoTracking()
            where p.CompanyId == companyId
                  && !p.IsDeleted
                  && p.IsActive
                  && p.IsOnlineVisible
                  && p.TrackInPos
                  // Consumable/Raw are internal inputs — AddLineAsync refuses
                  // them at the POS, so the site must not offer them either.
                  && p.ProductType != ProductType.Consumable
                  && p.ProductType != ProductType.Raw
            orderby p.SortOrder ?? 0, p.Name
            select new WebMenuItemDto(
                p.Id,
                p.Name,
                p.OnlineDescription,
                p.SalePrice,
                p.Category != null ? p.Category.Name : null,
                p.ImagePath,
                p.SortOrder ?? 0)
        ).ToListAsync(ct);

        return items;
    }

    /// <summary>On-disk picture of a PUBLISHED item, for the website's menu
    /// thumbnails — the same file the POS uploads, so a dish's photo is edited
    /// once, in the product master, and both places show it.
    ///
    /// Returns null (→ 404) when the item is not published, has no picture, or
    /// the file is gone: an anonymous caller must not be able to fetch a photo
    /// of an item the shop has NOT put online, so this repeats the menu's
    /// publication filter rather than trusting the id.</summary>
    public async Task<PublishedImage?> GetPublishedImageAsync(Guid productId, CancellationToken ct)
    {
        var companyId = await ResolveCompanyIdAsync(ct);

        var storedName = await (
            from p in _db.Products.AsNoTracking()
            where p.Id == productId
                  && p.CompanyId == companyId
                  && !p.IsDeleted
                  && p.IsActive
                  && p.IsOnlineVisible
                  && p.TrackInPos
                  && p.ProductType != ProductType.Consumable
                  && p.ProductType != ProductType.Raw
                  && p.ImagePath != null
            select p.ImagePath
        ).FirstOrDefaultAsync(ct);

        if (string.IsNullOrEmpty(storedName)) return null;

        // ImagePath is data, never a path we may trust to stay inside the
        // storage root — strip any directory part before combining.
        var path = System.IO.Path.Combine(
            ProductService.ImageStorageRoot, System.IO.Path.GetFileName(storedName));

        if (!System.IO.File.Exists(path)) return null;

        var contentType = System.IO.Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            _ => "image/jpeg",
        };

        return new PublishedImage(path, contentType);
    }

    /// <summary>Place one order. Throws <see cref="AppException"/> for every
    /// customer-fixable problem (the controller turns those into 400s).</summary>
    public async Task<CreateWebOrderResponse> PlaceAsync(CreateWebOrderRequest request, CancellationToken ct = default)
    {
        ValidateShape(request);

        // --- Resolve WHOSE data this is, before anything is written ---------
        var companyId = await ResolveCompanyIdAsync(ct);
        var branchId = await ResolveBranchIdAsync(companyId, ct);
        var websiteUserId = await EnsureWebsiteUserAsync(companyId, branchId, ct);

        // From here on the request looks exactly like an ordinary signed-in
        // request, so every existing service behaves byte-for-byte as it does
        // at the counter (tenant filter, branch filter, audit attribution).
        Impersonate(companyId, branchId, websiteUserId);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        // Validate the cart against the LIVE menu first, while there is still
        // nothing to roll back.
        await AssertProductsAreSellableAsync(companyId, request.Items!, ct);

        var isDelivery = IsDelivery(request.Fulfilment!);
        var customerId = await ResolveCustomerAsync(
            companyId, branchId, request.CustomerName!.Trim(), request.Phone!.Trim(),
            isDelivery ? request.Address : null, ct);

        var orderType = isDelivery ? OrderType.Delivery : OrderType.Takeaway;
        var order = await _orders.CreateAsync(
            new CreateOrderRequest(
                orderType.ToString(),
                TableId: null,
                GuestCount: null,
                CustomerId: customerId,
                Note: BuildOrderNote(request, isDelivery),
                // Null terminal = the web order is not tied to a counter: no
                // device lock, no POS-session gate, and it collects cash at
                // handover instead of at a till.
                TerminalName: null),
            ct);

        foreach (var line in request.Items!)
        {
            await _orders.AddLineAsync(
                order.Id,
                new AddOrderLineRequest(
                    line.ProductId,
                    line.Quantity,
                    Truncate(line.Note?.Trim(), MaxLineNoteLength)),
                ct);
        }

        var trackingCode = await NewTrackingCodeAsync(companyId, ct);
        var placedAt = DateTime.UtcNow;

        _db.WebOrders.Add(new WebOrder
        {
            CompanyId = companyId,
            OrderId = order.Id,
            WebCustomerId = null,               // guest checkout: no account needed
            DeliveryZoneId = null,               // zones are configured per shop, not yet
            DeliveryAddress = isDelivery
                ? Truncate(request.Address!.Trim(), MaxAddressLength)!
                : "Pickup",
            Phone = request.Phone!.Trim(),
            TrackingCode = trackingCode,
            FulfilmentStatus = WebFulfilmentStatus.Received,
            PaymentStatus = WebPaymentStatus.Pending,   // cash on delivery/handover
            CustomerNote = Truncate(request.CustomerNote?.Trim(), MaxCustomerNoteLength),
            PlacedAtUtc = placedAt,
        });
        await _db.SaveChangesAsync(ct);

        await tx.CommitAsync(ct);

        // Totals AFTER the lines exist (offers and VAT recalculate per line).
        var final = await _orders.GetAsync(order.Id, ct);
        return new CreateWebOrderResponse(
            final.OrderNumber,
            trackingCode,
            final.OrderType,
            final.GrandTotalAmount,
            final.Status,
            placedAt);
    }

    // ------------------------------------------------------------------
    // Validation (all customer-fixable → AppException → 400)
    // ------------------------------------------------------------------

    private static void ValidateShape(CreateWebOrderRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.CustomerName) || request.CustomerName.Trim().Length > MaxNameLength)
            throw new AppException("Please tell us your name.");
        if (string.IsNullOrWhiteSpace(request.Phone) || request.Phone.Trim().Length > MaxPhoneLength)
            throw new AppException("Please give a phone number we can call you on.");
        if (!IsFulfilment(request.Fulfilment))
            throw new AppException("Choose pickup or delivery.");
        if (IsDelivery(request.Fulfilment) && string.IsNullOrWhiteSpace(request.Address))
            throw new AppException("A delivery address is needed for delivery orders.");
        if (request.CustomerNote != null && request.CustomerNote.Trim().Length > MaxCustomerNoteLength)
            throw new AppException("Your note is too long — please keep it under 500 characters.");

        if (request.Items == null || request.Items.Count == 0)
            throw new AppException("Your basket is empty.");
        if (request.Items.Count > MaxItems)
            throw new AppException($"An order can hold at most {MaxItems} lines.");

        foreach (var line in request.Items)
        {
            if (line.ProductId == Guid.Empty)
                throw new AppException("One of the items in your basket is not available.");
            if (line.Quantity <= 0)
                throw new AppException("Quantities must be at least 1.");
            if (line.Quantity > MaxQuantity)
                throw new AppException($"The maximum quantity per item is {MaxQuantity:0}.");
        }
    }

    private static bool IsFulfilment(string? value)
        => value != null && (value.Trim().Equals("pickup", StringComparison.OrdinalIgnoreCase)
                          || value.Trim().Equals("delivery", StringComparison.OrdinalIgnoreCase));

    private static bool IsDelivery(string value)
        => value.Trim().Equals("delivery", StringComparison.OrdinalIgnoreCase);

    /// <summary>Every requested line must exist AND be published to the web.
    /// Checked in ONE query so a bad id can't be discovered half-way through
    /// creating the bill.</summary>
    private async Task AssertProductsAreSellableAsync(
        Guid companyId, IReadOnlyList<WebOrderLineRequest> lines, CancellationToken ct)
    {
        var ids = lines.Select(l => l.ProductId).Distinct().ToList();
        var found = await (
            from p in _db.Products.AsNoTracking()
            where ids.Contains(p.Id) && p.CompanyId == companyId && !p.IsDeleted
            select new
            {
                p.Id, p.Name, p.IsActive, p.TrackInPos, p.IsOnlineVisible, p.ProductType,
            }).ToListAsync(ct);

        var byId = found.ToDictionary(p => p.Id);
        foreach (var id in ids)
        {
            if (!byId.TryGetValue(id, out var p))
                throw new AppException("One of the items in your basket is no longer available.");
            // Same message for "never published" and "taken down since you
            // added it" — the public site must not become a product oracle.
            if (!p.IsActive || !p.TrackInPos || !p.IsOnlineVisible
                || p.ProductType is ProductType.Consumable or ProductType.Raw)
                throw new AppException($"'{p.Name}' is no longer available.");
        }
    }

    // ------------------------------------------------------------------
    // Tenant / branch / service user
    // ------------------------------------------------------------------

    private async Task<Guid> ResolveCompanyIdAsync(CancellationToken ct)
    {
        if (_options.CompanyId is Guid configured)
        {
            var exists = await _db.Companies.AsNoTracking()
                .AnyAsync(c => c.Id == configured && !c.IsDeleted, ct);
            if (!exists)
                throw new AppException("WebOrders:CompanyId does not match a company on this install.");
            return configured;
        }

        // Branded host (Cloud) → that tenant. ResolveHostAsync NEVER throws —
        // unlike ResolveAsync, which answers "Organisation code is required."
        // when the host carries no tenant, because that contract belongs to
        // the LOGIN form (there is an org field to demand). A website request
        // has no org field: an unresolvable host simply falls through to the
        // single-company rule below.
        var http = HttpContextOrThrow();
        var hostTenant = await _tenantResolver.ResolveHostAsync(http.Request.Host.Value, ct);
        if (hostTenant is not null)
        {
            // HostTenantInfo carries the slug, not the id (it exists to brand
            // the login page), so finish the lookup here: Companies is the
            // tenant root and carries no CompanyId, so no filter hides it.
            var bySlug = await _db.Companies.AsNoTracking()
                .Where(c => c.Slug == hostTenant.Slug && !c.IsDeleted)
                .Select(c => (Guid?)c.Id)
                .FirstOrDefaultAsync(ct);
            if (bySlug is Guid resolved) return resolved;
        }

        // OnPrem: exactly one company, unambiguous by construction.
        var companies = await _db.Companies.AsNoTracking()
            .Where(c => !c.IsDeleted)
            .OrderBy(c => c.Name)
            .Select(c => c.Id)
            .Take(2)
            .ToListAsync(ct);

        if (companies.Count == 0)
            throw new AppException("This install has no company set up yet.");
        if (companies.Count > 1)
            throw new AppException(
                "More than one company is installed — set WebOrders:CompanyId, or call this endpoint from the shop's branded host.");

        return companies[0];
    }

    private async Task<Guid> ResolveBranchIdAsync(Guid companyId, CancellationToken ct)
    {
        if (_options.BranchId is Guid configured)
        {
            var ok = await _db.Branches.AsNoTracking()
                .AnyAsync(b => b.Id == configured && b.CompanyId == companyId && !b.IsDeleted && b.IsActive, ct);
            if (!ok)
                throw new AppException("WebOrders:BranchId does not match an active branch of that company.");
            return configured;
        }

        // Primary branch first, then the rest — a single-branch install gets
        // its only branch either way.
        var branches = await _db.Branches.AsNoTracking()
            .Where(b => b.CompanyId == companyId && !b.IsDeleted && b.IsActive)
            .OrderByDescending(b => b.IsPrimary)
            .ThenBy(b => b.Name)
            .Take(2)
            .ToListAsync(ct);

        if (branches.Count == 0)
            throw new AppException("The shop has no active branch, so website orders cannot be routed.");
        return branches[0].Id;
    }

    /// <summary>
    /// The dedicated "website" service user. Created once, on the first
    /// website order, so every bill and audit row carries a real FK-able user
    /// (<c>Order.CashierUserId</c> is non-null — a synthetic id fails the save)
    /// that a human never signs in as: its password is a random hash with no
    /// known plaintext, so the login form cannot reach it even by guessing.
    /// </summary>
    private async Task<Guid> EnsureWebsiteUserAsync(Guid companyId, Guid branchId, CancellationToken ct)
    {
        var existing = await _db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.CompanyId == companyId && !u.IsDeleted && u.Username == ServiceUsername, ct);
        if (existing != null)
        {
            if (!existing.IsActive || existing.DefaultBranchId != branchId)
            {
                var toFix = await _db.Users.FirstAsync(
                    u => u.Id == existing.Id && !u.IsDeleted, ct);
                toFix.IsActive = true;
                toFix.DefaultBranchId = branchId;
                await _db.SaveChangesAsync(ct);
            }
            return existing.Id;
        }

        var role = await _db.Roles.AsNoTracking()
            .FirstOrDefaultAsync(r => r.CompanyId == companyId && !r.IsDeleted && r.Name == ServiceRoleName, ct);
        if (role == null)
        {
            // Deliberately a role with NO permissions: nothing in the request
            // pipeline asks this user for permission (there is no [Authorize]),
            // and if somebody ever did sign in as "website" they would be able
            // to do nothing. DefaultRolesService backfills the explicit
            // no-access rows when the roles screen next opens.
            role = new Role { CompanyId = companyId, Name = ServiceRoleName, IsSystemRole = false };
            _db.Roles.Add(role);
            await _db.SaveChangesAsync(ct);
        }

        var user = new User
        {
            CompanyId = companyId,
            RoleId = role.Id,
            FullName = ServiceFullName,
            Username = ServiceUsername,
            // Real Identity-format hash of a 32-byte random value: no one
            // knows the plaintext, so the stored hash is valid but useless.
            PasswordHash = _passwordHasher.HashPassword(
                new User { Username = ServiceUsername },
                Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))),
            DefaultBranchId = branchId,
            IsActive = true,
        };
        _db.Users.Add(user);
        await _db.SaveChangesAsync(ct);
        return user.Id;
    }

    /// <summary>
    /// Builds the website principal on the CURRENT request. Called only after
    /// the company/branch/service user have been resolved from configuration —
    /// none of it comes from the caller.
    /// </summary>
    private void Impersonate(Guid companyId, Guid branchId, Guid userId)
    {
        var http = HttpContextOrThrow();

        var identity = new ClaimsIdentity(new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("companyId", companyId.ToString()),
            new Claim("branchId", branchId.ToString()),
            new Claim("typ", "web"),
            new Claim("role", "Web"),
        }, authenticationType: "WebOrders");

        http.User = new ClaimsPrincipal(identity);
        // The branch memo (HttpCurrentUserContext) may already hold a value
        // from an earlier read on this request — clear it so the claims win.
        http.Items.Remove("masterpos.resolvedBranchId");
    }

    // ------------------------------------------------------------------
    // Customer (Party) and tracking code
    // ------------------------------------------------------------------

    /// <summary>Find the customer by PHONE (the one thing that identifies a
    /// repeat caller), else create the minimal Party the POS expects. The
    /// phone given at checkout always wins for delivery — it is the number the
    /// rider calls — so it is snapshotted on the WebOrder row regardless.</summary>
    private async Task<Guid?> ResolveCustomerAsync(
        Guid companyId, Guid branchId, string name, string phone, string? address, CancellationToken ct)
    {
        var existing = await _db.Parties.AsNoTracking()
            .Where(p => p.CompanyId == companyId
                        && !p.IsDeleted
                        && p.Phone == phone
                        && (p.PartyType == PartyType.Customer || p.PartyType == PartyType.Both))
            .OrderByDescending(p => p.IsActive)
            .ThenBy(p => p.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);
        if (existing != null) return existing.Id;

        var created = await _parties.CreateAsync(
            new UpsertPartyRequest(
                PartyType: "Customer",
                Name: name,
                Phone: phone,
                Email: null,
                Address: address,
                VatOrPanNumber: null,
                OpeningBalanceAmount: 0m,
                OpeningBalanceType: "Dr",
                CreditLimit: null,
                IsMember: null,
                Grade: null),
            ct);
        return created.Id;
    }

    private async Task<string> NewTrackingCodeAsync(Guid companyId, CancellationToken ct)
    {
        var buffer = new byte[TrackingCodeLength];
        for (var attempt = 0; attempt < 5; attempt++)
        {
            RandomNumberGenerator.Fill(buffer);
            var code = new string(buffer.Select(b => TrackingAlphabet[b % TrackingAlphabet.Length]).ToArray());

            var taken = await _db.WebOrders.AsNoTracking()
                .AnyAsync(w => w.CompanyId == companyId && w.TrackingCode == code, ct);
            if (!taken) return code;
        }
        // 62^22 keys with 5 draws — this is unreachable in practice; a
        // collision exhaustion would rather fail the order than hand out a
        // code that resolves to somebody else's bill.
        throw new AppException("Could not allocate a tracking code — please try again.");
    }

    // ------------------------------------------------------------------

    private static string BuildOrderNote(CreateWebOrderRequest request, bool isDelivery)
    {
        // The POS open-orders list shows Order.Note, and it does NOT join to
        // Web.Orders — so the human details a cashier needs must live here.
        var parts = new[]
        {
            "WEB ORDER",
            request.CustomerName!.Trim(),
            request.Phone!.Trim(),
            isDelivery ? "Delivery: " + request.Address!.Trim() : "Pickup",
            string.IsNullOrWhiteSpace(request.CustomerNote) ? null : request.CustomerNote.Trim(),
        };
        // Never null: "WEB ORDER" alone already fills the string.
        return Truncate(string.Join(" | ", parts.Where(p => !string.IsNullOrEmpty(p))), MaxNoteLength)!;
    }

    private static string? Truncate(string? value, int max)
    {
        if (string.IsNullOrEmpty(value)) return null;
        return value.Length <= max ? value : value[..max];
    }

    private HttpContext HttpContextOrThrow()
        => _http.HttpContext
           ?? throw new AppException("Online ordering is unavailable — no HTTP request in scope.");
}
