using MasterPOS.Domain.Core;
using MasterPOS.Domain.Hotel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasterPOS.Infrastructure.Persistence.Configurations.Hotel;

// Master folio (shared group bill) — Hotel schema, same conventions.

public class MasterFolioConfiguration : IEntityTypeConfiguration<MasterFolio>
{
    public void Configure(EntityTypeBuilder<MasterFolio> b)
    {
        b.ToTable("MasterFolios", "Hotel");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Name).HasMaxLength(150).IsRequired();
        b.Property(e => e.CustomerName).HasMaxLength(100);
        b.Property(e => e.Phone).HasMaxLength(20);
        b.Property(e => e.Notes).HasMaxLength(500);
        HotelConfigHelpers.ApplyAudit(b);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(e => new { e.CompanyId, e.Name }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}
