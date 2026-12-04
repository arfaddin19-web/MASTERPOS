using MasterPOS.Domain.Core;
using MasterPOS.Domain.Auth;
using MasterPOS.Domain.Masters;
using MasterPOS.Domain.Sales;
using MasterPOS.Domain.Workforce;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MasterPOS.Infrastructure.Persistence.Configurations;

public class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> b)
    {
        b.ToTable("Orders", "Sales", t =>
        {
            t.HasCheckConstraint("CK_Orders_OrderType", "[OrderType] IN (N'DineIn', N'Takeaway', N'Delivery', N'Counter')");
            t.HasCheckConstraint("CK_Orders_Status", "[Status] IN (N'Open', N'PartiallyPaid', N'Paid', N'Cancelled', N'OnHold')");
            t.HasTrigger("trg_Orders_BlockChangesOnClosed");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.OrderNumber).HasMaxLength(30).IsRequired();
        b.Property(e => e.OrderType).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(e => e.Status).HasConversion<string>().HasMaxLength(20).HasDefaultValue(Domain.Common.OrderStatus.Open);
        b.Property(e => e.SubTotalAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.DiscountAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.VatAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.RoundOffAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.GrandTotalAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.Note).HasMaxLength(300);
        b.Property(e => e.BillType).HasMaxLength(10);
        b.Property(e => e.BillNo).HasMaxLength(30);
        b.Property(e => e.OpenedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ClosedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.InvoicePrintCount).HasDefaultValue(0);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        // AmountPaid / AmountRemaining are computed in C# from Payments — not mapped.
        b.Ignore(e => e.AmountPaid);
        b.Ignore(e => e.AmountRemaining);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Branch).WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Table).WithMany().HasForeignKey(e => e.TableId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Customer).WithMany().HasForeignKey(e => e.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(e => e.CashierUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.JournalEntry).WithMany().HasForeignKey(e => e.JournalEntryId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => new { e.CompanyId, e.OrderNumber }).IsUnique();
        // The issued bill number is separate from the internal order number:
        // OrderNumber stays ORD-… for the order's whole life (KOT, table and
        // audit history point at it) while BillNo carries the IRD serial that
        // is leased at close. A bill number is unique per company once issued.
        b.HasIndex(e => new { e.CompanyId, e.BillNo }).IsUnique()
            .HasFilter("[BillNo] IS NOT NULL AND [IsDeleted] = 0");
        b.HasIndex(e => new { e.CompanyId, e.Status }).HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => e.TableId).HasFilter("[TableId] IS NOT NULL AND [IsDeleted] = 0");
        b.HasIndex(e => e.JournalEntryId).IsUnique().HasFilter("[JournalEntryId] IS NOT NULL");
    }
}

public class OrderLineConfiguration : IEntityTypeConfiguration<OrderLine>
{
    public void Configure(EntityTypeBuilder<OrderLine> b)
    {
        b.ToTable("OrderLines", "Sales", t =>
        {
            t.HasCheckConstraint("CK_OrderLines_KotStation", "[KotStation] IS NULL OR [KotStation] IN (N'Kitchen', N'Bar')");
            t.HasCheckConstraint("CK_OrderLines_KotStatus", "[KotStatus] IN (N'Pending', N'Sent', N'Preparing', N'Ready', N'Served')");
            t.HasTrigger("trg_OrderLines_BlockChangesOnClosed");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Quantity).HasPrecision(18, 3);
        b.Property(e => e.UnitPrice).HasPrecision(18, 2);
        b.Property(e => e.Note).HasMaxLength(300);
        b.Property(e => e.KotStation).HasConversion<string?>().HasMaxLength(20);
        b.Property(e => e.KotStatus).HasConversion<string>().HasMaxLength(20).HasDefaultValue(Domain.Common.KotLineStatus.Pending);
        b.Property(e => e.LineTotalAmount).HasPrecision(18, 2);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne(e => e.Order).WithMany(o => o.Lines).HasForeignKey(e => e.OrderId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(e => e.Product).WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => e.OrderId).HasFilter("[IsDeleted] = 0");
    }
}

public class OrderPaymentConfiguration : IEntityTypeConfiguration<OrderPayment>
{
    public void Configure(EntityTypeBuilder<OrderPayment> b)
    {
        b.ToTable("OrderPayments", "Sales", t =>
        {
            t.HasCheckConstraint("CK_OrderPayments_Amount", "[Amount] > 0");
            t.HasCheckConstraint("CK_OrderPayments_PaymentMode", "[PaymentMode] IN (N'Cash', N'Card', N'eSewa', N'Khalti', N'BankTransfer', N'Fonepay', N'Cheque', N'Pdc', N'StaffCredit', N'Credit', N'RoomCharge')");
            t.HasTrigger("trg_OrderPayments_BlockChangesOnClosed");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Amount).HasPrecision(18, 2);
        b.Property(e => e.PaymentMode).HasConversion(EnumConverters.PaymentMode).HasMaxLength(20).IsRequired();
        b.Property(e => e.PaidByLabel).HasMaxLength(50);
        b.Property(e => e.ChequeBankName).HasMaxLength(80);
        b.Property(e => e.ChequeNumber).HasMaxLength(50);
        b.Property(e => e.ChequeDate);
        b.Property(e => e.DepositedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.PaidAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne(e => e.Order).WithMany(o => o.Payments).HasForeignKey(e => e.OrderId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(e => e.Employee).WithMany().HasForeignKey(e => e.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(e => e.CashierUserId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => e.OrderId).HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => e.EmployeeId).HasFilter("[EmployeeId] IS NOT NULL AND [IsDeleted] = 0");
    }
}

public class KotPrintLogConfiguration : IEntityTypeConfiguration<KotPrintLog>
{
    public void Configure(EntityTypeBuilder<KotPrintLog> b)
    {
        b.ToTable("KotPrintLog", "Sales", t => t.HasCheckConstraint(
            "CK_KotPrintLog_Station", "[Station] IN (N'Kitchen', N'Bar')"));
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Station).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(e => e.PrintedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.IsReprint).HasDefaultValue(false);

        b.HasOne(e => e.Order).WithMany().HasForeignKey(e => e.OrderId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(e => e.PrintedByUserId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => e.OrderId);
    }
}

public class KotTicketConfiguration : IEntityTypeConfiguration<KotTicket>
{
    public void Configure(EntityTypeBuilder<KotTicket> b)
    {
        b.ToTable("KotTickets", "Sales", t =>
        {
            t.HasCheckConstraint("CK_KotTickets_Kind", "[Kind] IN (N'Kot', N'Bot')");
            t.HasCheckConstraint("CK_KotTickets_Station", "[Station] IN (N'Kitchen', N'Bar')");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.TicketNumber).HasMaxLength(40).IsRequired();
        b.Property(e => e.Kind).HasConversion<string>().HasMaxLength(10).IsRequired();
        b.Property(e => e.Station).HasConversion<string>().HasMaxLength(20).IsRequired();
        b.Property(e => e.IsReprint).HasDefaultValue(false);
        b.Property(e => e.PrintedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne(e => e.Order).WithMany().HasForeignKey(e => e.OrderId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(e => e.PrintedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => new { e.CompanyId, e.TicketNumber }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => e.OrderId).HasFilter("[IsDeleted] = 0");
    }
}

public class KotTicketLineConfiguration : IEntityTypeConfiguration<KotTicketLine>
{
    public void Configure(EntityTypeBuilder<KotTicketLine> b)
    {
        b.ToTable("KotLines", "Sales");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.ItemName).HasMaxLength(200).IsRequired();
        b.Property(e => e.Quantity).HasPrecision(18, 3);
        b.Property(e => e.Note).HasMaxLength(300);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne(e => e.Ticket).WithMany(t => t.Lines).HasForeignKey(e => e.KotTicketId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<OrderLine>().WithMany().HasForeignKey(e => e.OrderLineId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Product>().WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => e.KotTicketId);
        b.HasIndex(e => e.OrderLineId);
    }
}

public class BillSerialCounterConfiguration : IEntityTypeConfiguration<BillSerialCounter>
{
    public void Configure(EntityTypeBuilder<BillSerialCounter> b)
    {
        b.ToTable("BillSerialCounters", "Sales");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.Key).HasMaxLength(10).IsRequired();
        b.Property(e => e.LastSerial).HasDefaultValue(0);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        // A counter is per company, per sequence AND per fiscal year — a bill
        // type's serials reset to 1 whenever a new fiscal year becomes active.
        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<FiscalYear>().WithMany().HasForeignKey(e => e.FiscalYearId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => new { e.CompanyId, e.Key, e.FiscalYearId }).IsUnique();
    }
}

public class SalesReturnConfiguration : IEntityTypeConfiguration<SalesReturn>
{
    public void Configure(EntityTypeBuilder<SalesReturn> b)
    {
        b.ToTable("SalesReturns", "Sales", t => t.HasTrigger("trg_SalesReturns_Immutable"));
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.CreditNoteNumber).HasMaxLength(30).IsRequired();
        b.Property(e => e.Reason).HasMaxLength(500).IsRequired();
        b.Property(e => e.BillType).HasMaxLength(10).IsRequired();
        b.Property(e => e.OriginalBillNo).HasMaxLength(30).IsRequired();
        b.Property(e => e.CustomerName).HasMaxLength(100);
        b.Property(e => e.CustomerAddress).HasMaxLength(200);
        b.Property(e => e.CustomerPhone).HasMaxLength(30);
        b.Property(e => e.CustomerVatOrPanNumber).HasMaxLength(30);
        b.Property(e => e.TerminalName).HasMaxLength(50);
        b.Property(e => e.SubTotalAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.DiscountAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.VatAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.RoundOffAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.GrandTotalAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.ReturnedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.PrintCount).HasDefaultValue(0);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        // One credit note per bill — a paid bill can never be returned twice.
        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Order).WithMany().HasForeignKey(e => e.OrderId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<FiscalYear>().WithMany().HasForeignKey(e => e.FiscalYearId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.JournalEntry).WithMany().HasForeignKey(e => e.JournalEntryId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => new { e.CompanyId, e.CreditNoteNumber }).IsUnique();
        b.HasIndex(e => e.OrderId).IsUnique();
        b.HasIndex(e => e.ReturnDate).HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => e.JournalEntryId).HasFilter("[JournalEntryId] IS NOT NULL");
    }
}

public class SalesReturnLineConfiguration : IEntityTypeConfiguration<SalesReturnLine>
{
    public void Configure(EntityTypeBuilder<SalesReturnLine> b)
    {
        b.ToTable("SalesReturnLines", "Sales", t =>
        {
            t.HasCheckConstraint("CK_SalesReturnLines_Quantity", "[Quantity] > 0");
            t.HasTrigger("trg_SalesReturnLines_Immutable");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.ProductName).HasMaxLength(200).IsRequired();
        b.Property(e => e.Quantity).HasPrecision(18, 3);
        b.Property(e => e.UnitPrice).HasPrecision(18, 2);
        b.Property(e => e.LineTotalAmount).HasPrecision(18, 2);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne(e => e.SalesReturn).WithMany(r => r.Lines).HasForeignKey(e => e.SalesReturnId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(e => e.Product).WithMany().HasForeignKey(e => e.ProductId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => e.SalesReturnId).HasFilter("[IsDeleted] = 0");
    }
}

public class CashPayoutConfiguration : IEntityTypeConfiguration<CashPayout>
{
    public void Configure(EntityTypeBuilder<CashPayout> b)
    {
        b.ToTable("CashPayouts", "Sales", t => t.HasCheckConstraint(
            "CK_CashPayouts_Amount", "[Amount] > 0"));
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.PayoutNumber).HasMaxLength(20).IsRequired();
        b.Property(e => e.PayoutDateUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.Amount).HasPrecision(18, 2).IsRequired();
        b.Property(e => e.Reason).HasMaxLength(500).IsRequired();
        b.Property(e => e.ReceivedByName).HasMaxLength(100);
        b.Property(e => e.TerminalName).HasMaxLength(50);
        b.Property(e => e.VoidedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(e => e.Account).WithMany().HasForeignKey(e => e.AccountId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(e => e.CashierUserId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => new { e.CompanyId, e.PayoutNumber }).IsUnique();
        b.HasIndex(e => e.PayoutDate).HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => e.JournalEntryId).HasFilter("[JournalEntryId] IS NOT NULL");
        b.HasIndex(e => e.ReversalEntryId).HasFilter("[ReversalEntryId] IS NOT NULL");
    }
}

public class PosSessionConfiguration : IEntityTypeConfiguration<PosSession>
{
    public void Configure(EntityTypeBuilder<PosSession> b)
    {
        b.ToTable("PosSessions", "Sales", t => t.HasCheckConstraint(
            "CK_PosSessions_Float", "[FloatAmount] >= 0"));
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.TerminalName).HasMaxLength(50).IsRequired();
        b.Property(e => e.FloatAmount).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.OpenedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ClosedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.CashCollected).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.CardCollected).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.OtherCollected).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.RefundCash).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.PayoutTotal).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.ExpectedCash).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.DeclaredCash).HasPrecision(18, 2);
        b.Property(e => e.Variance).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.ClosingNote).HasMaxLength(500);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Branch>().WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(e => e.CashierUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(e => e.OpenedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(e => e.ClosedByUserId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => new { e.CompanyId, e.BranchId, e.TerminalName })
            .IsUnique()
            .HasFilter("[ClosedAtUtc] IS NULL AND [IsDeleted] = 0");
    }
}

public class BusinessDayConfiguration : IEntityTypeConfiguration<BusinessDay>
{
    public void Configure(EntityTypeBuilder<BusinessDay> b)
    {
        b.ToTable("BusinessDays", "Sales");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
        b.Property(e => e.ClosedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.BusinessDate).HasColumnType("date");
        b.Property(e => e.CashCollected).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.CardCollected).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.OtherCollected).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.RefundCash).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.PayoutTotal).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.ExpectedCashTotal).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.DeclaredCashTotal).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.VarianceTotal).HasPrecision(18, 2).HasDefaultValue(0m);
        b.Property(e => e.Notes).HasMaxLength(500);
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.ModifiedAtUtc).HasColumnType("datetime2(3)");
        b.Property(e => e.IsDeleted).HasDefaultValue(false);

        b.HasOne<Company>().WithMany().HasForeignKey(e => e.CompanyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Branch>().WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(e => e.ClosedByUserId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(e => new { e.CompanyId, e.BranchId, e.BusinessDate })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");
    }
}
