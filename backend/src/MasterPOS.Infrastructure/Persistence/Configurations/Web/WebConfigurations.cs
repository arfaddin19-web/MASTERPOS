using MasterPOS.Domain.Common;
using MasterPOS.Domain.Sales;
using MasterPOS.Domain.Web;
using MasterPOS.Domain.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasterPOS.Infrastructure.Persistence.Configurations.Web;

// Online-ordering tables (public website -> cloud tenant). Same shape
// conventions as the rest of the app: NEWSEQUENTIALID key, audit columns,
// string-converted enums backed by CHECK constraints, company FK Restrict,
// filtered indexes on the soft-delete flag. Schema [Web] so the three new
// tables sit apart from the POS's Sales/Masters rather than crowding them.
//
// Everything here is ADDITIVE — no existing table gains a column, so an
// on-prem install that never ships the website takes the migration as three
// empty tables and behaves exactly as before.

public class DeliveryZoneConfiguration : IEntityTypeConfiguration<DeliveryZone>
{
    public void Configure(EntityTypeBuilder<DeliveryZone> b)
    {
        b.ToTable("DeliveryZones", "Web", t =>
        {
            t.HasCheckConstraint("CK_DeliveryZones_Fee", "[Fee] >= 0");
            t.HasCheckConstraint("CK_DeliveryZones_MinOrder", "[MinOrder] IS NULL OR [MinOrder] >= 0");
            t.HasCheckConstraint("CK_DeliveryZones_SortOrder", "[SortOrder] >= 0");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Name).HasMaxLength(120).IsRequired();
        b.Property(e => e.Area).HasMaxLength(300);
        b.Property(e => e.Fee).HasPrecision(18, 2);
        b.Property(e => e.MinOrder).HasPrecision(18, 2);
        b.Property(e => e.IsActive).HasDefaultValue(true);
        b.Property(e => e.SortOrder).HasDefaultValue(0);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);

        // The checkout query: active zones for a company, in display order.
        b.HasIndex(e => new { e.CompanyId, e.IsActive, e.SortOrder }).HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => new { e.CompanyId, e.Name }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

public class WebCustomerConfiguration : IEntityTypeConfiguration<WebCustomer>
{
    public void Configure(EntityTypeBuilder<WebCustomer> b)
    {
        b.ToTable("Customers", "Web");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.PartyId).IsRequired();
        b.Property(e => e.Email).HasMaxLength(254).IsRequired();
        b.Property(e => e.PasswordHash).HasMaxLength(500).IsRequired();
        b.Property(e => e.Phone).HasMaxLength(30);
        b.Property(e => e.Name).HasMaxLength(120).IsRequired();
        b.Property(e => e.IsActive).HasDefaultValue(true);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        // The customer master row. Restrict: billing history hangs off the
        // Party, so deleting a customer account must never take it away.
        b.HasOne(c => c.Party).WithMany().HasForeignKey(c => c.PartyId).OnDelete(DeleteBehavior.Restrict);

        // Login lookup: lowercase(email) within the tenant. The unique filter
        // keeps two tenants able to hold the same address (a family sharing
        // one email across two businesses is normal).
        b.HasIndex(e => new { e.CompanyId, e.Email }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => new { e.CompanyId, e.PartyId }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

public class WebOrderConfiguration : IEntityTypeConfiguration<WebOrder>
{
    public void Configure(EntityTypeBuilder<WebOrder> b)
    {
        b.ToTable("Orders", "Web", t =>
        {
            t.HasCheckConstraint("CK_WebOrders_Fulfilment",
                "[FulfilmentStatus] IN (N'Received', N'Preparing', N'OutForDelivery', N'Delivered', N'Cancelled')");
            t.HasCheckConstraint("CK_WebOrders_Payment",
                "[PaymentStatus] IN (N'Pending', N'Paid', N'Failed', N'Refunded')");
            t.HasCheckConstraint("CK_WebOrders_Address", "LEN(RTRIM([DeliveryAddress])) > 0");
            t.HasCheckConstraint("CK_WebOrders_Phone", "LEN(RTRIM([Phone])) > 0");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.DeliveryAddress).HasMaxLength(400).IsRequired();
        b.Property(e => e.Phone).HasMaxLength(30).IsRequired();
        b.Property(e => e.TrackingCode).HasMaxLength(40).IsRequired();
        b.Property(e => e.FonepayPrn).HasMaxLength(80);
        b.Property(e => e.CustomerNote).HasMaxLength(500);
        b.Property(e => e.FulfilmentNote).HasMaxLength(300);
        b.Property(e => e.FulfilmentStatus).HasConversion<string>().HasMaxLength(20).IsRequired()
            .HasDefaultValue(WebFulfilmentStatus.Received);
        b.Property(e => e.PaymentStatus).HasConversion<string>().HasMaxLength(15).IsRequired()
            .HasDefaultValue(WebPaymentStatus.Pending);
        b.Property(e => e.PaymentMethod).HasConversion<string>().HasMaxLength(20)
            .HasDefaultValue(WebPaymentMethod.Cash);
        b.Property(e => e.DeliveryFee).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.PlacedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.StatusChangedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.PaidAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        // The bill itself: Restrict so a voided/returned order still has its
        // web row explaining where it came from.
        b.HasOne(o => o.Order).WithMany().HasForeignKey(o => o.OrderId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(o => o.Customer).WithMany().HasForeignKey(o => o.WebCustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(o => o.DeliveryZone).WithMany().HasForeignKey(o => o.DeliveryZoneId).OnDelete(DeleteBehavior.Restrict);

        // The public tracking lookup — unique per tenant, because the site
        // resolves by this code alone (never by OrderId).
        b.HasIndex(e => new { e.CompanyId, e.TrackingCode }).IsUnique();
        // One row per bill; also the "did this bill come from the web?" check
        // the POS does when it lists online orders.
        b.HasIndex(e => new { e.CompanyId, e.OrderId }).IsUnique();
        // The ops board: "what is still open", newest first.
        b.HasIndex(e => new { e.CompanyId, e.FulfilmentStatus, e.PlacedAtUtc })
            .HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => new { e.CompanyId, e.WebCustomerId }).HasFilter("[IsDeleted] = 0");
    }
}

/// <summary>One online payment attempt per provider reference (see
/// <c>Domain/Web/PaymentAttempt.cs</c>). Schema conventions match the rest of
/// [Web]: NEWSEQUENTIALID, string enums with CHECKs, company FK Restrict.</summary>
public class PaymentAttemptConfiguration : IEntityTypeConfiguration<PaymentAttempt>
{
    public void Configure(EntityTypeBuilder<PaymentAttempt> b)
    {
        b.ToTable("PaymentAttempts", "Web", t =>
        {
            t.HasCheckConstraint("CK_PaymentAttempts_Amount", "[Amount] > 0");
            t.HasCheckConstraint("CK_PaymentAttempts_Method",
                "[Method] IN (N'Cash', N'Fonepay', N'ESewa')");
            t.HasCheckConstraint("CK_PaymentAttempts_Status",
                "[Status] IN (N'Initiated', N'Paid', N'Failed')");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Reference).HasMaxLength(80).IsRequired();
        b.Property(e => e.CorrelationId).HasMaxLength(80);
        b.Property(e => e.QrPayload).HasMaxLength(2000);
        b.Property(e => e.Amount).HasPrecision(18, 2);
        b.Property(e => e.Method).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(e => e.Status).HasConversion<string>().HasMaxLength(20).IsRequired()
            .HasDefaultValue(WebPaymentAttemptStatus.Initiated);
        b.Property(e => e.LastDetail).HasMaxLength(300);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.PaidAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(a => a.Order).WithMany().HasForeignKey(a => a.WebOrderId).OnDelete(DeleteBehavior.Restrict);

        // "What has this order tried?" (admin panel) and "is it still open?".
        b.HasIndex(e => new { e.CompanyId, e.WebOrderId });
        b.HasIndex(e => new { e.CompanyId, e.Status, e.CreatedAtUtc }).HasFilter("[IsDeleted] = 0");
        // One row per provider reference: two rows claiming the same PRN would
        // make the status poll ambiguous. Retries mint a NEW reference, so they
        // legitimately get their own row.
        b.HasIndex(e => new { e.CompanyId, e.Method, e.Reference }).IsUnique();
    }
}
