using MasterPOS.Domain.Printing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasterPOS.Infrastructure.Persistence.Configurations;

public class PendingPrintJobConfiguration : IEntityTypeConfiguration<PendingPrintJob>
{
    public void Configure(EntityTypeBuilder<PendingPrintJob> b)
    {
        b.ToTable("PrintJobs");

        b.Property(e => e.Printer).HasMaxLength(200).IsRequired();
        b.Property(e => e.DocName).HasMaxLength(120).IsRequired();
        b.Property(e => e.Text).IsRequired();
        b.Property(e => e.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(e => e.LastError).HasMaxLength(1000);

        // The worker's poll: oldest pending jobs first. The (Status, CreatedAtUtc)
        // composite keeps the poll on the index instead of scanning the table.
        b.HasIndex(e => new { e.Status, e.CreatedAtUtc });

        // Tenancy (Phase 1): per-company lookup for the queue — today's
        // single-company installs never filter on it, but the Phase 3 print
        // agent pulls "jobs for MY company" and Cloud mode's per-tenant
        // queries need it. Separate from the poll index above, whose leading
        // column must stay Status for the drain order.
        b.HasIndex(e => e.CompanyId);

        // Phase 3 agent lease (PRINT-AGENT-PROTOCOL §6.2): the lease CTE
        // scans CompanyId + Status ordered by CreatedAtUtc — this composite
        // keeps that an index seek, not a table scan, on a shared cloud DB
        // where the table spans every tenant.
        b.HasIndex(e => new { e.CompanyId, e.Status, e.CreatedAtUtc });

        // Phase 3: nullable — NULL only for agent-era rows whose printer
        // name isn't in the Printers master (branch-agnostic, §7).
        b.Property(e => e.BranchId);
        b.Property(e => e.LeasedBy);
        b.Property(e => e.LeasedUntilUtc).HasColumnType("datetime2(3)");
    }
}

/// <summary>One-time print-agent enrollment codes (Phase 3,
/// PRINT-AGENT-PROTOCOL §4.2). Lives in schema Print alongside the queue it
/// provisions agents for.</summary>
public class PrintAgentEnrollmentConfiguration : IEntityTypeConfiguration<PrintAgentEnrollment>
{
    public void Configure(EntityTypeBuilder<PrintAgentEnrollment> b)
    {
        b.ToTable("PrintAgentEnrollments", "Print");

        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");

        b.Property(e => e.Name).HasMaxLength(50).IsRequired();
        // SHA-256 hex = exactly 64 chars.
        b.Property(e => e.CodeHash).HasMaxLength(64).IsRequired();
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ExpiresAtUtc).HasColumnType("datetime2(3)").IsRequired();
        b.Property(e => e.ConsumedAtUtc).HasColumnType("datetime2(3)");

        // The enrollment lookup (exchange) and the admin's recent-codes list.
        b.HasIndex(e => e.CodeHash).IsUnique();
        b.HasIndex(e => new { e.CompanyId, e.CreatedAtUtc });
    }
}