using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSalesImmutability : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Three-tier enforcement of "a closed sales bill and every posted
            // credit note are permanent":
            //   1. The API already refuses to edit/delete closed bills.
            //   2. These triggers make that true at the SQL Server level — an
            //      UPDATE/DELETE from anywhere else (SSMS, an ad-hoc script)
            //      against a Paid/Cancelled bill and its lines/payments, or
            //      against any posted SalesReturn, is rolled back with a clear
            //      error. Even dropped rows can't be recreated.
            //   3. A tiny whitelist of append-only links keeps the legitimate
            //      post-close writes working: the auto-posted sales journal
            //      (Orders.JournalEntryId), the return stamp
            //      (Orders.ReturnedAtUtc), the cheque deposit stamp
            //      (OrderPayments.DepositedAtUtc) and the audit timestamps.
            //
            // Open orders (Open / PartiallyPaid / OnHold) stay fully editable —
            // that is the POS workflow itself.
            //
            // To correct genuinely corrupt data you must DISABLE the specific
            // trigger first (e.g. DISABLE TRIGGER ... ON Sales.Orders) — a
            // deliberate, reversible act, with the fix then auditable.

            // Drop any stale copies so this migration can ship on a database
            // that already carries an earlier iteration of the locks.
            migrationBuilder.Sql(
                "IF OBJECT_ID(N'Sales.trg_Orders_BlockChangesOnClosed', N'TR') IS NOT NULL DROP TRIGGER Sales.trg_Orders_BlockChangesOnClosed;" +
                "IF OBJECT_ID(N'Sales.trg_OrderLines_BlockChangesOnClosed', N'TR') IS NOT NULL DROP TRIGGER Sales.trg_OrderLines_BlockChangesOnClosed;" +
                "IF OBJECT_ID(N'Sales.trg_OrderPayments_BlockChangesOnClosed', N'TR') IS NOT NULL DROP TRIGGER Sales.trg_OrderPayments_BlockChangesOnClosed;" +
                "IF OBJECT_ID(N'Sales.trg_SalesReturns_Immutable', N'TR') IS NOT NULL DROP TRIGGER Sales.trg_SalesReturns_Immutable;" +
                "IF OBJECT_ID(N'Sales.trg_SalesReturnLines_Immutable', N'TR') IS NOT NULL DROP TRIGGER Sales.trg_SalesReturnLines_Immutable;");

            // Pre-existing migration-chain drift (NOT introduced here): the
            // OrderPayment.EmployeeId column (the StaffCredit charge link) sits in
            // the EF model and every migration snapshot, and was always added to
            // the live install — but no EF migration ever shipped the column, so
            // a brand-new database built from the chain is missing it and the app
            // breaks on it at runtime. The guard below makes this migration the
            // first to actually create it on a from-scratch database, while
            // staying a no-op on the live install that already carries the column.
            migrationBuilder.Sql(
                "IF COL_LENGTH(N'Sales.OrderPayments', N'EmployeeId') IS NULL " +
                "ALTER TABLE [Sales].[OrderPayments] ADD [EmployeeId] uniqueidentifier NULL;");

            // A third instance of the same drift: Core.Companies.HasBranches (the
            // multi-branch switch) sits in the EF model and every snapshot, and
            // was hand-added to the live install — but no EF migration ever
            // shipped it. Guarded add; no-op on the live install.
            migrationBuilder.Sql(
                "IF COL_LENGTH(N'Core.Companies', N'HasBranches') IS NULL " +
                "ALTER TABLE [Core].[Companies] ADD [HasBranches] bit NOT NULL DEFAULT 0;");

            // Same pre-existing drift, second half: the entire SalesReturns /
            // SalesReturnLines tables (the posted-credit-note feature) were never
            // created by any EF migration either — they only exist on the live
            // install, where a hand-run script added them. The guards below build
            // the exact schema the EF model expects on a from-scratch database
            // (a no-op on the live install that already carries the tables), and
            // the constraint/index names follow EF's own convention so a future
            // `dotnet ef migrations add` never treats them as new.
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'Sales.SalesReturns', N'U') IS NULL
BEGIN
    CREATE TABLE [Sales].[SalesReturns] (
        [Id] [uniqueidentifier] NOT NULL DEFAULT NEWSEQUENTIALID(),
        [CompanyId] [uniqueidentifier] NOT NULL,
        [BranchId] [uniqueidentifier] NOT NULL,
        [CreditNoteNumber] [nvarchar](30) NOT NULL,
        [OrderId] [uniqueidentifier] NOT NULL,
        [ReturnDate] [date] NOT NULL,
        [ReturnDateBs] [nvarchar](max) NULL,
        [Reason] [nvarchar](500) NOT NULL,
        [BillType] [nvarchar](10) NOT NULL,
        [OriginalBillNo] [nvarchar](30) NOT NULL,
        [CustomerName] [nvarchar](100) NULL,
        [TerminalName] [nvarchar](50) NULL,
        [SubTotalAmount] [decimal](18,2) NOT NULL DEFAULT 0,
        [DiscountAmount] [decimal](18,2) NOT NULL DEFAULT 0,
        [VatAmount] [decimal](18,2) NOT NULL DEFAULT 0,
        [RoundOffAmount] [decimal](18,2) NOT NULL DEFAULT 0,
        [GrandTotalAmount] [decimal](18,2) NOT NULL DEFAULT 0,
        [FiscalYearId] [uniqueidentifier] NULL,
        [JournalEntryId] [uniqueidentifier] NULL,
        [ReturnedAtUtc] [datetime2](3) NOT NULL DEFAULT SYSUTCDATETIME(),
        [CreatedAtUtc] [datetime2](3) NOT NULL DEFAULT SYSUTCDATETIME(),
        [CreatedByUserId] [uniqueidentifier] NULL,
        [ModifiedAtUtc] [datetime2](3) NULL,
        [ModifiedByUserId] [uniqueidentifier] NULL,
        [IsDeleted] [bit] NOT NULL DEFAULT 0,
        CONSTRAINT [PK_SalesReturns] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_SalesReturns_Companies_CompanyId] FOREIGN KEY ([CompanyId]) REFERENCES [Core].[Companies] ([Id]),
        CONSTRAINT [FK_SalesReturns_Orders_OrderId] FOREIGN KEY ([OrderId]) REFERENCES [Sales].[Orders] ([Id]),
        CONSTRAINT [FK_SalesReturns_FiscalYears_FiscalYearId] FOREIGN KEY ([FiscalYearId]) REFERENCES [Core].[FiscalYears] ([Id]),
        CONSTRAINT [FK_SalesReturns_JournalEntries_JournalEntryId] FOREIGN KEY ([JournalEntryId]) REFERENCES [Accounting].[JournalEntries] ([Id])
    );
    CREATE UNIQUE INDEX [IX_SalesReturns_CompanyId_CreditNoteNumber] ON [Sales].[SalesReturns] ([CompanyId], [CreditNoteNumber]);
    CREATE UNIQUE INDEX [IX_SalesReturns_OrderId] ON [Sales].[SalesReturns] ([OrderId]);
    CREATE INDEX [IX_SalesReturns_FiscalYearId] ON [Sales].[SalesReturns] ([FiscalYearId]);
    CREATE INDEX [IX_SalesReturns_ReturnDate] ON [Sales].[SalesReturns] ([ReturnDate]) WHERE [IsDeleted] = 0;
    CREATE INDEX [IX_SalesReturns_JournalEntryId] ON [Sales].[SalesReturns] ([JournalEntryId]) WHERE [JournalEntryId] IS NOT NULL;
END;

IF OBJECT_ID(N'Sales.SalesReturnLines', N'U') IS NULL
BEGIN
    CREATE TABLE [Sales].[SalesReturnLines] (
        [Id] [uniqueidentifier] NOT NULL DEFAULT NEWSEQUENTIALID(),
        [SalesReturnId] [uniqueidentifier] NOT NULL,
        [ProductId] [uniqueidentifier] NOT NULL,
        [ProductName] [nvarchar](200) NOT NULL,
        [Quantity] [decimal](18,3) NOT NULL,
        [UnitPrice] [decimal](18,2) NOT NULL,
        [LineTotalAmount] [decimal](18,2) NOT NULL,
        [CreatedAtUtc] [datetime2](3) NOT NULL DEFAULT SYSUTCDATETIME(),
        [CreatedByUserId] [uniqueidentifier] NULL,
        [ModifiedAtUtc] [datetime2](3) NULL,
        [ModifiedByUserId] [uniqueidentifier] NULL,
        [IsDeleted] [bit] NOT NULL DEFAULT 0,
        CONSTRAINT [PK_SalesReturnLines] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_SalesReturnLines_Quantity] CHECK ([Quantity] > 0),
        CONSTRAINT [FK_SalesReturnLines_SalesReturns_SalesReturnId] FOREIGN KEY ([SalesReturnId]) REFERENCES [Sales].[SalesReturns] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_SalesReturnLines_Products_ProductId] FOREIGN KEY ([ProductId]) REFERENCES [Masters].[Products] ([Id])
    );
    CREATE INDEX [IX_SalesReturnLines_ProductId] ON [Sales].[SalesReturnLines] ([ProductId]);
    CREATE INDEX [IX_SalesReturnLines_SalesReturnId] ON [Sales].[SalesReturnLines] ([SalesReturnId]) WHERE [IsDeleted] = 0;
END;");

            // A closed (Paid/Cancelled) bill may only ever acquire its audit
            // stamps and the two append-only links; every other column is
            // history that cannot be rewritten, and the row cannot be deleted.
            migrationBuilder.Sql(@"
CREATE TRIGGER Sales.trg_Orders_BlockChangesOnClosed
ON Sales.Orders
AFTER UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;

    IF EXISTS (SELECT 1 FROM INSERTED)
    BEGIN
        -- UPDATE event: reject any change to a row that was already closed,
        -- unless the only changed columns are the approved append-only set
        -- (JournalEntryId, ReturnedAtUtc) and the audit stamps (ModifiedAtUtc,
        -- ModifiedByUserId). The close/cancel transition itself (Open or
        -- PartiallyPaid or OnHold -> Paid/Cancelled) is NOT caught here -
        -- DELETED.Status is not Paid/Cancelled for those rows - so closing,
        -- cancelling, holding, resuming, merging and splitting all keep
        -- working.
        IF EXISTS (
            SELECT 1
            FROM DELETED d
            INNER JOIN INSERTED i ON i.Id = d.Id
            WHERE d.Status IN (N'Paid', N'Cancelled')
              AND (
                    d.CompanyId <> i.CompanyId
                 OR d.BranchId <> i.BranchId
                 OR d.OrderNumber <> i.OrderNumber
                 OR d.OrderType <> i.OrderType
                 OR ISNULL(d.TableId, '00000000-0000-0000-0000-000000000000') <> ISNULL(i.TableId, '00000000-0000-0000-0000-000000000000')
                 OR ISNULL(d.GuestCount, -1) <> ISNULL(i.GuestCount, -1)
                 OR ISNULL(d.CustomerId, '00000000-0000-0000-0000-000000000000') <> ISNULL(i.CustomerId, '00000000-0000-0000-0000-000000000000')
                 OR d.CashierUserId <> i.CashierUserId
                 OR d.Status <> i.Status
                 OR d.SubTotalAmount <> i.SubTotalAmount
                 OR d.DiscountAmount <> i.DiscountAmount
                 OR d.VatAmount <> i.VatAmount
                 OR d.RoundOffAmount <> i.RoundOffAmount
                 OR d.GrandTotalAmount <> i.GrandTotalAmount
                 OR ISNULL(d.Note, N'') <> ISNULL(i.Note, N'')
                 OR ISNULL(d.CancelReason, N'') <> ISNULL(i.CancelReason, N'')
                 OR ISNULL(d.BillType, N'') <> ISNULL(i.BillType, N'')
                 OR ISNULL(d.BillNo, N'') <> ISNULL(i.BillNo, N'')
                 OR ISNULL(d.TerminalName, N'') <> ISNULL(i.TerminalName, N'')
                 OR ISNULL(d.FiscalYearId, '00000000-0000-0000-0000-000000000000') <> ISNULL(i.FiscalYearId, '00000000-0000-0000-0000-000000000000')
                 OR ISNULL(d.OrderDateBs, N'') <> ISNULL(i.OrderDateBs, N'')
                 OR d.OpenedAtUtc <> i.OpenedAtUtc
                 OR ISNULL(d.ClosedAtUtc, '1900-01-01') <> ISNULL(i.ClosedAtUtc, '1900-01-01')
                 OR ISNULL(d.CreatedAtUtc, '1900-01-01') <> ISNULL(i.CreatedAtUtc, '1900-01-01')
                 OR ISNULL(d.CreatedByUserId, '00000000-0000-0000-0000-000000000000') <> ISNULL(i.CreatedByUserId, '00000000-0000-0000-0000-000000000000')
                 OR d.IsDeleted <> i.IsDeleted
              )
        )
        BEGIN
            RAISERROR(N'This sales bill is closed (Paid/Cancelled) and cannot be modified. Closed bills are permanent — disable Sales.trg_Orders_BlockChangesOnClosed only with approval.', 16, 1);
            ROLLBACK TRANSACTION;
            RETURN;
        END
    END
    ELSE
    BEGIN
        -- DELETE event
        IF EXISTS (SELECT 1 FROM DELETED d WHERE d.Status IN (N'Paid', N'Cancelled'))
        BEGIN
            RAISERROR(N'This sales bill is closed (Paid/Cancelled) and cannot be deleted. Closed bills are permanent — disable Sales.trg_Orders_BlockChangesOnClosed only with approval.', 16, 1);
            ROLLBACK TRANSACTION;
            RETURN;
        END
    END
END");

            // A line item of a closed bill can never be edited or removed.
            migrationBuilder.Sql(@"
CREATE TRIGGER Sales.trg_OrderLines_BlockChangesOnClosed
ON Sales.OrderLines
AFTER UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;

    IF EXISTS (
        SELECT 1
        FROM DELETED d
        INNER JOIN Sales.Orders o ON o.Id = d.OrderId
        WHERE o.Status IN (N'Paid', N'Cancelled')
    )
    BEGIN
        RAISERROR(N'This bill line belongs to a closed (Paid/Cancelled) bill and cannot be modified or deleted. Closed bills are permanent — disable Sales.trg_OrderLines_BlockChangesOnClosed only with approval.', 16, 1);
        ROLLBACK TRANSACTION;
        RETURN;
    END
END");

            // A recorded payment of a closed bill is final except for the
            // append-only cheque-deposit stamp and the audit timestamps.
            migrationBuilder.Sql(@"
CREATE TRIGGER Sales.trg_OrderPayments_BlockChangesOnClosed
ON Sales.OrderPayments
AFTER UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;

    IF EXISTS (SELECT 1 FROM INSERTED)
    BEGIN
        -- UPDATE event: a cheque on a closed bill may be marked deposited
        -- (DepositedAtUtc NULL -> value, with the audit stamps); the amount,
        -- mode, drawer, order link and every other column are permanent.
        IF EXISTS (
            SELECT 1
            FROM DELETED d
            INNER JOIN INSERTED i ON i.Id = d.Id
            INNER JOIN Sales.Orders o ON o.Id = d.OrderId
            WHERE o.Status IN (N'Paid', N'Cancelled')
              AND (
                    d.OrderId <> i.OrderId
                 OR d.Amount <> i.Amount
                 OR d.PaymentMode <> i.PaymentMode
                 OR ISNULL(d.PaidByLabel, N'') <> ISNULL(i.PaidByLabel, N'')
                 OR d.CashierUserId <> i.CashierUserId
                 OR d.PaidAtUtc <> i.PaidAtUtc
                 OR ISNULL(d.ChequeBankName, N'') <> ISNULL(i.ChequeBankName, N'')
                 OR ISNULL(d.ChequeNumber, N'') <> ISNULL(i.ChequeNumber, N'')
                 OR ISNULL(d.ChequeDate, '1900-01-01') <> ISNULL(i.ChequeDate, '1900-01-01')
                 OR ISNULL(d.EmployeeId, '00000000-0000-0000-0000-000000000000') <> ISNULL(i.EmployeeId, '00000000-0000-0000-0000-000000000000')
                 OR ISNULL(d.CreatedAtUtc, '1900-01-01') <> ISNULL(i.CreatedAtUtc, '1900-01-01')
                 OR ISNULL(d.CreatedByUserId, '00000000-0000-0000-0000-000000000000') <> ISNULL(i.CreatedByUserId, '00000000-0000-0000-0000-000000000000')
                 OR d.IsDeleted <> i.IsDeleted
              )
        )
        BEGIN
            RAISERROR(N'This payment belongs to a closed (Paid/Cancelled) bill and cannot be modified or deleted. Closed bills are permanent — disable Sales.trg_OrderPayments_BlockChangesOnClosed only with approval.', 16, 1);
            ROLLBACK TRANSACTION;
            RETURN;
        END
    END
    ELSE
    BEGIN
        -- DELETE event
        IF EXISTS (
            SELECT 1
            FROM DELETED d
            INNER JOIN Sales.Orders o ON o.Id = d.OrderId
            WHERE o.Status IN (N'Paid', N'Cancelled')
        )
        BEGIN
            RAISERROR(N'This payment belongs to a closed (Paid/Cancelled) bill and cannot be deleted. Closed bills are permanent — disable Sales.trg_OrderPayments_BlockChangesOnClosed only with approval.', 16, 1);
            ROLLBACK TRANSACTION;
            RETURN;
        END
    END
END");

            // A posted credit note is final the moment it is created. The only
            // writes that ever apply after that are the app's own append-only
            // link to the auto-posted reversal journal (JournalEntryId) and the
            // audit stamps — every other column is history, and the row can
            // never be deleted.
            migrationBuilder.Sql(@"
CREATE TRIGGER Sales.trg_SalesReturns_Immutable
ON Sales.SalesReturns
AFTER UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;

    IF EXISTS (SELECT 1 FROM INSERTED)
    BEGIN
        -- UPDATE event: reject anything outside the append-only set
        -- (JournalEntryId) and the audit stamps (ModifiedAtUtc,
        -- ModifiedByUserId).
        IF EXISTS (
            SELECT 1
            FROM DELETED d
            INNER JOIN INSERTED i ON i.Id = d.Id
            WHERE (
                    d.CompanyId <> i.CompanyId
                 OR d.BranchId <> i.BranchId
                 OR d.OrderId <> i.OrderId
                 OR d.CreditNoteNumber <> i.CreditNoteNumber
                 OR d.ReturnDate <> i.ReturnDate
                 OR ISNULL(d.ReturnDateBs, N'') <> ISNULL(i.ReturnDateBs, N'')
                 OR d.Reason <> i.Reason
                 OR d.BillType <> i.BillType
                 OR d.OriginalBillNo <> i.OriginalBillNo
                 OR ISNULL(d.CustomerName, N'') <> ISNULL(i.CustomerName, N'')
                 OR ISNULL(d.TerminalName, N'') <> ISNULL(i.TerminalName, N'')
                 OR d.SubTotalAmount <> i.SubTotalAmount
                 OR d.DiscountAmount <> i.DiscountAmount
                 OR d.VatAmount <> i.VatAmount
                 OR d.RoundOffAmount <> i.RoundOffAmount
                 OR d.GrandTotalAmount <> i.GrandTotalAmount
                 OR ISNULL(d.FiscalYearId, '00000000-0000-0000-0000-000000000000') <> ISNULL(i.FiscalYearId, '00000000-0000-0000-0000-000000000000')
                 OR d.ReturnedAtUtc <> i.ReturnedAtUtc
                 OR ISNULL(d.CreatedAtUtc, '1900-01-01') <> ISNULL(i.CreatedAtUtc, '1900-01-01')
                 OR ISNULL(d.CreatedByUserId, '00000000-0000-0000-0000-000000000000') <> ISNULL(i.CreatedByUserId, '00000000-0000-0000-0000-000000000000')
                 OR d.IsDeleted <> i.IsDeleted
              )
        )
        BEGIN
            RAISERROR(N'A posted credit note (sales return) can never be modified or deleted. Disable Sales.trg_SalesReturns_Immutable only with approval.', 16, 1);
            ROLLBACK TRANSACTION;
            RETURN;
        END
    END
    ELSE
    BEGIN
        -- DELETE event
        RAISERROR(N'A posted credit note (sales return) can never be modified or deleted. Disable Sales.trg_SalesReturns_Immutable only with approval.', 16, 1);
        ROLLBACK TRANSACTION;
        RETURN;
    END
END");

            migrationBuilder.Sql(@"
CREATE TRIGGER Sales.trg_SalesReturnLines_Immutable
ON Sales.SalesReturnLines
AFTER UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    RAISERROR(N'A posted credit note line (sales return line) can never be modified or deleted. Disable Sales.trg_SalesReturnLines_Immutable only with approval.', 16, 1);
    ROLLBACK TRANSACTION;
    RETURN;
END");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "DROP TRIGGER IF EXISTS Sales.trg_Orders_BlockChangesOnClosed;" +
                "DROP TRIGGER IF EXISTS Sales.trg_OrderLines_BlockChangesOnClosed;" +
                "DROP TRIGGER IF EXISTS Sales.trg_OrderPayments_BlockChangesOnClosed;" +
                "DROP TRIGGER IF EXISTS Sales.trg_SalesReturns_Immutable;" +
                "DROP TRIGGER IF EXISTS Sales.trg_SalesReturnLines_Immutable;");
        }
    }
}