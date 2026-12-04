using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Hotel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasterPOS.Infrastructure.Persistence.Configurations.Hotel;

// HMS Phase 2 — Front Desk tables (Hotel schema). Same shape conventions as
// HotelConfigurations: NEWSEQUENTIALID, audit columns, string-converted enums
// backed by CHECK constraints, company/branch FKs Restrict, soft-delete filter
// on natural-key unique indexes.

public class GuestConfiguration : IEntityTypeConfiguration<Guest>
{
    public void Configure(EntityTypeBuilder<Guest> b)
    {
        b.ToTable("Guests", "Hotel", t =>
        {
            t.HasCheckConstraint("CK_Guests_IdType", "[IdType] IS NULL OR [IdType] IN (N'Citizenship', N'Passport', N'DrivingLicense', N'Other')");
            t.HasCheckConstraint("CK_Guests_Loyalty", "[LoyaltyPoints] >= 0");
            t.HasCheckConstraint("CK_Guests_DoNotRent",
                "[IsDoNotRent] = 0 OR ([DoNotRentReason] IS NOT NULL AND LEN(LTRIM(RTRIM([DoNotRentReason]))) > 0)");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.GuestName).HasMaxLength(150).IsRequired();
        b.Property(e => e.Phone).HasMaxLength(30).IsRequired();
        b.Property(e => e.Email).HasMaxLength(150);
        b.Property(e => e.Nationality).HasMaxLength(100);
        b.Property(e => e.City).HasMaxLength(100);
        b.Property(e => e.DateOfBirth).HasColumnType("date");
        b.Property(e => e.IdType).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.IdNumber).HasMaxLength(50);
        b.Property(e => e.VisaType).HasMaxLength(50);
        b.Property(e => e.VisaNumber).HasMaxLength(50);
        b.Property(e => e.VisaExpiry).HasColumnType("date");
        b.Property(e => e.Company).HasMaxLength(150);
        b.Property(e => e.DoNotRentReason).HasMaxLength(250);
        b.Property(e => e.Preferences).HasMaxLength(500);
        b.Property(e => e.LoyaltyPoints).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.IsVip).HasDefaultValue(false);
        b.Property(e => e.IsDoNotRent).HasDefaultValue(false);
        b.Property(e => e.IsActive).HasDefaultValue(true);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Branch>().WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.CompanyId, e.GuestName }).HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => new { e.CompanyId, e.Phone }).HasFilter("[IsDeleted] = 0");
    }
}

public class ReservationConfiguration : IEntityTypeConfiguration<Reservation>
{
    public void Configure(EntityTypeBuilder<Reservation> b)
    {
        b.ToTable("Reservations", "Hotel", t =>
        {
            t.HasCheckConstraint("CK_Reservations_Status",
                "[Status] IN (N'Tentative', N'Confirmed', N'CheckedIn', N'CheckedOut', N'Cancelled', N'NoShow')");
            t.HasCheckConstraint("CK_Reservations_Source",
                "[Source] IN (N'WalkIn', N'Phone', N'Online', N'Agent', N'Other')");
            t.HasCheckConstraint("CK_Reservations_Adults", "[Adults] >= 1 AND [Children] >= 0");
            t.HasCheckConstraint("CK_Reservations_Dates", "[DepartureDate] > [ArrivalDate]");
            t.HasCheckConstraint("CK_Reservations_Advance", "[AdvanceAmount] >= 0");
            t.HasCheckConstraint("CK_Reservations_CancelFee", "[CancellationFeeAmount] >= 0");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.ReservationNumber).HasMaxLength(30).IsRequired();
        b.Property(e => e.GuestName).HasMaxLength(150).IsRequired();
        b.Property(e => e.ArrivalDate).HasColumnType("date");
        b.Property(e => e.DepartureDate).HasColumnType("date");
        b.Property(e => e.Status).HasConversion<string>().HasMaxLength(15).IsRequired();
        b.Property(e => e.Source).HasConversion<string>().HasMaxLength(15).IsRequired();
        b.Property(e => e.CompanyOrAgent).HasMaxLength(150);
        b.Property(e => e.AdvanceAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.CancellationFeeAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.SpecialRequests).HasMaxLength(500);
        b.Property(e => e.Notes).HasMaxLength(1000);
        b.Property(e => e.HoldUntilUtc).HasColumnType("datetime2(3)");
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Branch>().WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Guest>().WithMany().HasForeignKey(e => e.GuestId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GuestCategory>().WithMany().HasForeignKey(e => e.GuestCategoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<RatePlan>().WithMany().HasForeignKey(e => e.RatePlanId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Currency>().WithMany().HasForeignKey(e => e.CurrencyId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.CompanyId, e.ReservationNumber }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => new { e.CompanyId, e.ArrivalDate }).HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => new { e.CompanyId, e.Status }).HasFilter("[IsDeleted] = 0");
    }
}

public class ReservationRoomConfiguration : IEntityTypeConfiguration<ReservationRoom>
{
    public void Configure(EntityTypeBuilder<ReservationRoom> b)
    {
        b.ToTable("ReservationRooms", "Hotel", t => t.HasCheckConstraint("CK_ReservationRooms_Rate", "[NightlyRate] >= 0"));
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.NightlyRate).HasPrecision(18, 4).HasDefaultValue(0m);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Reservation).WithMany(r => r.Rooms).HasForeignKey(e => e.ReservationId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(e => e.RoomType).WithMany().HasForeignKey(e => e.RoomTypeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Room).WithMany().HasForeignKey(e => e.RoomId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => e.ReservationId);
    }
}

public class RoomStayConfiguration : IEntityTypeConfiguration<RoomStay>
{
    public void Configure(EntityTypeBuilder<RoomStay> b)
    {
        b.ToTable("RoomStays", "Hotel", t => t.HasCheckConstraint("CK_RoomStays_Status",
            "[Status] IN (N'InHouse', N'CheckedOut', N'NoShow')"));
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.GuestName).HasMaxLength(150).IsRequired();
        b.Property(e => e.CheckInAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.ExpectedCheckOut).HasColumnType("date");
        b.Property(e => e.CheckOutAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.NightlyRate).HasPrecision(18, 4).HasDefaultValue(0m);
        b.Property(e => e.Status).HasConversion<string>().HasMaxLength(15).IsRequired();
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Branch>().WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Room>().WithMany().HasForeignKey(e => e.RoomId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Guest>().WithMany().HasForeignKey(e => e.GuestId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.CompanyId, e.Status }).HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => new { e.CompanyId, e.RoomId }).HasFilter("[IsDeleted] = 0");
    }
}

public class RoomStatusConfiguration : IEntityTypeConfiguration<RoomStatus>
{
    public void Configure(EntityTypeBuilder<RoomStatus> b)
    {
        b.ToTable("RoomStatuses", "Hotel", t =>
        {
            t.HasCheckConstraint("CK_RoomStatuses_Occupancy", "[Occupancy] IN (N'Vacant', N'Occupied', N'OutOfOrder')");
            t.HasCheckConstraint("CK_RoomStatuses_Housekeeping", "[Housekeeping] IN (N'Clean', N'Dirty', N'Inspected')");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Occupancy).HasConversion<string>().HasMaxLength(15).IsRequired();
        b.Property(e => e.Housekeeping).HasConversion<string>().HasMaxLength(15).IsRequired();
        b.Property(e => e.Notes).HasMaxLength(500);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Room>().WithMany().HasForeignKey(e => e.RoomId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.CompanyId, e.RoomId }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

public class HotelDayEndConfiguration : IEntityTypeConfiguration<HotelDayEnd>
{
    public void Configure(EntityTypeBuilder<HotelDayEnd> b)
    {
        b.ToTable("HotelDayEnds", "Hotel");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.BusinessDate).HasColumnType("date");
        b.Property(e => e.RunAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.Notes).HasMaxLength(500);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Branch>().WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.CompanyId, e.BusinessDate }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

public class ReservationPaymentConfiguration : IEntityTypeConfiguration<ReservationPayment>
{
    public void Configure(EntityTypeBuilder<ReservationPayment> b)
    {
        b.ToTable("ReservationPayments", "Hotel", t =>
        {
            t.HasCheckConstraint("CK_ReservationPayments_Amount", "[Amount] > 0");
            t.HasCheckConstraint("CK_ReservationPayments_Mode",
                "[PaymentMode] IN (N'Cash', N'Card', N'Qr', N'Company', N'Bank', N'Other')");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.PaymentMode).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(e => e.Amount).HasPrecision(18, 2);
        b.Property(e => e.Reference).HasMaxLength(100);
        b.Property(e => e.Notes).HasMaxLength(500);
        b.Property(e => e.ReceivedAtUtc).HasColumnType("datetime2(3)");
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Reservation).WithMany().HasForeignKey(e => e.ReservationId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(e => new { e.CompanyId, e.ReservationId }).HasFilter("[IsDeleted] = 0");
    }
}
