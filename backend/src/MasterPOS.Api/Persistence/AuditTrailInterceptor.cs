using System.Text.Json;
using System.IdentityModel.Tokens.Jwt;
using System.Runtime.CompilerServices;
using MasterPOS.Application.Common;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Utility;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace MasterPOS.Api.Persistence;

/// <summary>
/// The IRD field-level change trail + hard-delete guard, running for every
/// SaveChanges in the system.
///
/// Trail: for each Added/Modified/Deleted entity it snapshots the affected
/// properties (old → new) into <see cref="AuditTrailEntry"/> before the
/// transaction commits, so the audit row and the mutation land in the same
/// transaction or neither does. Audit rows are never audited themselves.
///
/// Guard: master/records data must never be erased once entered (Electronic
/// Billing Procedure — "prevent deletion of stored data after entry").
/// Master entities (AuditableEntity subclasses) are therefore soft-deleted
/// here even if a future call site forgets to set IsDeleted itself. Only a
/// small whitelist of transactional children — line items, payments, join
/// rows and draft documents still being worked on — may ever be genuinely
/// removed, and even those removals are recorded in the trail.
/// </summary>
public sealed class AuditTrailInterceptor : SaveChangesInterceptor
{
    // Registered in DI and resolved through the context's own provider, so a
    // singleton app service like IHttpContextAccessor can be injected
    // (GetInfrastructure() returns a provider app services aren't registered
    // in). A background job simply has no HttpContext → null user.
    private readonly IHttpContextAccessor _accessor;

    public AuditTrailInterceptor(IHttpContextAccessor accessor) => _accessor = accessor;

    // Rows whose own lifecycle must not clutter the trail (they are either
    // the audit itself, already logged elsewhere, or high-volume operational
    // plumbing like the print queue).
    private static readonly HashSet<string> IgnoredTypes = new(StringComparer.Ordinal)
    {
        "MasterPOS.Domain.Utility.AuditLogEntry",
        "MasterPOS.Domain.Utility.AuditTrailEntry",
        "MasterPOS.Domain.Utility.BackupLogEntry",
        "MasterPOS.Domain.Printing.PendingPrintJob",
        "MasterPOS.Domain.Sales.KotPrintLog",
        "MasterPOS.Domain.Sales.KotTicket",
        "MasterPOS.Domain.Sales.KotTicketLine",
    };

    // Transactional children / join rows that a document's own lifecycle
    // legitimately removes (take a line off a still-open order, void a draft
    // adjustment, splice a journal during a reversal). Everything else that
    // is an AuditableEntity is soft-deleted — never hard-deleted.
    private static readonly HashSet<string> HardDeletableTypes = new(StringComparer.Ordinal)
    {
        "MasterPOS.Domain.Sales.OrderPayment",
        "MasterPOS.Domain.Purchase.PurchaseInvoiceLine",
        "MasterPOS.Domain.Purchase.PurchaseReturnLine",
        "MasterPOS.Domain.Inventory.StockTransferLine",
        "MasterPOS.Domain.Inventory.StockAdjustmentLine",
        "MasterPOS.Domain.Inventory.StockAdjustment",
        "MasterPOS.Domain.Accounting.JournalEntryLine",
        "MasterPOS.Domain.Accounting.JournalEntry",
        "MasterPOS.Domain.Masters.OfferProduct",
        "MasterPOS.Domain.Masters.OfferProductGroup",
        "MasterPOS.Domain.Inventory.ProductUnitConversion",
        "MasterPOS.Domain.Inventory.ProductBomLine",
        // Settings rows are configuration, not business records: removing a
        // custom payment mode is legitimate (and its reads don't filter
        // IsDeleted, so soft-deleting one would make it "reappear"). Still
        // recorded in the trail.
        "MasterPOS.Domain.Utility.PaymentModeSetting",
    };

    // Internal bookkeeping never shown in the diff.
    private static readonly HashSet<string> MetaProperties = new(StringComparer.Ordinal)
    {
        "Id", "CompanyId", "IsDeleted",
        "CreatedAtUtc", "CreatedByUserId",
        "ModifiedAtUtc", "ModifiedByUserId",
    };

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    // Store-generated keys (NEWSEQUENTIALID everywhere in this schema) appear
    // as a client-side temp Guid until the INSERT commits, so Created trail
    // rows are written with that temp value and patched to the real Id from
    // SavedChangesAsync afterwards. Keyed by context so concurrent saves stay
    // isolated; cleaned up once patched.
    private static readonly ConditionalWeakTable<MasterPosDbContext, List<(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry Entry, string EntityName, Guid TempId)>> TemporaryKeys = new();

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is not MasterPosDbContext ctx)
            return await base.SavingChangesAsync(eventData, result, cancellationToken);

        var currentUser = ResolveCurrentUser();
        var userId = currentUser?.UserId;
        var tempKeys = new List<(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry, string, Guid)>();

        foreach (var entry in ctx.ChangeTracker.Entries().ToList())
        {
            var typeName = entry.Entity.GetType().FullName ?? string.Empty;
            if (IgnoredTypes.Contains(typeName))
                continue;

            var entityName = DisplayName(entry.Entity.GetType());
            var entityId = ReadEntityId(entry);
            var companyId = ReadCompanyId(entry) != Guid.Empty
                ? ReadCompanyId(entry)
                : currentUser?.CompanyId ?? Guid.Empty;

            // No company to attribute the change to (pure background jobs on
            // entities without CompanyId) — skip the trail row rather than
            // break the save with a bogus FK.
            if (companyId == Guid.Empty)
                continue;

            switch (entry.State)
            {
                case EntityState.Added:
                    if (IsStoreGeneratedKey(entry))
                        tempKeys.Add((entry, entityName, entityId));
                    AddTrail(ctx, companyId, userId, entityName, entityId, "Created",
                        $"Created {entityName}", BuildChanges(entry, includeOld: false));
                    break;

                case EntityState.Modified:
                    if (entry.Entity is AuditableEntity modified)
                    {
                        modified.ModifiedAtUtc = DateTime.UtcNow;
                        modified.ModifiedByUserId = userId;
                    }
                    var isSoftDelete = entry.Entity is AuditableEntity && IsDeletedFlag(entry);
                    var diff = BuildChanges(entry, includeOld: true, includeIsDeleted: false);
                    if (isSoftDelete)
                        AddTrail(ctx, companyId, userId, entityName, entityId, "Deleted",
                            $"Deleted {entityName}", diff);
                    else if (diff.Count > 0)
                        AddTrail(ctx, companyId, userId, entityName, entityId, "Updated",
                            $"Changed {diff.Count} field(s)", diff);
                    break;

                case EntityState.Deleted:
                    if (entry.Entity is AuditableEntity soft && !HardDeletableTypes.Contains(typeName))
                    {
                        soft.IsDeleted = true;
                        soft.ModifiedAtUtc = DateTime.UtcNow;
                        soft.ModifiedByUserId = userId;
                        entry.State = EntityState.Modified;
                        AddTrail(ctx, companyId, userId, entityName, entityId, "Deleted",
                            $"Deleted {entityName}", BuildChanges(entry, includeOld: true, includeIsDeleted: false));
                    }
                    else
                    {
                        AddTrail(ctx, companyId, userId, entityName, entityId, "Deleted",
                            $"Deleted {entityName}", BuildChanges(entry, includeOld: true, includeIsDeleted: false));
                    }
                    break;
            }
        }

        if (tempKeys.Count > 0)
        {
            TemporaryKeys.Remove(ctx);
            TemporaryKeys.Add(ctx, tempKeys);
        }

        return await base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is MasterPosDbContext ctx
            && TemporaryKeys.TryGetValue(ctx, out var tempKeys)
            && tempKeys.Count > 0)
        {
            // The INSERT has materialized real, store-generated Ids into the
            // tracked entries — patch them onto the Created trail rows that
            // were written with the client temp Guid moments ago.
            foreach (var (entry, entityName, tempId) in tempKeys)
            {
                var realId = ReadEntityId(entry);
                if (realId == Guid.Empty || realId == tempId)
                    continue;

                await ctx.AuditTrailEntries
                    .Where(t => t.EntityName == entityName && t.EntityId == tempId && t.Action == "Created")
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.EntityId, realId), cancellationToken);
            }
            TemporaryKeys.Remove(ctx);
        }
        return await base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    private static void AddTrail(
        MasterPosDbContext ctx, Guid companyId, Guid? userId, string entityName, Guid entityId,
        string action, string summary, List<PropertyChange> changes)
    {
        ctx.AuditTrailEntries.Add(new AuditTrailEntry
        {
            CompanyId = companyId,
            UserId = userId,
            EntityName = entityName,
            EntityId = entityId,
            Action = action,
            Summary = summary,
            PropertyChangesJson = JsonSerializer.Serialize(changes, Json),
        });
    }

    /// <summary>Builds the old→new (or new-only, for creates) diff of the
    /// properties that actually changed, skipping the internal bookkeeping
    /// columns.</summary>
    private static List<PropertyChange> BuildChanges(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry, bool includeOld, bool includeIsDeleted = false)
    {
        var changes = new List<PropertyChange>();
        foreach (var prop in entry.Properties)
        {
            if (MetaProperties.Contains(prop.Metadata.Name) && !(includeIsDeleted && prop.Metadata.Name == "IsDeleted"))
                continue;
            if (entry.State == EntityState.Modified && !prop.IsModified)
                continue;

            var newValue = Normalize(prop.CurrentValue);
            var oldValue = includeOld ? Normalize(prop.OriginalValue) : null;
            if (includeOld && Equals(oldValue, newValue))
                continue;
            if (newValue is null && oldValue is null)
                continue;

            changes.Add(new PropertyChange
            {
                Property = prop.Metadata.Name,
                OldValue = oldValue,
                NewValue = newValue,
            });
        }
        return changes;
    }

    private static bool IsStoreGeneratedKey(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry)
    {
        var key = entry.Metadata.FindPrimaryKey();
        if (key is null)
            return false;
        return key.Properties.Any(p => p.ValueGenerated == Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.OnAdd);
    }

    private static object? Normalize(object? value)
    {
        return value switch
        {
            null => null,
            DateTime dt => dt.Kind == DateTimeKind.Utc ? dt : dt.ToUniversalTime(),
            _ => value,
        };
    }

    private static bool IsDeletedFlag(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry)
    {
        var prop = entry.Metadata.FindProperty(nameof(AuditableEntity.IsDeleted));
        return prop is not null
            && entry.OriginalValues[prop] is bool original
            && entry.CurrentValues[prop] is bool current
            && !original && current;
    }

    private static Guid ReadEntityId(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry)
    {
        var prop = entry.Metadata.FindProperty(nameof(AuditableEntity.Id));
        return prop is null || entry.CurrentValues[prop] is not Guid id ? Guid.Empty : id;
    }

    private static Guid ReadCompanyId(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry)
    {
        var prop = entry.Metadata.FindProperty("CompanyId");
        return prop is null || entry.CurrentValues[prop] is not Guid id ? Guid.Empty : id;
    }

    private static string DisplayName(Type type)
    {
        var name = type.FullName ?? type.Name;
        return name.StartsWith("MasterPOS.Domain.", StringComparison.Ordinal)
            ? name["MasterPOS.Domain.".Length..]
            : name;
    }

    private ICurrentUserContext? ResolveCurrentUser()
    {
        try
        {
            // IHttpContextAccessor is singleton-backed in ASP.NET Core and
            // reachable via the DI-registered interceptor. A background job
            // simply has no HttpContext.
            var user = _accessor.HttpContext?.User;
            if (user is null)
                return null;

            var companyId = user.FindFirst("companyId")?.Value;
            var userId = user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
            if (companyId is null || userId is null)
                return null;

            return new HttpCallUserContext(Guid.Parse(companyId), Guid.Parse(userId), _accessor);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Claim-derived current user for the interceptor. Claims are
    /// read once at SaveChanges time; the BranchId accessor stays lazy since
    /// it is rarely touched.</summary>
    private sealed class HttpCallUserContext : ICurrentUserContext
    {
        private readonly Guid _companyId;
        private readonly Guid _userId;
        private readonly IHttpContextAccessor _accessor;

        public HttpCallUserContext(Guid companyId, Guid userId, IHttpContextAccessor accessor)
        {
            _companyId = companyId;
            _userId = userId;
            _accessor = accessor;
        }

        public Guid CompanyId => _companyId;
        public Guid UserId => _userId;

        public Guid? BranchId
        {
            get
            {
                var value = _accessor.HttpContext?.User.FindFirst("branchId")?.Value;
                return value is null ? null : Guid.Parse(value);
            }
        }
    }

    private sealed class PropertyChange
    {
        public string Property { get; set; } = null!;
        public object? OldValue { get; set; }
        public object? NewValue { get; set; }
    }
}