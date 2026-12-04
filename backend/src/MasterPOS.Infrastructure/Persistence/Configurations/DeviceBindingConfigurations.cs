using MasterPOS.Domain.Core;
using MasterPOS.Domain.Masters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasterPOS.Infrastructure.Persistence.Configurations;

public class DeviceBindingConfiguration : IEntityTypeConfiguration<DeviceBinding>
{
    public void Configure(EntityTypeBuilder<DeviceBinding> b)
    {
        b.ToTable("DeviceBindings", "Masters");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.DeviceId).HasMaxLength(64).IsRequired();
        b.Property(e => e.TerminalName).HasMaxLength(50).IsRequired();
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Branch).WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);
        // TerminalName is a plain name column (no FK) — same contract as
        // PosSession/Order/CashPayout: the service validates it against the
        // Terminals master, and a renamed/deactivated terminal never dangles
        // a constraint. Terminal nav stays for lookup convenience.

        // One live binding per device per company; a soft-deleted row frees the
        // device to register again (rebind = update, unbind = soft delete).
        b.HasIndex(e => new { e.CompanyId, e.DeviceId }).IsUnique().HasFilter("[IsDeleted] = 0");

        // Phase 3 print-agent heartbeat (protocol §4.1): nullable so the
        // existing POS-device rows need no backfill; only the agent's poll
        // writes them.
        b.Property(e => e.LastSeenUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.AgentVersion).HasMaxLength(20);
    }
}