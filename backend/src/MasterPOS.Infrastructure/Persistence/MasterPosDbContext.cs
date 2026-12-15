using System.Reflection;
using MasterPOS.Domain.Accounting;
using MasterPOS.Domain.Appointments;
using MasterPOS.Domain.Web;
using MasterPOS.Domain.Auth;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Inventory;
using MasterPOS.Domain.Masters;
using MasterPOS.Domain.Purchase;
using MasterPOS.Domain.Printing;
using MasterPOS.Domain.Sales;
using MasterPOS.Domain.Utility;
using MasterPOS.Domain.Workforce;
using MasterPOS.Domain.Hotel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace MasterPOS.Infrastructure.Persistence;

public class MasterPosDbContext : DbContext
{
    /// <summary>Company every query is scoped to, or null for an UN_SCOPED
    /// context (background services, login/setup/license, Migrator,
    /// design-time, tests building a context directly). Snapshot at
    /// construction: one context = one request = one tenant.</summary>
    private readonly Guid? _tenantId;

    /// <summary>Branch every query is scoped to (branch = mini-company), or
    /// null for no branch scoping. Snapshot at construction, same as the
    /// tenant: one context = one request = one branch.</summary>
    private readonly Guid? _branchId;

    /// <summary>Exposed so <c>IModelCacheKeyFactory</c> can vary the cached
    /// model per tenant (needed only if EF does not rebind the filter's
    /// captured context per query — see TenantQueryFilterTests, which proves
    /// which of the two behaviours this EF version has).</summary>
    public Guid? TenantId => _tenantId;

    // The optional parameter keeps the four direct constructions
    // (Migrator, design-time factory, test schema prep, audit test) working
    // unchanged: they pass nothing and get an unscoped context. Under DI the
    // Api layer's HttpContext-backed providers are injected instead.
    public MasterPosDbContext(
        DbContextOptions<MasterPosDbContext> options,
        ITenantProvider? tenantProvider = null,
        IBranchProvider? branchProvider = null)
        : base(options)
    {
        _tenantId = tenantProvider?.CompanyId;
        _branchId = branchProvider?.BranchId;
    }

    // Core / Auth
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<FiscalYear> FiscalYears => Set<FiscalYear>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<RoleBillingPolicy> RoleBillingPolicies => Set<RoleBillingPolicy>();
    public DbSet<User> Users => Set<User>();

    // Masters
    public DbSet<ProductCategory> ProductCategories => Set<ProductCategory>();
    public DbSet<ProductGroup> ProductGroups => Set<ProductGroup>();
    public DbSet<UnitOfMeasure> Units => Set<UnitOfMeasure>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductBom> ProductBoms => Set<ProductBom>();
    public DbSet<ProductUnitConversion> ProductUnitConversions => Set<ProductUnitConversion>();
public DbSet<DiningTable> DiningTables => Set<DiningTable>();
    public DbSet<Terminal> Terminals => Set<Terminal>();
    public DbSet<DeviceBinding> DeviceBindings => Set<DeviceBinding>();
public DbSet<Party> Parties => Set<Party>();
public DbSet<DiscountOffer> DiscountOffers => Set<DiscountOffer>();
public DbSet<OfferProduct> OfferProducts => Set<OfferProduct>();
public DbSet<OfferProductGroup> OfferProductGroups => Set<OfferProductGroup>();
public DbSet<LoyaltySettings> LoyaltySettings => Set<LoyaltySettings>();
public DbSet<ChartOfAccount> ChartOfAccounts => Set<ChartOfAccount>();

    // Sales / POS
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderLine> OrderLines => Set<OrderLine>();
    public DbSet<OrderPayment> OrderPayments => Set<OrderPayment>();
    public DbSet<KotPrintLog> KotPrintLogs => Set<KotPrintLog>();
    public DbSet<KotTicket> KotTickets => Set<KotTicket>();
    public DbSet<KotTicketLine> KotTicketLines => Set<KotTicketLine>();
    public DbSet<PendingPrintJob> PrintJobs => Set<PendingPrintJob>();
    public DbSet<PrintAgentEnrollment> PrintAgentEnrollments => Set<PrintAgentEnrollment>();
    public DbSet<BillSerialCounter> BillSerialCounters => Set<BillSerialCounter>();
    public DbSet<SalesReturn> SalesReturns => Set<SalesReturn>();
    public DbSet<SalesReturnLine> SalesReturnLines => Set<SalesReturnLine>();
    public DbSet<CashPayout> CashPayouts => Set<CashPayout>();
    public DbSet<PosSession> PosSessions => Set<PosSession>();
    public DbSet<BusinessDay> BusinessDays => Set<BusinessDay>();

    // Purchase
    public DbSet<PurchaseInvoice> PurchaseInvoices => Set<PurchaseInvoice>();
    public DbSet<PurchaseInvoiceLine> PurchaseInvoiceLines => Set<PurchaseInvoiceLine>();
    public DbSet<PurchaseReturn> PurchaseReturns => Set<PurchaseReturn>();
    public DbSet<PurchaseReturnLine> PurchaseReturnLines => Set<PurchaseReturnLine>();

    // Accounting
public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();
  public DbSet<JournalEntryLine> JournalEntryLines => Set<JournalEntryLine>();
  public DbSet<PartyPayment> PartyPayments => Set<PartyPayment>();
  public DbSet<OpeningBalance> OpeningBalances => Set<OpeningBalance>();
  public DbSet<ReconciliationRecord> ReconciliationRecords => Set<ReconciliationRecord>();

    // Inventory
    public DbSet<StockLedgerEntry> StockLedgerEntries => Set<StockLedgerEntry>();
    public DbSet<StockValueLayer> StockValueLayers => Set<StockValueLayer>();
    public DbSet<StockAdjustment> StockAdjustments => Set<StockAdjustment>();
    public DbSet<StockAdjustmentLine> StockAdjustmentLines => Set<StockAdjustmentLine>();
    public DbSet<StockSettlement> StockSettlements => Set<StockSettlement>();
    public DbSet<StockSettlementLine> StockSettlementLines => Set<StockSettlementLine>();
    public DbSet<StockTransfer> StockTransfers => Set<StockTransfer>();
    public DbSet<StockTransferLine> StockTransferLines => Set<StockTransferLine>();
    public DbSet<OpeningStock> OpeningStocks => Set<OpeningStock>();
    public DbSet<OpeningStockLine> OpeningStockLines => Set<OpeningStockLine>();

    // Workforce / Payroll
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<EmployeeDepartment> EmployeeDepartments => Set<EmployeeDepartment>();
    public DbSet<Attendance> Attendances => Set<Attendance>();
public DbSet<AttendanceFinalization> AttendanceFinalizations => Set<AttendanceFinalization>();
    public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();
    public DbSet<EmployeeAdvance> EmployeeAdvances => Set<EmployeeAdvance>();
    public DbSet<EmployeeAdvanceRecovery> EmployeeAdvanceRecoveries => Set<EmployeeAdvanceRecovery>();
    public DbSet<PayrollRun> PayrollRuns => Set<PayrollRun>();
    public DbSet<PayrollRunLine> PayrollRunLines => Set<PayrollRunLine>();
    public DbSet<PayrollSettings> PayrollSettings => Set<PayrollSettings>();
    public DbSet<TaxSlab> TaxSlabs => Set<TaxSlab>();
    public DbSet<EmployeeContract> EmployeeContracts => Set<EmployeeContract>();
    public DbSet<ShiftDefinition> ShiftDefinitions => Set<ShiftDefinition>();
    public DbSet<ShiftSegment> ShiftSegments => Set<ShiftSegment>();
    public DbSet<Roster> Rosters => Set<Roster>();
    public DbSet<SalaryComponent> SalaryComponents => Set<SalaryComponent>();
    public DbSet<EmployeeSalaryStructure> EmployeeSalaryStructures => Set<EmployeeSalaryStructure>();

    // Utility
    public DbSet<Printer> Printers => Set<Printer>();
    public DbSet<PaymentModeSetting> PaymentModeSettings => Set<PaymentModeSetting>();
    public DbSet<PrintFormatSetting> PrintFormatSettings => Set<PrintFormatSetting>();
    public DbSet<SettingsPin> SettingsPins => Set<SettingsPin>();
    public DbSet<BackupLogEntry> BackupLogEntries => Set<BackupLogEntry>();
    public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();
    public DbSet<AuditTrailEntry> AuditTrailEntries => Set<AuditTrailEntry>();

    // Hotel / HMS (Phase 1 masters)
    public DbSet<Currency> HotelCurrencies => Set<Currency>();
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();
    public DbSet<Amenity> Amenities => Set<Amenity>();
    public DbSet<RoomType> RoomTypes => Set<RoomType>();
    public DbSet<RoomTypeAmenity> RoomTypeAmenities => Set<RoomTypeAmenity>();
    public DbSet<FloorBlock> FloorBlocks => Set<FloorBlock>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<GuestCategory> GuestCategories => Set<GuestCategory>();
    public DbSet<CancellationPolicy> CancellationPolicies => Set<CancellationPolicy>();
    public DbSet<RatePlan> RatePlans => Set<RatePlan>();
    public DbSet<RatePlanRate> RatePlanRates => Set<RatePlanRate>();

    // Hotel / HMS (Phase 2 — Front Desk)
    public DbSet<Guest> Guests => Set<Guest>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<ReservationRoom> ReservationRooms => Set<ReservationRoom>();
    public DbSet<ReservationPayment> ReservationPayments => Set<ReservationPayment>();
    public DbSet<RoomStay> RoomStays => Set<RoomStay>();
    public DbSet<RoomStatus> RoomStatuses => Set<RoomStatus>();
    public DbSet<HotelDayEnd> HotelDayEnds => Set<HotelDayEnd>();
    public DbSet<Folio> Folios => Set<Folio>();
    public DbSet<FolioCharge> FolioCharges => Set<FolioCharge>();
    public DbSet<FolioPayment> FolioPayments => Set<FolioPayment>();

    public DbSet<MasterFolio> MasterFolios => Set<MasterFolio>();

    public DbSet<CityLedgerReceipt> CityLedgerReceipts => Set<CityLedgerReceipt>();

    public DbSet<BanquetHall> BanquetHalls => Set<BanquetHall>();
    public DbSet<BanquetPackage> BanquetPackages => Set<BanquetPackage>();
    public DbSet<BanquetBooking> BanquetBookings => Set<BanquetBooking>();

    public DbSet<HotelNotification> Notifications => Set<HotelNotification>();

    // Appointments (barber/salon booking)
    public DbSet<Appointment> Appointments => Set<Appointment>();

    // Online ordering — the public website's side of a delivery order
    public DbSet<DeliveryZone> DeliveryZones => Set<DeliveryZone>();
    public DbSet<WebCustomer> WebCustomers => Set<WebCustomer>();
    public DbSet<WebOrder> WebOrders => Set<WebOrder>();
    public DbSet<PaymentAttempt> PaymentAttempts => Set<PaymentAttempt>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(MasterPosDbContext).Assembly);
        base.OnModelCreating(modelBuilder);
        ApplyTenantQueryFilters(modelBuilder);
        ApplyBranchQueryFilters(modelBuilder);
        EnsureCompanyIdIndexes(modelBuilder);
        EnsureBranchIdIndexes(modelBuilder);
    }

    /// <summary>
    /// CENTRAL CompanyId STAMPING (SAAS-ROADMAP Phase 1, entity sweep).
    ///
    /// WHY THIS EXISTS: ~40 insert sites write child rows (OrderLine,
    /// RolePermission, Attendance, …). If any of them left CompanyId at
    /// Guid.Empty, the tenant filter above would hide that row from its OWN
    /// company — silent data loss, in OnPrem as well as Cloud (an
    /// authenticated OnPrem request is scoped too). Editing 40 sites by hand
    /// guarantees one is eventually missed; stamping once here cannot be.
    ///
    /// RESOLUTION ORDER for an Added row whose CompanyId is still empty:
    ///   1. a TRACKED PARENT that carries CompanyId (RolePermission → Role,
    ///      OrderLine → Order) — the parent is authoritative and this is what
    ///      makes the anonymous setup/login paths work, where there is no
    ///      authenticated caller to borrow a company from;
    ///   2. else this context's tenant (an authenticated request);
    ///   3. else THROW rather than persist an invisible row.
    ///
    /// Runs BEFORE the audit interceptor (registered after this override's
    /// base call chain) so audit rows attribute to the right company too.
    /// DetectChanges first: relationship fixup must have populated parent
    /// navigations (e.g. role.Permissions.Add(...) sets Role) before step 1
    /// can read them.
    ///
    /// Deliberately NOT done per-insert-site: this is a schema-wide
    /// invariant, and a SaveChanges chokepoint is the only place it can be
    /// enforced for every present and future write path.
    /// </summary>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampTenantIds();
        StampBranchIds();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampTenantIds();
        StampBranchIds();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void StampTenantIds()
    {
        // Relationship fixup must have run so parent navigations are populated.
        if (ChangeTracker.AutoDetectChangesEnabled)
            ChangeTracker.DetectChanges();

        var unresolved = new List<string>();

        foreach (var entry in ChangeTracker.Entries().ToList())
        {
            if (entry.State != EntityState.Added) continue;

            var property = entry.Metadata.FindProperty("CompanyId");
            if (property is null) continue; // Company itself: it IS the tenant root

            // Skip only rows ALREADY stamped with a real owner. (The empty
            // case must fall THROUGH to resolution below — an inverted check
            // here stamps nothing and leaves every new row at Guid.Empty,
            // which the filter then hides from its own company.)
            if (((Guid?)entry.CurrentValues[property.Name]) is { } already && already != Guid.Empty)
                continue;

            var resolved = Guid.Empty;

            // Step 1: a tracked parent carrying CompanyId.
            foreach (var reference in entry.References)
            {
                if (reference.CurrentValue is null) continue;
                var parentEntry = ChangeTracker.Entries()
                    .FirstOrDefault(e => ReferenceEquals(e.Entity, reference.CurrentValue));
                if (parentEntry is null) continue;

                var parentProperty = parentEntry.Metadata.FindProperty("CompanyId");
                if (parentProperty is null) continue;

                var value = ((Guid?)parentEntry.CurrentValues[parentProperty.Name]) ?? Guid.Empty;
                if (value != Guid.Empty) { resolved = value; break; }
            }

            // Step 2: the authenticated caller's company.
            if (resolved == Guid.Empty && _tenantId is not null)
                resolved = _tenantId.Value;

            if (resolved == Guid.Empty)
            {
                unresolved.Add(entry.Metadata.ClrType.Name);
                continue;
            }

            entry.CurrentValues[property.Name] = resolved;
        }

        // Step 3: fail LOUDLY. Persisting Guid.Empty would create a row the
        // filter can never match — a bill, attendance mark or permission that
        // silently does not exist for its own company. A save that refuses to
        // run is a bug report; a row that vanishes is not.
        if (unresolved.Count > 0)
            throw new InvalidOperationException(
                "Cannot determine the owning company for new row(s) of type(s): "
                + string.Join(", ", unresolved.Distinct())
                + ". No tracked parent carries a CompanyId and the context has no tenant. "
                + "Either set CompanyId explicitly at the insert site, ensure the parent "
                + "entity is tracked in the same SaveChanges, or run the context with a "
                + "tenant (authenticated request).");
    }

    /// <summary>
    /// CENTRAL BranchId STAMPING (branch = mini-company): a new item, party
    /// or ledger belongs to the branch it was created under. Same reasoning
    /// as <see cref="StampTenantIds"/> — a SaveChanges chokepoint is the only
    /// place that can enforce it for every present and future insert site.
    ///
    /// Unlike the company stamp there is NO loud failure: a null branch
    /// context (background job, seed, migration) leaves the column NULL,
    /// which the branch filter reads as SHARED rather than hidden. A row that
    /// is visible everywhere is a milder failure than a row that exists for
    /// nobody, and the backfill migration guarantees real data is never in
    /// that state anyway.
    /// </summary>
    private void StampBranchIds()
    {
        if (ChangeTracker.AutoDetectChangesEnabled) ChangeTracker.DetectChanges();

        foreach (var entry in ChangeTracker.Entries().ToList())
        {
            if (entry.State != EntityState.Added) continue;

            // ONLY the branch-scoped masters. Everything else either stamps
            // its branch at its own insert site or deliberately leaves it NULL
            // — a print job for an unknown printer is branch-AGNOSTIC by
            // design (protocol §7.2) and a blanket stamp would silently guess
            // its branch from ambient context, which is precisely what that
            // contract forbids.
            if (!BranchScopedMasters.Contains(entry.Metadata.ClrType)) continue;

            var property = entry.Metadata.FindProperty("BranchId");
            if (property is null) continue;

            var current = (Guid?)entry.CurrentValues[property.Name];
            if (current is { } stamped && stamped != Guid.Empty) continue; // caller chose explicitly

            if (_branchId is { } branch) entry.CurrentValues[property.Name] = branch;
        }
    }

    /// <summary>
    /// GLOBAL TENANT FILTER (SAAS-ROADMAP Phase 1): every entity that carries
    /// a CompanyId gets <c>HasQueryFilter</c>, so a query that forgets to
    /// scope itself still cannot read another company's rows — the 662 manual
    /// filter sites become a second line of defence instead of the only one.
    ///
    /// The filter short-circuits to "match everything" when the context is
    /// UN_SCOPED (<c>_tenantId == null</c>): background services (the print
    /// drainer and retention sweep must see every company), the anonymous
    /// login/setup paths, and schema work all run that way by construction.
    ///
    /// Applied by reflection because the entity types are heterogeneous —
    /// there is no shared <c>CompanyId</c> member to write <c>e => …</c>
    /// against, so each type gets the filter with its property read through
    /// <c>EF.Property</c>. Owned/keyless types are skipped (a filter on an
    /// owned type is not a query root, and keyless types are projections).
    /// </summary>
    private void ApplyTenantQueryFilters(ModelBuilder modelBuilder)
    {
        var apply = typeof(MasterPosDbContext)
            .GetMethod(nameof(ApplyTenantFilter), BindingFlags.Instance | BindingFlags.NonPublic)!;

        foreach (var entityType in modelBuilder.Model.GetEntityTypes()
            .Where(t => !t.IsOwned()
                && t.FindPrimaryKey() != null
                && t.FindProperty("CompanyId") != null))
        {
            apply.MakeGenericMethod(entityType.ClrType).Invoke(this, new object[] { modelBuilder });
        }
    }

    private void ApplyTenantFilter<TEntity>(ModelBuilder modelBuilder) where TEntity : class
        => modelBuilder.Entity<TEntity>().HasQueryFilter(e =>
            _tenantId == null || EF.Property<Guid>(e, "CompanyId") == _tenantId);

    /// <summary>
    /// GLOBAL BRANCH FILTER (branch = mini-company): the masters that make a
    /// branch feel like its own company — its items, its parties, its
    /// ledgers — are filtered to the branch the caller is working in, so
    /// switching branch changes the catalogue and the operational data
    /// together instead of only the dashboard.
    ///
    /// Three ways to see everything, deliberately: no branch on the context
    /// (background/anonymous/schema work), a NULL <c>BranchId</c> on the row
    /// (shared, and the state backfill leaves a row in when it cannot work
    /// out an owner), or an exact match.
    /// </summary>
    private void ApplyBranchQueryFilters(ModelBuilder modelBuilder)
    {
        var apply = typeof(MasterPosDbContext)
            .GetMethod(nameof(ApplyBranchFilter), BindingFlags.Instance | BindingFlags.NonPublic)!;

        foreach (var entityType in modelBuilder.Model.GetEntityTypes()
            .Where(t => !t.IsOwned()
                && t.FindPrimaryKey() != null
                && BranchScopedMasters.Contains(t.ClrType)))
        {
            apply.MakeGenericMethod(entityType.ClrType).Invoke(this, new object[] { modelBuilder });
        }
    }

    /// <summary>What a branch owns as its own catalogue. Everything else is
    /// either already stamped with a branch at its insert site (orders,
    /// warehouses, payroll, printers, tables…) or deliberately business-level
    /// (units of measure, fiscal years, payment modes, the company profile).</summary>
    private static readonly HashSet<Type> BranchScopedMasters = new()
    {
        typeof(Product),
        typeof(Party),
        typeof(ChartOfAccount),
    };

    private void ApplyBranchFilter<TEntity>(ModelBuilder modelBuilder) where TEntity : class
        => modelBuilder.Entity<TEntity>().HasQueryFilter(e =>
            _branchId == null
            || EF.Property<Guid?>(e, "BranchId") == null
            || EF.Property<Guid?>(e, "BranchId") == _branchId);

    /// <summary>
    /// Every CompanyId entity also needs an index LEADING with CompanyId, or
    /// the query filter above turns each scoped read into a table scan — on a
    /// busy OrderLines that is the difference between a POS that stays fast at
    /// year-end and one that does not.
    ///
    /// Applied here rather than in 24 separate configuration classes so a
    /// future entity cannot forget it: the probe that motivated this showed
    /// exactly the 24 swept entities had no CompanyId-leading index and
    /// nothing else did, so this convention reproduces precisely that set.
    /// Entities that already lead an index with CompanyId (the composite
    /// (CompanyId, Name) unique indexes and friends) are left alone — a second
    /// single-column index on the same leading column would be pure overhead.
    /// </summary>
    private void EnsureCompanyIdIndexes(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes()
            .Where(t => !t.IsOwned()
                && t.FindPrimaryKey() != null
                && t.FindProperty("CompanyId") != null
                && !t.GetIndexes().Any(i => i.Properties.Count > 0
                    && i.Properties[0].Name == "CompanyId")))
        {
            modelBuilder.Entity(entityType.ClrType).HasIndex("CompanyId");
        }
    }

    /// <summary>
    /// The branch-scoped masters also need a (CompanyId, BranchId) index —
    /// their query filter now filters on the second column, and a
    /// CompanyId-only index would make every branch-scoped item/party/ledger
    /// read walk the whole company's rows. Scoped to
    /// <see cref="BranchScopedMasters"/> so the migration carries three
    /// indexes rather than nineteen.
    /// </summary>
    private void EnsureBranchIdIndexes(ModelBuilder modelBuilder)
    {
        foreach (var type in BranchScopedMasters)
        {
            var metadata = modelBuilder.Model.FindEntityType(type);
            if (metadata is null) continue;
            if (metadata.GetIndexes().Any(i => i.Properties.Count >= 2
                && i.Properties[0].Name == "CompanyId" && i.Properties[1].Name == "BranchId"))
                continue;
            modelBuilder.Entity(type).HasIndex("CompanyId", "BranchId");
        }
    }
}
