using MasterPOS.Domain.Core;
using MasterPOS.Domain.Hotel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasterPOS.Infrastructure.Persistence.Configurations.Hotel;

// HMS Banquet (section-3 slice 5) — same shape conventions as the rest of the
// Hotel schema: Hotel.*, NEWSEQUENTIALID, string enum + CHECK, Company FK
// Restrict, soft-delete-filtered unique natural keys.

public class BanquetHallConfiguration : IEntityTypeConfiguration<BanquetHall>
{
    public void Configure(EntityTypeBuilder<BanquetHall> b)
    {
        b.ToTable("BanquetHalls", "Hotel", t =>
        {
            t.HasCheckConstraint("CK_BanquetHalls_Capacity", "[Capacity] > 0");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Name).HasMaxLength(100).IsRequired();
        b.Property(e => e.Location).HasMaxLength(200);
        b.Property(e => e.Notes).HasMaxLength(500);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.CompanyId, e.Name }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

public class BanquetPackageConfiguration : IEntityTypeConfiguration<BanquetPackage>
{
    public void Configure(EntityTypeBuilder<BanquetPackage> b)
    {
        b.ToTable("BanquetPackages", "Hotel", t =>
        {
            t.HasCheckConstraint("CK_BanquetPackages_Price", "[Price] >= 0");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Name).HasMaxLength(100).IsRequired();
        b.Property(e => e.Description).HasMaxLength(500);
        b.Property(e => e.Price).HasPrecision(18, 2);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.CompanyId, e.Name }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

public class BanquetBookingConfiguration : IEntityTypeConfiguration<BanquetBooking>
{
    public void Configure(EntityTypeBuilder<BanquetBooking> b)
    {
        b.ToTable("BanquetBookings", "Hotel", t =>
        {
            t.HasCheckConstraint("CK_BanquetBookings_Status",
                "[Status] IN (N'Booked', N'Confirmed', N'Completed', N'Cancelled')");
            t.HasCheckConstraint("CK_BanquetBookings_Pax", "[ExpectedPax] > 0");
            t.HasCheckConstraint("CK_BanquetBookings_Rate", "[Rate] >= 0");
            t.HasCheckConstraint("CK_BanquetBookings_Advance", "[AdvanceAmount] >= 0");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.EventName).HasMaxLength(150).IsRequired();
        b.Property(e => e.CustomerName).HasMaxLength(100).IsRequired();
        b.Property(e => e.Phone).HasMaxLength(20).IsRequired();
        b.Property(e => e.EventDate).HasColumnType("date");
        b.Property(e => e.Status).HasConversion<string>().HasMaxLength(15).IsRequired();
        b.Property(e => e.Rate).HasPrecision(18, 2);
        b.Property(e => e.AdvanceAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.Notes).HasMaxLength(500);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Hall).WithMany().HasForeignKey(e => e.BanquetHallId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Package).WithMany().HasForeignKey(e => e.BanquetPackageId).OnDelete(DeleteBehavior.Restrict);
        // The conflict guard's lookup (same hall, same date, still live).
        b.HasIndex(e => new { e.BanquetHallId, e.EventDate });
        b.HasIndex(e => new { e.CompanyId, e.EventDate });
    }
}
