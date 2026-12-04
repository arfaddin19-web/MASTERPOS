using MasterPOS.Domain.Appointments;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasterPOS.Infrastructure.Persistence.Configurations.Appointments;

// Appointments (barber/salon booking) tables. Same shape conventions as the
// rest of the app: NEWSEQUENTIALID key, audit columns, string-converted enum
// backed by a CHECK constraint, company/branch FKs Restrict, filtered indexes
// on the soft-delete flag.

public class AppointmentConfiguration : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> b)
    {
        b.ToTable("Appointments", "Appointments", t =>
        {
            t.HasCheckConstraint("CK_Appointments_Status",
                "[Status] IN (N'Booked', N'Completed', N'Cancelled', N'NoShow')");
            t.HasCheckConstraint("CK_Appointments_Times", "[EndTime] > [StartTime]");
            t.HasCheckConstraint("CK_Appointments_Charge", "[ChargeAmount] IS NULL OR [ChargeAmount] >= 0");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.AppointmentDate).HasColumnType("date");
        b.Property(e => e.StartTime).HasColumnType("time");
        b.Property(e => e.EndTime).HasColumnType("time");
        b.Property(e => e.ClientName).HasMaxLength(120).IsRequired();
        b.Property(e => e.Phone).HasMaxLength(30);
        b.Property(e => e.ServiceName).HasMaxLength(200).IsRequired();
        b.Property(e => e.StaffName).HasMaxLength(120);
        b.Property(e => e.ChargeAmount).HasPrecision(18, 2);
        b.Property(e => e.Status).HasConversion<string>().HasMaxLength(15).IsRequired()
            .HasDefaultValue(AppointmentStatus.Booked);
        b.Property(e => e.Notes).HasMaxLength(500);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Branch>().WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);

        // The two hot query paths: one day/week of bookings per company, and
        // per-staff overlap lookups within a date.
        b.HasIndex(e => new { e.CompanyId, e.AppointmentDate }).HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => new { e.CompanyId, e.StaffName, e.AppointmentDate }).HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => new { e.CompanyId, e.Status }).HasFilter("[IsDeleted] = 0");
    }
}
