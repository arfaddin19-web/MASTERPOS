using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasterPOS.Infrastructure.Persistence.Configurations;

public class StockLedgerEntryConfiguration : IEntityTypeConfiguration<StockLedgerEntry>
{
    public void Configure(EntityTypeBuilder<StockLedgerEntry> b)
    {
        b.ToTable("StockLedgerEntries", "Inventory", t => t.HasCheckConstraint(
            "CK_StockLedgerEntries_ReferenceType",
            "[ReferenceType] IN (N'PurchaseInvoice', N'PurchaseReturn', N'Order', N'SalesReturn', N'Adjustment', N'TransferOut', N'TransferIn', N'OpeningStock', N'Settlement')"));
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.QuantityIn).HasPrecision(18, 3).HasDefaultValue(0m);
        b.Property(e => e.QuantityOut).HasPrecision(18, 3).HasDefaultValue(0m);
        b.Property(e => e.ReferenceType).HasConversion<string>().HasMaxLength(30).IsRequired();
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Warehouse).WithMany().HasForeignKey(e => e.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Product).WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => new { e.ProductId, e.WarehouseId, e.MovementDate });
    }
}

public class StockValueLayerConfiguration : IEntityTypeConfiguration<StockValueLayer>
{
    public void Configure(EntityTypeBuilder<StockValueLayer> b)
    {
        // No check constraint on ReferenceType: unlike the quantity ledger,
        // this table also records the perpetual cutover seed, whose label
        // ('OpeningValue') is not one of the stock-movement reasons.
        b.ToTable("StockValueLayers", "Inventory");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Quantity).HasPrecision(18, 3).HasDefaultValue(0m);
        b.Property(e => e.QuantityRemaining).HasPrecision(18, 3).HasDefaultValue(0m);
        // 6 dp, not 4: unit cost is derived as value ÷ quantity, so a coarse
        // scale would let a bulk receipt drift by paise per unit — enough to
        // break "Stock in Hand balance == Σ layers" on a big line.
        b.Property(e => e.UnitCost).HasPrecision(18, 6).HasDefaultValue(0m);
        b.Property(e => e.ReferenceType).HasMaxLength(30).IsRequired();
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Warehouse).WithMany().HasForeignKey(e => e.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Product).WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);

        // The FIFO scan: this company's layers for one product/warehouse,
        // oldest first. Leading with CompanyId also satisfies the tenant-key
        // convention (and the model-wide CompanyId index it enforces).
        b.HasIndex(e => new { e.CompanyId, e.ProductId, e.WarehouseId });
    }
}

public class StockAdjustmentConfiguration : IEntityTypeConfiguration<StockAdjustment>
{
    public void Configure(EntityTypeBuilder<StockAdjustment> b)
    {
        b.ToTable("StockAdjustments", "Inventory", t => t.HasCheckConstraint(
            "CK_StockAdjustments_Status",
            "[Status] IN (N'Posted')"));
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.AdjustmentNumber).HasMaxLength(30).IsRequired();
        b.Property(e => e.AdjustmentDateBs).HasMaxLength(10);
        b.Property(e => e.Narration).HasMaxLength(500);
        b.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Branch).WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Warehouse).WithMany().HasForeignKey(e => e.WarehouseId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => new { e.CompanyId, e.AdjustmentNumber }).IsUnique();
        b.HasIndex(e => new { e.CompanyId, e.Status }).HasFilter("[IsDeleted] = 0");
    }
}

public class StockAdjustmentLineConfiguration : IEntityTypeConfiguration<StockAdjustmentLine>
{
    public void Configure(EntityTypeBuilder<StockAdjustmentLine> b)
    {
        b.ToTable("StockAdjustmentLines", "Inventory");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.SystemQuantity).HasPrecision(18, 3);
        b.Property(e => e.CountedQuantity).HasPrecision(18, 3);
        b.Property(e => e.Variance).HasPrecision(18, 3);

        b.HasOne(e => e.StockAdjustment).WithMany(e => e.Lines).HasForeignKey(e => e.StockAdjustmentId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(e => e.Product).WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => e.StockAdjustmentId);
    }
}

public class StockSettlementConfiguration : IEntityTypeConfiguration<StockSettlement>
{
    public void Configure(EntityTypeBuilder<StockSettlement> b)
    {
        b.ToTable("StockSettlements", "Inventory", t => t.HasCheckConstraint(
            "CK_StockSettlements_Status",
            "[Status] IN (N'Posted')"));
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.SettlementNumber).HasMaxLength(30).IsRequired();
        b.Property(e => e.SettlementDateBs).HasMaxLength(10);
        b.Property(e => e.Reason).HasMaxLength(30);
        b.Property(e => e.Narration).HasMaxLength(500);
        b.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Branch).WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Warehouse).WithMany().HasForeignKey(e => e.WarehouseId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => new { e.CompanyId, e.SettlementNumber }).IsUnique();
        b.HasIndex(e => new { e.CompanyId, e.Status }).HasFilter("[IsDeleted] = 0");
    }
}

public class StockSettlementLineConfiguration : IEntityTypeConfiguration<StockSettlementLine>
{
    public void Configure(EntityTypeBuilder<StockSettlementLine> b)
    {
        b.ToTable("StockSettlementLines", "Inventory");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.SystemQuantity).HasPrecision(18, 3);
        b.Property(e => e.WriteOffQuantity).HasPrecision(18, 3);
        b.Property(e => e.Reason).HasMaxLength(30);

        b.HasOne(e => e.StockSettlement).WithMany(e => e.Lines).HasForeignKey(e => e.StockSettlementId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(e => e.Product).WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => e.StockSettlementId);
    }
}

public class StockTransferConfiguration : IEntityTypeConfiguration<StockTransfer>
{
    public void Configure(EntityTypeBuilder<StockTransfer> b)
    {
        b.ToTable("StockTransfers", "Inventory", t =>
        {
            t.HasCheckConstraint("CK_StockTransfers_DifferentWarehouses", "[FromWarehouseId] <> [ToWarehouseId]");
            t.HasCheckConstraint("CK_StockTransfers_Status", "[Status] IN (N'Draft', N'InTransit', N'Completed', N'Cancelled')");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.TransferNumber).HasMaxLength(30).IsRequired();
        b.Property(e => e.TransferDateBs).HasMaxLength(10);
        b.Property(e => e.Narration).HasMaxLength(500);
        b.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Branch).WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.FromWarehouse).WithMany().HasForeignKey(e => e.FromWarehouseId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.ToWarehouse).WithMany().HasForeignKey(e => e.ToWarehouseId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => new { e.CompanyId, e.TransferNumber }).IsUnique();
        b.HasIndex(e => new { e.CompanyId, e.Status }).HasFilter("[IsDeleted] = 0");
    }
}

public class StockTransferLineConfiguration : IEntityTypeConfiguration<StockTransferLine>
{
    public void Configure(EntityTypeBuilder<StockTransferLine> b)
    {
        b.ToTable("StockTransferLines", "Inventory");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Quantity).HasPrecision(18, 3);

        b.HasOne(e => e.StockTransfer).WithMany(e => e.Lines).HasForeignKey(e => e.StockTransferId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(e => e.Product).WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Unit).WithMany().HasForeignKey(e => e.UnitId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => e.StockTransferId);
    }
}

public class OpeningStockConfiguration : IEntityTypeConfiguration<OpeningStock>
{
    public void Configure(EntityTypeBuilder<OpeningStock> b)
    {
        b.ToTable("OpeningStock", "Inventory");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.VoucherNumber).HasColumnType("nvarchar(20)").IsRequired();
        b.Property(e => e.OpeningDate).HasColumnType("date");
        b.Property(e => e.OpeningDateBs).HasColumnType("nvarchar(12)");
        b.Property(e => e.Narration).HasColumnType("nvarchar(500)");
        b.Property(e => e.Status).HasConversion<string>().HasColumnType("nvarchar(20)").HasMaxLength(20);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Warehouse).WithMany().HasForeignKey(e => e.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(e => e.Lines).WithOne(l => l.OpeningStock).HasForeignKey(l => l.OpeningStockId).OnDelete(DeleteBehavior.Cascade);

        b.ToTable(t => t.HasCheckConstraint("CK_OpeningStock_Status", "[Status] IN (N'Draft', N'Posted')"));

        b.HasIndex(e => new { e.CompanyId, e.VoucherNumber }).IsUnique();
        b.HasIndex(e => new { e.CompanyId, e.OpeningDate });
        b.HasIndex(e => e.WarehouseId);
    }
}

public class OpeningStockLineConfiguration : IEntityTypeConfiguration<OpeningStockLine>
{
    public void Configure(EntityTypeBuilder<OpeningStockLine> b)
    {
        b.ToTable("OpeningStockLines", "Inventory");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Quantity).HasPrecision(18, 3);
        b.Property(e => e.UnitCost).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne(e => e.OpeningStock).WithMany(o => o.Lines).HasForeignKey(e => e.OpeningStockId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(e => e.Product).WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => e.OpeningStockId);
        b.HasIndex(e => e.ProductId);
    }
}
