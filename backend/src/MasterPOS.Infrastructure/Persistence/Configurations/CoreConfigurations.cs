using MasterPOS.Domain.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasterPOS.Infrastructure.Persistence.Configurations;

public class CompanyConfiguration : IEntityTypeConfiguration<Company>
{
    public void Configure(EntityTypeBuilder<Company> b)
    {
        b.ToTable("Companies", "Core", t =>
        {
            t.HasCheckConstraint("CK_Companies_BusinessType", "[BusinessType] IN (N'Cafe', N'Trading', N'Hotel')");
            t.HasCheckConstraint("CK_Companies_TaxRegistrationType", "[TaxRegistrationType] IN (N'VAT', N'PAN')");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Name).HasMaxLength(200).IsRequired();

        // Org code for login (roadmap §4.5). FILTERED unique: SQL Server
        // treats NULLs as equal in a plain unique index, so without the
        // filter only ONE slug-less company could ever exist — which would
        // break every OnPrem install (they are all NULL) the moment a second
        // company row appeared. The filter lets any number of NULLs coexist
        // while keeping real codes globally unique.
        b.Property(e => e.Slug).HasMaxLength(50);
        b.HasIndex(e => e.Slug).IsUnique().HasFilter("[Slug] IS NOT NULL");
        b.Property(e => e.BusinessType).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(e => e.TaxRegistrationType).HasConversion(EnumConverters.TaxRegistrationType).HasMaxLength(10).IsRequired();
        b.Property(e => e.VatRegistrationNumber).HasMaxLength(30);
        b.Property(e => e.VatRatePercent).HasPrecision(5, 2).HasDefaultValue(13.00m);
        b.Property(e => e.PanBillEnabled).HasDefaultValue(false);
        b.Property(e => e.PrimaryCurrencyCode).HasMaxLength(3).HasDefaultValue("NPR");
        b.Property(e => e.PayrollEnabled).HasDefaultValue(true);
        b.Property(e => e.KitchenDisplayEnabled).HasDefaultValue(true);
        // Existing installs keep the Website heading until Modules says no —
        // the column default must be TRUE (a CLR-false default would flip
        // every live install's nav the moment the migration lands).
        b.Property(e => e.WebsiteEnabled).HasDefaultValue(true);
        b.Property(e => e.AutoGenerateItemCode).HasDefaultValue(true);
        b.Property(e => e.AllowNegativeStock).HasDefaultValue(false);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);
    }
}

public class BranchConfiguration : IEntityTypeConfiguration<Branch>
{
    public void Configure(EntityTypeBuilder<Branch> b)
    {
        b.ToTable("Branches", "Core");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Name).HasMaxLength(150).IsRequired();
        b.Property(e => e.City).HasMaxLength(100);
        b.Property(e => e.Address).HasMaxLength(300);
        b.Property(e => e.Phone).HasMaxLength(30);
        b.Property(e => e.IsPrimary).HasDefaultValue(false);
        b.Property(e => e.IsActive).HasDefaultValue(true);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne(e => e.Company).WithMany(c => c.Branches)
            .HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => e.CompanyId).HasFilter("[IsDeleted] = 0");
    }
}

public class FiscalYearConfiguration : IEntityTypeConfiguration<FiscalYear>
{
    public void Configure(EntityTypeBuilder<FiscalYear> b)
    {
        b.ToTable("FiscalYears", "Core");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Label).HasMaxLength(10).IsRequired();
        b.Property(e => e.StartDate).HasColumnType("date").IsRequired();
        b.Property(e => e.EndDate).HasColumnType("date").IsRequired();
        b.Property(e => e.IsCurrent).HasDefaultValue(false);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => new { e.CompanyId, e.Label }).IsUnique();
        b.HasIndex(e => new { e.CompanyId, e.StartDate });
    }
}

public class PrintFormatSettingConfiguration : IEntityTypeConfiguration<PrintFormatSetting>
{
    public void Configure(EntityTypeBuilder<PrintFormatSetting> b)
    {
        b.ToTable("PrintFormatSettings", "Core");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.DocumentType).HasMaxLength(30).IsRequired();
        b.Property(e => e.Format).HasMaxLength(10).IsRequired();
        b.Property(e => e.ShowPhone).HasDefaultValue(true);
        b.Property(e => e.ShowAddress).HasDefaultValue(true);
        b.Property(e => e.ShowVat).HasDefaultValue(true);
        b.Property(e => e.ShowPan).HasDefaultValue(true);
        b.Property(e => e.FooterText).HasMaxLength(300);

        b.HasOne(e => e.Company).WithMany()
            .HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => e.CompanyId);
    }
}

public class SettingsPinConfiguration : IEntityTypeConfiguration<SettingsPin>
{
    public void Configure(EntityTypeBuilder<SettingsPin> b)
    {
        b.ToTable("SettingsPins", "Core");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.PinHash).HasMaxLength(300).IsRequired();
        b.Property(e => e.UpdatedAtUtc).HasColumnType("datetime2(3)");

        b.HasOne(e => e.Company).WithMany()
            .HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => e.CompanyId).IsUnique();
    }
}
