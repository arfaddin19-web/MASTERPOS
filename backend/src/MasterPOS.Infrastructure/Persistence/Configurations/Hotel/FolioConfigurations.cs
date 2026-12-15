using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Hotel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasterPOS.Infrastructure.Persistence.Configurations.Hotel;

// HMS Phase 2 — Folio tables (Hotel schema). One folio per stay; charges and
// payments hang off it. Same shape conventions as FrontDeskConfigurations.

public class FolioConfiguration : IEntityTypeConfiguration<Folio>
{
    public void Configure(EntityTypeBuilder<Folio> b)
    {
        b.ToTable("Folios", "Hotel", t =>
        {
            t.HasCheckConstraint("CK_Folios_Status", "[Status] IN (N'Open', N'Settled', N'Void')");
            t.HasCheckConstraint("CK_Folios_Advance", "[AdvanceAmount] >= 0");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.GuestName).HasMaxLength(150).IsRequired();
        b.Property(e => e.RoomNumber).HasMaxLength(20).IsRequired();
        b.Property(e => e.Status).HasConversion<string>().HasMaxLength(15).IsRequired();
        b.Property(e => e.AdvanceAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.OpenedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.SettledAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.Notes).HasMaxLength(500);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Branch>().WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<RoomStay>().WithMany().HasForeignKey(e => e.RoomStayId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Guest>().WithMany().HasForeignKey(e => e.GuestId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.MasterFolio).WithMany().HasForeignKey(e => e.MasterFolioId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.CompanyId, e.RoomStayId }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => new { e.CompanyId, e.Status }).HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => e.MasterFolioId);
    }
}

public class FolioChargeConfiguration : IEntityTypeConfiguration<FolioCharge>
{
    public void Configure(EntityTypeBuilder<FolioCharge> b)
    {
        b.ToTable("FolioCharges", "Hotel", t =>
        {
            t.HasCheckConstraint("CK_FolioCharges_Type",
                "[ChargeType] IN (N'Room', N'Restaurant', N'Laundry', N'Service', N'Other')");
            t.HasCheckConstraint("CK_FolioCharges_Quantity", "[Quantity] > 0");
            // <> 0, not >= 0: a void posts a NEGATIVE reversal row (the
            // original is never deleted, so both sides stay on the bill and in
            // the revenue reports). Service code still only ever posts >= 0.
            t.HasCheckConstraint("CK_FolioCharges_Amount", "[Amount] <> 0");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.ChargeType).HasConversion<string>().HasMaxLength(15).IsRequired();
        b.Property(e => e.Description).HasMaxLength(250).IsRequired();
        b.Property(e => e.Quantity).HasPrecision(18, 3).HasDefaultValue(1m);
        b.Property(e => e.UnitPrice).HasPrecision(18, 4);
        b.Property(e => e.Amount).HasPrecision(18, 2);
        b.Property(e => e.BusinessDate).HasColumnType("date");
        b.Property(e => e.SourceChargeId);
        b.Property(e => e.PostedAtUtc).HasColumnType("datetime2(3)");
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Folio).WithMany(f => f.Charges).HasForeignKey(e => e.FolioId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(e => e.FolioId);
        b.HasIndex(e => new { e.FolioId, e.ChargeType, e.BusinessDate });
    }
}

public class FolioPaymentConfiguration : IEntityTypeConfiguration<FolioPayment>
{
    public void Configure(EntityTypeBuilder<FolioPayment> b)
    {
        b.ToTable("FolioPayments", "Hotel", t =>
        {
            t.HasCheckConstraint("CK_FolioPayments_Mode",
                "[PaymentMode] IN (N'Cash', N'Card', N'Qr', N'Company', N'Bank', N'Other')");
            // <> 0, not > 0: a refund is a negative payment against the same
            // folio. Service code still only receives positive amounts.
            t.HasCheckConstraint("CK_FolioPayments_Amount", "[Amount] <> 0");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.PaymentMode).HasConversion<string>().HasMaxLength(15).IsRequired();
        b.Property(e => e.Amount).HasPrecision(18, 2);
        b.Property(e => e.Reference).HasMaxLength(100);
        b.Property(e => e.ReceivedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.Notes).HasMaxLength(250);
        b.Property(e => e.RefundOfPaymentId);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Folio).WithMany(f => f.Payments).HasForeignKey(e => e.FolioId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(e => e.FolioId);
    }
}

public class CityLedgerReceiptConfiguration : IEntityTypeConfiguration<CityLedgerReceipt>
{
    public void Configure(EntityTypeBuilder<CityLedgerReceipt> b)
    {
        b.ToTable("CityLedgerReceipts", "Hotel", t =>
        {
            t.HasCheckConstraint("CK_CityLedgerReceipts_Mode",
                "[PaymentMode] IN (N'Cash', N'Card', N'Qr', N'Company', N'Bank', N'Other')");
            t.HasCheckConstraint("CK_CityLedgerReceipts_Amount", "[Amount] > 0");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Amount).HasPrecision(18, 2);
        b.Property(e => e.PaymentMode).HasConversion<string>().HasMaxLength(15).IsRequired();
        b.Property(e => e.Reference).HasMaxLength(100);
        b.Property(e => e.ReceivedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.Notes).HasMaxLength(250);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.CompanyId, e.PartyId }).HasFilter("[IsDeleted] = 0");
    }
}
