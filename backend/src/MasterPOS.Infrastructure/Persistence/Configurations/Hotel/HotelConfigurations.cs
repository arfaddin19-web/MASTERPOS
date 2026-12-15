using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Hotel;
using MasterPOS.Domain.Masters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasterPOS.Infrastructure.Persistence.Configurations.Hotel;

internal static class HotelConfigHelpers
{
    public static void ApplyAudit(EntityTypeBuilder b)
    {
        b.Property("CreatedAtUtc").HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property("ModifiedAtUtc").HasColumnType("datetime2(3)");
        b.Property("IsDeleted").HasDefaultValue(false);
    }
}

public class CurrencyConfiguration : IEntityTypeConfiguration<Currency>
{
    public void Configure(EntityTypeBuilder<Currency> b)
    {
        b.ToTable("Currencies", "Hotel", t => t.HasCheckConstraint("CK_Currencies_Decimals", "[DecimalPlaces] BETWEEN 0 AND 4"));
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Code).HasMaxLength(3).IsRequired();
        b.Property(e => e.Name).HasMaxLength(50).IsRequired();
        b.Property(e => e.Symbol).HasMaxLength(10);
        b.Property(e => e.DecimalPlaces).HasDefaultValue((byte)2);
        b.Property(e => e.IsBaseCurrency).HasDefaultValue(false);
        b.Property(e => e.IsActive).HasDefaultValue(true);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        // FILTERED for the same reason as ExchangeRates: a soft-deleted
        // currency must not keep its code occupied (no delete endpoint today,
        // so this is latent — but the pattern matches every other Hotel index).
        b.HasIndex(e => new { e.CompanyId, e.Code }).IsUnique()
            .HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => e.CompanyId).IsUnique().HasFilter("[IsBaseCurrency] = 1 AND [IsDeleted] = 0");
    }
}

public class ExchangeRateConfiguration : IEntityTypeConfiguration<ExchangeRate>
{
    public void Configure(EntityTypeBuilder<ExchangeRate> b)
    {
        b.ToTable("ExchangeRates", "Hotel", t =>
        {
            t.HasCheckConstraint("CK_ExchangeRates_Published", "[PublishedRate] > 0");
            t.HasCheckConstraint("CK_ExchangeRates_Margin", "[MarginPercent] >= 0 AND [MarginPercent] < 100");
            t.HasCheckConstraint("CK_ExchangeRates_Source", "[RateSource] IN (N'NRB', N'Manual')");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.RateDate).HasColumnType("date");
        b.Property(e => e.PublishedRate).HasPrecision(18, 4);
        b.Property(e => e.MarginPercent).HasPrecision(5, 2).HasDefaultValue(0m);
        b.Property(e => e.AppliedRate).HasPrecision(18, 4)
            .HasComputedColumnSql("CAST([PublishedRate] * (1 - [MarginPercent] / 100.0) AS decimal(18,4))", stored: true);
        b.Property(e => e.RateSource).HasMaxLength(30).IsRequired().HasDefaultValue("NRB");
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Branch>().WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Currency).WithMany().HasForeignKey(e => e.CurrencyId).OnDelete(DeleteBehavior.Restrict);
        // FILTERED: deletes are soft (the audit interceptor converts Remove()
        // into IsDeleted=1), so without the filter a deleted date could never
        // be re-entered — the insert hit the old row's key with a 500. Every
        // other Hotel unique index already carries this filter.
        b.HasIndex(e => new { e.CompanyId, e.CurrencyId, e.RateDate }).IsUnique()
            .HasFilter("[IsDeleted] = 0");
    }
}

public class AmenityConfiguration : IEntityTypeConfiguration<Amenity>
{
    public void Configure(EntityTypeBuilder<Amenity> b)
    {
        b.ToTable("Amenities", "Hotel");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Name).HasMaxLength(100).IsRequired();
        b.Property(e => e.IsActive).HasDefaultValue(true);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.CompanyId, e.Name }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

public class RoomTypeConfiguration : IEntityTypeConfiguration<RoomType>
{
    public void Configure(EntityTypeBuilder<RoomType> b)
    {
        b.ToTable("RoomTypes", "Hotel", t =>
        {
            t.HasCheckConstraint("CK_RoomTypes_BedType", "[BedType] IN (N'Single', N'Double', N'Twin', N'King')");
            t.HasCheckConstraint("CK_RoomTypes_MaxAdults", "[MaxAdults] >= 1");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Name).HasMaxLength(100).IsRequired();
        b.Property(e => e.ShortCode).HasMaxLength(10);
        b.Property(e => e.BedType).HasConversion<string>().HasMaxLength(10).IsRequired();
        b.Property(e => e.MaxAdults).IsRequired();
        b.Property(e => e.MaxChildren).HasDefaultValue((byte)0);
        b.Property(e => e.ExtraBedAllowed).HasDefaultValue(false);
        b.Property(e => e.Description).HasMaxLength(500);
        b.Property(e => e.IsActive).HasDefaultValue(true);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Branch>().WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ChartOfAccount>().WithMany().HasForeignKey(e => e.RevenueAccountId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.CompanyId, e.Name }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => e.CompanyId).HasFilter("[IsDeleted] = 0");
    }
}

public class RoomTypeAmenityConfiguration : IEntityTypeConfiguration<RoomTypeAmenity>
{
    public void Configure(EntityTypeBuilder<RoomTypeAmenity> b)
    {
        b.ToTable("RoomTypeAmenities", "Hotel");
        b.HasKey(e => new { e.RoomTypeId, e.AmenityId });

        b.HasOne(e => e.RoomType).WithMany(rt => rt.Amenities)
            .HasForeignKey(e => e.RoomTypeId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(e => e.Amenity).WithMany()
            .HasForeignKey(e => e.AmenityId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class FloorBlockConfiguration : IEntityTypeConfiguration<FloorBlock>
{
    public void Configure(EntityTypeBuilder<FloorBlock> b)
    {
        b.ToTable("FloorBlocks", "Hotel");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Name).HasMaxLength(100).IsRequired();
        b.Property(e => e.IsActive).HasDefaultValue(true);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.CompanyId, e.Name }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

public class RoomConfiguration : IEntityTypeConfiguration<Room>
{
    public void Configure(EntityTypeBuilder<Room> b)
    {
        b.ToTable("Rooms", "Hotel");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.RoomNumber).HasMaxLength(50).IsRequired();
        b.Property(e => e.IsSmoking).HasDefaultValue(false);
        b.Property(e => e.Notes).HasMaxLength(500);
        b.Property(e => e.IsActive).HasDefaultValue(true);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Branch>().WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.RoomType).WithMany(rt => rt.Rooms).HasForeignKey(e => e.RoomTypeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.FloorBlock).WithMany().HasForeignKey(e => e.FloorBlockId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.CompanyId, e.RoomNumber }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => e.RoomTypeId).HasFilter("[IsDeleted] = 0");
    }
}

public class GuestCategoryConfiguration : IEntityTypeConfiguration<GuestCategory>
{
    public void Configure(EntityTypeBuilder<GuestCategory> b)
    {
        b.ToTable("GuestCategories", "Hotel");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Name).HasMaxLength(100).IsRequired();
        b.Property(e => e.Code).HasMaxLength(20);
        b.Property(e => e.IsActive).HasDefaultValue(true);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Currency).WithMany().HasForeignKey(e => e.CurrencyId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.CompanyId, e.Name }).IsUnique().HasFilter("[IsDeleted] = 0");
        // One category per preset code per company (filtered: SQL Server would
        // otherwise treat the many NULL codes of hand-made categories as
        // duplicates of each other).
        b.HasIndex(e => new { e.CompanyId, e.Code }).IsUnique()
            .HasFilter("[Code] IS NOT NULL AND [IsDeleted] = 0");
    }
}

public class CancellationPolicyConfiguration : IEntityTypeConfiguration<CancellationPolicy>
{
    public void Configure(EntityTypeBuilder<CancellationPolicy> b)
    {
        b.ToTable("CancellationPolicies", "Hotel", t =>
        {
            t.HasCheckConstraint("CK_CancelPolicies_Unit", "[FreeCancelUnit] IN (N'Days', N'Hours')");
            t.HasCheckConstraint("CK_CancelPolicies_FreeValue", "[FreeCancelValue] >= 0");
            t.HasCheckConstraint("CK_CancelPolicies_LateType", "[LateChargeType] IN (N'None', N'FirstNight', N'PercentOfStay', N'FixedAmount')");
            t.HasCheckConstraint("CK_CancelPolicies_NoShowType", "[NoShowChargeType] IN (N'None', N'FirstNight', N'PercentOfStay', N'FixedAmount')");
            t.HasCheckConstraint("CK_CancelPolicies_LateValue",
                "([LateChargeType] IN (N'None', N'FirstNight') OR [LateChargeValue] IS NOT NULL) AND ([LateChargeValue] IS NULL OR [LateChargeValue] >= 0)");
            t.HasCheckConstraint("CK_CancelPolicies_NoShowValue",
                "([NoShowChargeType] IN (N'None', N'FirstNight') OR [NoShowChargeValue] IS NOT NULL) AND ([NoShowChargeValue] IS NULL OR [NoShowChargeValue] >= 0)");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Name).HasMaxLength(100).IsRequired();
        b.Property(e => e.FreeCancelUnit).HasConversion<string>().HasMaxLength(10).IsRequired();
        b.Property(e => e.FreeCancelValue).HasDefaultValue(0);
        b.Property(e => e.LateChargeType).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(e => e.LateChargeValue).HasPrecision(18, 2);
        b.Property(e => e.NoShowChargeType).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(e => e.NoShowChargeValue).HasPrecision(18, 2);
        b.Property(e => e.IsDefault).HasDefaultValue(false);
        b.Property(e => e.IsActive).HasDefaultValue(true);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.CompanyId, e.Name }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => e.CompanyId).IsUnique().HasFilter("[IsDefault] = 1 AND [IsDeleted] = 0");
    }
}

public class RatePlanConfiguration : IEntityTypeConfiguration<RatePlan>
{
    public void Configure(EntityTypeBuilder<RatePlan> b)
    {
        b.ToTable("RatePlans", "Hotel", t =>
        {
            t.HasCheckConstraint("CK_RatePlans_MealPlan", "[MealPlan] IN (N'EP', N'CP', N'MAP', N'AP')");
            t.HasCheckConstraint("CK_RatePlans_DaysMask", "[ApplicableDaysMask] BETWEEN 0 AND 127");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Name).HasMaxLength(100).IsRequired();
        b.Property(e => e.MealPlan).HasConversion<string>().HasMaxLength(5).IsRequired();
        b.Property(e => e.ValidFrom).HasColumnType("date");
        b.Property(e => e.ValidTo).HasColumnType("date");
        b.Property(e => e.ApplicableDaysMask).HasDefaultValue(127);
        b.Property(e => e.CompanyName).HasMaxLength(200);
        b.Property(e => e.Priority).HasDefaultValue(100);
        b.Property(e => e.TaxInclusive).HasDefaultValue(true);
        b.Property(e => e.IsDefault).HasDefaultValue(false);
        b.Property(e => e.IsActive).HasDefaultValue(true);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Branch>().WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.GuestCategory).WithMany().HasForeignKey(e => e.GuestCategoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.CancellationPolicy).WithMany().HasForeignKey(e => e.CancellationPolicyId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.CompanyId, e.Name }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => new { e.CompanyId, e.GuestCategoryId }).IsUnique().HasFilter("[IsDefault] = 1 AND [IsDeleted] = 0");
    }
}

public class RatePlanRateConfiguration : IEntityTypeConfiguration<RatePlanRate>
{
    public void Configure(EntityTypeBuilder<RatePlanRate> b)
    {
        b.ToTable("RatePlanRates", "Hotel", t => t.HasCheckConstraint("CK_RatePlanRates_Rate", "[NightlyRate] >= 0"));
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.NightlyRate).HasPrecision(18, 4).HasDefaultValue(0m);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.RatePlan).WithMany(p => p.Rates).HasForeignKey(e => e.RatePlanId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(e => e.RoomType).WithMany().HasForeignKey(e => e.RoomTypeId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.RatePlanId, e.RoomTypeId }).IsUnique();
    }
}
