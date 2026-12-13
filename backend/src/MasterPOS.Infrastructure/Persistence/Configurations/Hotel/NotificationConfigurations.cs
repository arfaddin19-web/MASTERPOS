using MasterPOS.Domain.Core;
using MasterPOS.Domain.Hotel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasterPOS.Infrastructure.Persistence.Configurations.Hotel;

// HMS Notifications (section-3 slice 6) — Hotel schema, same conventions as
// the rest of the module.

public class HotelNotificationConfiguration : IEntityTypeConfiguration<HotelNotification>
{
    public void Configure(EntityTypeBuilder<HotelNotification> b)
    {
        b.ToTable("Notifications", "Hotel");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Kind).HasMaxLength(30).IsRequired();
        b.Property(e => e.Title).HasMaxLength(200).IsRequired();
        b.Property(e => e.Body).HasMaxLength(500);
        b.Property(e => e.IsRead).HasDefaultValue(false);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        // The feed reads unread-first per company.
        b.HasIndex(e => new { e.CompanyId, e.IsRead });
    }
}
