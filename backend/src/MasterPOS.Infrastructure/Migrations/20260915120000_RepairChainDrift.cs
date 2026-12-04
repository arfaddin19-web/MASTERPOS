using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MasterPOS.Infrastructure.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(MasterPosDbContext))]
    [Migration("20260915120000_RepairChainDrift")]
    public partial class RepairChainDrift : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Pre-existing migration-chain drift, cleaned up in one shot: for a
            // long stretch, feature migrations were hand-applied to the live
            // install and never declared in EF migrations, so the chain builds a
            // database that is missing twelve whole tables (reconciliation
            // records, business days, cash payouts, POS sessions, and the core
            // workforce tables) plus a number of columns on tables that DO exist
            // (Companies.HasBranches, Orders.JournalEntryId/ReturnedAtUtc, the
            // PaymentModes QR/ChartOfAccount fields, the PartyPayment voucher
            // fields and the payroll review/paid/attendance columns). The app
            // itself never noticed because every install it has ever run on was
            // the live database that already carried them.
            //
            // Every statement below is guarded (OBJECT_ID / COL_LENGTH), so on
            // the live install — which has all of this already — this migration
            // is a no-op, and on a from-scratch chain build it produces the same
            // schema the EF model expects. Column sets, defaults, primary keys
            // and unique indexes were copied verbatim from the live database.
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'Accounting.ReconciliationRecords', N'U') IS NULL
BEGIN
    CREATE TABLE [Accounting].[ReconciliationRecords] (
        [Id] uniqueidentifier NOT NULL DEFAULT ((newsequentialid())),
        [Kind] nvarchar(10) NOT NULL,
        [AsOfDate] date NOT NULL,
        [RefId] uniqueidentifier NULL,
        [RefName] nvarchar(120) NULL,
        [BookBalance] decimal(18,2) NOT NULL,
        [DepositsInTransit] decimal(18,2) NOT NULL,
        [OutstandingIssued] decimal(18,2) NOT NULL,
        [ClosingBalance] decimal(18,2) NOT NULL,
        [Adjustments] decimal(18,2) NOT NULL,
        [EnteredBalance] decimal(18,2) NOT NULL,
        [IsReconciled] bit NOT NULL,
        [CreatedAtUtc] datetime2(3) NOT NULL DEFAULT ((sysutcdatetime())),
        [CreatedByUserId] uniqueidentifier NULL,
        [ModifiedAtUtc] datetime2(3) NULL,
        [ModifiedByUserId] uniqueidentifier NULL,
        [IsDeleted] bit NOT NULL DEFAULT ((CONVERT([bit],(0)))),
        [CompanyId] uniqueidentifier NOT NULL,CONSTRAINT [PK_ReconciliationRecords] PRIMARY KEY ([Id])
    );
END;
 
IF OBJECT_ID(N'Sales.BusinessDays', N'U') IS NULL
BEGIN
    CREATE TABLE [Sales].[BusinessDays] (
        [Id] uniqueidentifier NOT NULL DEFAULT ((newsequentialid())),
        [BranchId] uniqueidentifier NOT NULL,
        [BusinessDate] date NOT NULL,
        [ClosedAtUtc] datetime2(3) NOT NULL DEFAULT ((sysutcdatetime())),
        [ClosedByUserId] uniqueidentifier NULL,
        [CashCollected] decimal(18,2) NOT NULL DEFAULT (((0.0))),
        [CardCollected] decimal(18,2) NOT NULL DEFAULT (((0.0))),
        [OtherCollected] decimal(18,2) NOT NULL DEFAULT (((0.0))),
        [RefundCash] decimal(18,2) NOT NULL DEFAULT (((0.0))),
        [PayoutTotal] decimal(18,2) NOT NULL DEFAULT (((0.0))),
        [ExpectedCashTotal] decimal(18,2) NOT NULL DEFAULT (((0.0))),
        [DeclaredCashTotal] decimal(18,2) NOT NULL DEFAULT (((0.0))),
        [VarianceTotal] decimal(18,2) NOT NULL DEFAULT (((0.0))),
        [Notes] nvarchar(500) NULL,
        [CreatedAtUtc] datetime2(3) NOT NULL DEFAULT ((sysutcdatetime())),
        [CreatedByUserId] uniqueidentifier NULL,
        [ModifiedAtUtc] datetime2(3) NULL,
        [ModifiedByUserId] uniqueidentifier NULL,
        [IsDeleted] bit NOT NULL DEFAULT ((CONVERT([bit],(0)))),
        [CompanyId] uniqueidentifier NOT NULL,CONSTRAINT [PK_BusinessDays] PRIMARY KEY ([Id])
    );
    CREATE UNIQUE INDEX [IX_BusinessDays_CompanyId_BranchId_BusinessDate] ON [Sales].[BusinessDays] ([CompanyId], [BranchId], [BusinessDate]) WHERE ([IsDeleted]=(0));
END;
 
IF OBJECT_ID(N'Sales.CashPayouts', N'U') IS NULL
BEGIN
    CREATE TABLE [Sales].[CashPayouts] (
        [Id] uniqueidentifier NOT NULL DEFAULT ((newsequentialid())),
        [BranchId] uniqueidentifier NOT NULL,
        [PayoutNumber] nvarchar(20) NOT NULL,
        [PayoutDate] date NOT NULL,
        [PayoutDateUtc] datetime2(3) NOT NULL DEFAULT ((sysutcdatetime())),
        [Amount] decimal(18,2) NOT NULL,
        [Reason] nvarchar(500) NOT NULL,
        [ReceivedByName] nvarchar(100) NULL,
        [CashierUserId] uniqueidentifier NULL,
        [TerminalName] nvarchar(50) NULL,
        [AccountId] uniqueidentifier NOT NULL,
        [JournalEntryId] uniqueidentifier NULL,
        [ReversalEntryId] uniqueidentifier NULL,
        [VoidedAtUtc] datetime2(3) NULL,
        [CreatedAtUtc] datetime2(3) NOT NULL DEFAULT ((sysutcdatetime())),
        [CreatedByUserId] uniqueidentifier NULL,
        [ModifiedAtUtc] datetime2(3) NULL,
        [ModifiedByUserId] uniqueidentifier NULL,
        [IsDeleted] bit NOT NULL DEFAULT ((CONVERT([bit],(0)))),
        [CompanyId] uniqueidentifier NOT NULL,CONSTRAINT [PK_CashPayouts] PRIMARY KEY ([Id])
    );
    CREATE UNIQUE INDEX [IX_CashPayouts_CompanyId_PayoutNumber] ON [Sales].[CashPayouts] ([CompanyId], [PayoutNumber]);
END;
 
IF OBJECT_ID(N'Sales.PosSessions', N'U') IS NULL
BEGIN
    CREATE TABLE [Sales].[PosSessions] (
        [Id] uniqueidentifier NOT NULL DEFAULT ((newsequentialid())),
        [BranchId] uniqueidentifier NOT NULL,
        [TerminalName] nvarchar(50) NOT NULL,
        [CashierUserId] uniqueidentifier NULL,
        [OpenedByUserId] uniqueidentifier NULL,
        [FloatAmount] decimal(18,2) NOT NULL DEFAULT (((0.0))),
        [OpenedAtUtc] datetime2(3) NOT NULL DEFAULT ((sysutcdatetime())),
        [ClosedAtUtc] datetime2(3) NULL,
        [ClosedByUserId] uniqueidentifier NULL,
        [CashCollected] decimal(18,2) NOT NULL DEFAULT (((0.0))),
        [CardCollected] decimal(18,2) NOT NULL DEFAULT (((0.0))),
        [OtherCollected] decimal(18,2) NOT NULL DEFAULT (((0.0))),
        [RefundCash] decimal(18,2) NOT NULL DEFAULT (((0.0))),
        [PayoutTotal] decimal(18,2) NOT NULL DEFAULT (((0.0))),
        [ExpectedCash] decimal(18,2) NOT NULL DEFAULT (((0.0))),
        [DeclaredCash] decimal(18,2) NULL,
        [Variance] decimal(18,2) NOT NULL DEFAULT (((0.0))),
        [ClosingNote] nvarchar(500) NULL,
        [CreatedAtUtc] datetime2(3) NOT NULL DEFAULT ((sysutcdatetime())),
        [CreatedByUserId] uniqueidentifier NULL,
        [ModifiedAtUtc] datetime2(3) NULL,
        [ModifiedByUserId] uniqueidentifier NULL,
        [IsDeleted] bit NOT NULL DEFAULT ((CONVERT([bit],(0)))),
        [CompanyId] uniqueidentifier NOT NULL,CONSTRAINT [PK_PosSessions] PRIMARY KEY ([Id])
    );
    CREATE UNIQUE INDEX [IX_PosSessions_CompanyId_BranchId_TerminalName] ON [Sales].[PosSessions] ([CompanyId], [BranchId], [TerminalName]) WHERE ([ClosedAtUtc] IS NULL AND [IsDeleted]=(0));
END;
 
IF OBJECT_ID(N'Workforce.AttendanceFinalizations', N'U') IS NULL
BEGIN
    CREATE TABLE [Workforce].[AttendanceFinalizations] (
        [Id] uniqueidentifier NOT NULL DEFAULT ((newsequentialid())),
        [EmployeeId] uniqueidentifier NOT NULL,
        [PeriodMonth] tinyint NOT NULL,
        [PeriodYear] smallint NOT NULL,
        [Status] nvarchar(20) NOT NULL DEFAULT ((N'Finalized')),
        [FinalizedByUserId] uniqueidentifier NULL,
        [FinalizedAtUtc] datetime2(3) NOT NULL,
        [ReopenedByUserId] uniqueidentifier NULL,
        [ReopenedAtUtc] datetime2(3) NULL,
        [ReopenReason] nvarchar(300) NULL,
        [CreatedAtUtc] datetime2(3) NOT NULL DEFAULT ((sysutcdatetime())),
        [CreatedByUserId] uniqueidentifier NULL,
        [ModifiedAtUtc] datetime2(3) NULL,
        [ModifiedByUserId] uniqueidentifier NULL,
        [IsDeleted] bit NOT NULL DEFAULT ((CONVERT([bit],(0)))),
        [CompanyId] uniqueidentifier NOT NULL,CONSTRAINT [PK_AttendanceFinalizations] PRIMARY KEY ([Id])
    );
    CREATE UNIQUE INDEX [IX_AttendanceFinalizations_EmployeeId_PeriodMonth_PeriodYear] ON [Workforce].[AttendanceFinalizations] ([EmployeeId], [PeriodMonth], [PeriodYear]);
END;
 
IF OBJECT_ID(N'Workforce.EmployeeContracts', N'U') IS NULL
BEGIN
    CREATE TABLE [Workforce].[EmployeeContracts] (
        [Id] uniqueidentifier NOT NULL DEFAULT ((newsequentialid())),
        [EmployeeId] uniqueidentifier NOT NULL,
        [ContractType] nvarchar(20) NOT NULL,
        [Designation] nvarchar(100) NULL,
        [StartDate] date NOT NULL,
        [EndDate] date NULL,
        [ResignationDate] date NULL,
        [Notes] nvarchar(500) NULL,
        [CreatedAtUtc] datetime2(3) NOT NULL DEFAULT ((sysutcdatetime())),
        [CreatedByUserId] uniqueidentifier NULL,
        [ModifiedAtUtc] datetime2(3) NULL,
        [ModifiedByUserId] uniqueidentifier NULL,
        [IsDeleted] bit NOT NULL DEFAULT ((CONVERT([bit],(0)))),
        [CompanyId] uniqueidentifier NOT NULL,CONSTRAINT [PK_EmployeeContracts] PRIMARY KEY ([Id])
    );
END;
 
IF OBJECT_ID(N'Workforce.EmployeeDepartments', N'U') IS NULL
BEGIN
    CREATE TABLE [Workforce].[EmployeeDepartments] (
        [Id] uniqueidentifier NOT NULL DEFAULT ((newsequentialid())),
        [Name] nvarchar(100) NOT NULL,
        [IsActive] bit NOT NULL DEFAULT ((CONVERT([bit],(1)))),
        [CreatedAtUtc] datetime2(3) NOT NULL DEFAULT ((sysutcdatetime())),
        [CreatedByUserId] uniqueidentifier NULL,
        [ModifiedAtUtc] datetime2(3) NULL,
        [ModifiedByUserId] uniqueidentifier NULL,
        [IsDeleted] bit NOT NULL DEFAULT ((CONVERT([bit],(0)))),
        [CompanyId] uniqueidentifier NOT NULL,CONSTRAINT [PK_EmployeeDepartments] PRIMARY KEY ([Id])
    );
    CREATE UNIQUE INDEX [IX_EmployeeDepartments_CompanyId_Name] ON [Workforce].[EmployeeDepartments] ([CompanyId], [Name]);
END;
 
IF OBJECT_ID(N'Workforce.EmployeeSalaryStructure', N'U') IS NULL
BEGIN
    CREATE TABLE [Workforce].[EmployeeSalaryStructure] (
        [Id] uniqueidentifier NOT NULL DEFAULT ((newsequentialid())),
        [EmployeeId] uniqueidentifier NOT NULL,
        [SalaryComponentId] uniqueidentifier NOT NULL,
        [Value] decimal(18,2) NOT NULL,
        [CreatedAtUtc] datetime2(3) NOT NULL DEFAULT ((sysutcdatetime())),
        [CreatedByUserId] uniqueidentifier NULL,
        [ModifiedAtUtc] datetime2(3) NULL,
        [ModifiedByUserId] uniqueidentifier NULL,
        [IsDeleted] bit NOT NULL DEFAULT ((CONVERT([bit],(0)))),
        [CompanyId] uniqueidentifier NOT NULL,CONSTRAINT [PK_EmployeeSalaryStructure] PRIMARY KEY ([Id])
    );
    CREATE UNIQUE INDEX [IX_EmployeeSalaryStructure_EmployeeId_SalaryComponentId] ON [Workforce].[EmployeeSalaryStructure] ([EmployeeId], [SalaryComponentId]);
END;
 
IF OBJECT_ID(N'Workforce.Rosters', N'U') IS NULL
BEGIN
    CREATE TABLE [Workforce].[Rosters] (
        [Id] uniqueidentifier NOT NULL DEFAULT ((newsequentialid())),
        [EmployeeId] uniqueidentifier NOT NULL,
        [ShiftId] uniqueidentifier NOT NULL,
        [RosterDate] date NOT NULL,
        [CreatedAtUtc] datetime2(3) NOT NULL DEFAULT ((sysutcdatetime())),
        [CreatedByUserId] uniqueidentifier NULL,
        [ModifiedAtUtc] datetime2(3) NULL,
        [ModifiedByUserId] uniqueidentifier NULL,
        [IsDeleted] bit NOT NULL DEFAULT ((CONVERT([bit],(0)))),
        [CompanyId] uniqueidentifier NOT NULL,CONSTRAINT [PK_Rosters] PRIMARY KEY ([Id])
    );
    CREATE UNIQUE INDEX [IX_Rosters_EmployeeId_RosterDate] ON [Workforce].[Rosters] ([EmployeeId], [RosterDate]);
END;
 
IF OBJECT_ID(N'Workforce.SalaryComponents', N'U') IS NULL
BEGIN
    CREATE TABLE [Workforce].[SalaryComponents] (
        [Id] uniqueidentifier NOT NULL DEFAULT ((newsequentialid())),
        [Name] nvarchar(80) NOT NULL,
        [ComponentType] nvarchar(20) NOT NULL,
        [IsPercent] bit NOT NULL,
        [Value] decimal(18,2) NOT NULL,
        [IsActive] bit NOT NULL DEFAULT ((CONVERT([bit],(1)))),
        [CreatedAtUtc] datetime2(3) NOT NULL DEFAULT ((sysutcdatetime())),
        [CreatedByUserId] uniqueidentifier NULL,
        [ModifiedAtUtc] datetime2(3) NULL,
        [ModifiedByUserId] uniqueidentifier NULL,
        [IsDeleted] bit NOT NULL DEFAULT ((CONVERT([bit],(0)))),
        [CompanyId] uniqueidentifier NOT NULL,CONSTRAINT [PK_SalaryComponents] PRIMARY KEY ([Id])
    );
    CREATE UNIQUE INDEX [IX_SalaryComponents_CompanyId_Name] ON [Workforce].[SalaryComponents] ([CompanyId], [Name]);
END;
 
IF OBJECT_ID(N'Workforce.ShiftDefinitions', N'U') IS NULL
BEGIN
    CREATE TABLE [Workforce].[ShiftDefinitions] (
        [Id] uniqueidentifier NOT NULL DEFAULT ((newsequentialid())),
        [Name] nvarchar(60) NOT NULL,
        [StartTime] time(0) NOT NULL,
        [EndTime] time(0) NOT NULL,
        [IsActive] bit NOT NULL DEFAULT ((CONVERT([bit],(1)))),
        [CreatedAtUtc] datetime2(3) NOT NULL DEFAULT ((sysutcdatetime())),
        [CreatedByUserId] uniqueidentifier NULL,
        [ModifiedAtUtc] datetime2(3) NULL,
        [ModifiedByUserId] uniqueidentifier NULL,
        [IsDeleted] bit NOT NULL DEFAULT ((CONVERT([bit],(0)))),
        [CompanyId] uniqueidentifier NOT NULL,CONSTRAINT [PK_ShiftDefinitions] PRIMARY KEY ([Id])
    );
    CREATE UNIQUE INDEX [IX_ShiftDefinitions_CompanyId_Name] ON [Workforce].[ShiftDefinitions] ([CompanyId], [Name]);
END;
 
IF OBJECT_ID(N'Workforce.ShiftSegments', N'U') IS NULL
BEGIN
    CREATE TABLE [Workforce].[ShiftSegments] (
        [Id] uniqueidentifier NOT NULL DEFAULT ((newsequentialid())),
        [ShiftId] uniqueidentifier NOT NULL,
        [Sequence] int NOT NULL DEFAULT (((1))),
        [StartTime] time(0) NOT NULL,
        [EndTime] time(0) NOT NULL,CONSTRAINT [PK_ShiftSegments] PRIMARY KEY ([Id])
    );
    CREATE UNIQUE INDEX [IX_ShiftSegments_ShiftId_Sequence] ON [Workforce].[ShiftSegments] ([ShiftId], [Sequence]);
END;
 
IF COL_LENGTH(N'Accounting.PartyPayments', N'ClearedAtUtc') IS NULL
    ALTER TABLE [Accounting].[PartyPayments] ADD [ClearedAtUtc] datetime2(3) NULL;
 
IF COL_LENGTH(N'Accounting.PartyPayments', N'VoucherNumber') IS NULL
    ALTER TABLE [Accounting].[PartyPayments] ADD [VoucherNumber] nvarchar(20) NOT NULL;
 
IF COL_LENGTH(N'Core.Companies', N'HasBranches') IS NULL
    ALTER TABLE [Core].[Companies] ADD [HasBranches] bit NOT NULL CONSTRAINT [DF_Companies_HasBranches] DEFAULT ((CONVERT([bit],(1))));
 
IF COL_LENGTH(N'Sales.Orders', N'JournalEntryId') IS NULL
    ALTER TABLE [Sales].[Orders] ADD [JournalEntryId] uniqueidentifier NULL;
 
IF COL_LENGTH(N'Sales.Orders', N'ReturnedAtUtc') IS NULL
    ALTER TABLE [Sales].[Orders] ADD [ReturnedAtUtc] datetime2(7) NULL;
 
IF COL_LENGTH(N'Utility.PaymentModes', N'ChartOfAccountId') IS NULL
    ALTER TABLE [Utility].[PaymentModes] ADD [ChartOfAccountId] uniqueidentifier NULL;
 
IF COL_LENGTH(N'Utility.PaymentModes', N'IsCustom') IS NULL
    ALTER TABLE [Utility].[PaymentModes] ADD [IsCustom] bit NOT NULL CONSTRAINT [DF_PaymentModes_IsCustom] DEFAULT ((CONVERT([bit],(0))));
 
IF COL_LENGTH(N'Utility.PaymentModes', N'IsDynamicQrEnabled') IS NULL
    ALTER TABLE [Utility].[PaymentModes] ADD [IsDynamicQrEnabled] bit NOT NULL CONSTRAINT [DF_PaymentModes_IsDynamicQrEnabled] DEFAULT ((CONVERT([bit],(0))));
 
IF COL_LENGTH(N'Utility.PaymentModes', N'QrEnvironment') IS NULL
    ALTER TABLE [Utility].[PaymentModes] ADD [QrEnvironment] nvarchar(20) NULL;
 
IF COL_LENGTH(N'Utility.PaymentModes', N'QrMerchantId') IS NULL
    ALTER TABLE [Utility].[PaymentModes] ADD [QrMerchantId] nvarchar(100) NULL;
 
IF COL_LENGTH(N'Utility.PaymentModes', N'QrMerchantName') IS NULL
    ALTER TABLE [Utility].[PaymentModes] ADD [QrMerchantName] nvarchar(200) NULL;
 
IF COL_LENGTH(N'Utility.PaymentModes', N'QrPassword') IS NULL
    ALTER TABLE [Utility].[PaymentModes] ADD [QrPassword] nvarchar(100) NULL;
 
IF COL_LENGTH(N'Utility.PaymentModes', N'QrReturnUrl') IS NULL
    ALTER TABLE [Utility].[PaymentModes] ADD [QrReturnUrl] nvarchar(500) NULL;
 
IF COL_LENGTH(N'Utility.PaymentModes', N'QrSecretKey') IS NULL
    ALTER TABLE [Utility].[PaymentModes] ADD [QrSecretKey] nvarchar(200) NULL;
 
IF COL_LENGTH(N'Utility.PaymentModes', N'QrUsername') IS NULL
    ALTER TABLE [Utility].[PaymentModes] ADD [QrUsername] nvarchar(100) NULL;
 
IF COL_LENGTH(N'Workforce.EmployeeAdvances', N'DuesType') IS NULL
    ALTER TABLE [Workforce].[EmployeeAdvances] ADD [DuesType] nvarchar(20) NOT NULL CONSTRAINT [DF_EmployeeAdvances_DuesType] DEFAULT ((N'Advance'));
 
IF COL_LENGTH(N'Workforce.EmployeeAdvances', N'OrderId') IS NULL
    ALTER TABLE [Workforce].[EmployeeAdvances] ADD [OrderId] uniqueidentifier NULL;
 
IF COL_LENGTH(N'Workforce.Employees', N'DepartmentId') IS NULL
    ALTER TABLE [Workforce].[Employees] ADD [DepartmentId] uniqueidentifier NULL;
 
IF COL_LENGTH(N'Workforce.PayrollRunLines', N'AbsentDays') IS NULL
    ALTER TABLE [Workforce].[PayrollRunLines] ADD [AbsentDays] int NOT NULL CONSTRAINT [DF_PayrollRunLines_AbsentDays] DEFAULT (((0)));
 
IF COL_LENGTH(N'Workforce.PayrollRunLines', N'LateDeductionAmount') IS NULL
    ALTER TABLE [Workforce].[PayrollRunLines] ADD [LateDeductionAmount] decimal(18,2) NOT NULL CONSTRAINT [DF_PayrollRunLines_LateDeductionAmount] DEFAULT (((0.0)));
 
IF COL_LENGTH(N'Workforce.PayrollRunLines', N'LossOfPayAmount') IS NULL
    ALTER TABLE [Workforce].[PayrollRunLines] ADD [LossOfPayAmount] decimal(18,2) NOT NULL CONSTRAINT [DF_PayrollRunLines_LossOfPayAmount] DEFAULT (((0.0)));
 
IF COL_LENGTH(N'Workforce.PayrollRunLines', N'PaidDays') IS NULL
    ALTER TABLE [Workforce].[PayrollRunLines] ADD [PaidDays] int NOT NULL CONSTRAINT [DF_PayrollRunLines_PaidDays] DEFAULT (((0)));
 
IF COL_LENGTH(N'Workforce.PayrollRunLines', N'StaffCreditDeductionAmount') IS NULL
    ALTER TABLE [Workforce].[PayrollRunLines] ADD [StaffCreditDeductionAmount] decimal(18,2) NOT NULL CONSTRAINT [DF_PayrollRunLines_StaffCreditDeductionAmount] DEFAULT (((0.0)));
 
IF COL_LENGTH(N'Workforce.PayrollRunLines', N'TotalDays') IS NULL
    ALTER TABLE [Workforce].[PayrollRunLines] ADD [TotalDays] int NOT NULL CONSTRAINT [DF_PayrollRunLines_TotalDays] DEFAULT (((0)));
 
IF COL_LENGTH(N'Workforce.PayrollRuns', N'ApprovedAtUtc') IS NULL
    ALTER TABLE [Workforce].[PayrollRuns] ADD [ApprovedAtUtc] datetime2(3) NULL;
 
IF COL_LENGTH(N'Workforce.PayrollRuns', N'ApprovedByUserId') IS NULL
    ALTER TABLE [Workforce].[PayrollRuns] ADD [ApprovedByUserId] uniqueidentifier NULL;
 
IF COL_LENGTH(N'Workforce.PayrollRuns', N'PaidAtUtc') IS NULL
    ALTER TABLE [Workforce].[PayrollRuns] ADD [PaidAtUtc] datetime2(3) NULL;
 
IF COL_LENGTH(N'Workforce.PayrollRuns', N'ReviewedAtUtc') IS NULL
    ALTER TABLE [Workforce].[PayrollRuns] ADD [ReviewedAtUtc] datetime2(3) NULL;
 
IF COL_LENGTH(N'Workforce.PayrollRuns', N'ReviewedByUserId') IS NULL
    ALTER TABLE [Workforce].[PayrollRuns] ADD [ReviewedByUserId] uniqueidentifier NULL;
 
IF COL_LENGTH(N'Workforce.PayrollSettings', N'LateGraceMinutes') IS NULL
    ALTER TABLE [Workforce].[PayrollSettings] ADD [LateGraceMinutes] int NOT NULL CONSTRAINT [DF_PayrollSettings_LateGraceMinutes] DEFAULT (((10)));
 
IF COL_LENGTH(N'Workforce.PayrollSettings', N'StaffCreditDeductionEnabled') IS NULL
    ALTER TABLE [Workforce].[PayrollSettings] ADD [StaffCreditDeductionEnabled] bit NOT NULL CONSTRAINT [DF_PayrollSettings_StaffCreditDeductionEnabled] DEFAULT ((CONVERT([bit],(0))));
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Deliberately no rollback: dropping the repaired tables/columns
            // would destroy schema the model expects; the live install had
            // them all along.
        }
    }
}
