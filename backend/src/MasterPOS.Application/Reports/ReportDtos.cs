namespace MasterPOS.Application.Reports;

public record PaymentModeBreakdownDto(string PaymentMode, decimal Amount);

public record SalesSummaryDto(
    DateOnly FromDate, DateOnly ToDate, int OrderCount,
    decimal SubTotal, decimal Discount, decimal Vat, decimal GrandTotal,
    IReadOnlyList<PaymentModeBreakdownDto> ByPaymentMode);

public record SalesForecastDayDto(
    string Date, string DayOfWeek, bool IsWeekend,
    decimal PredictedAmount, int PredictedOrders, decimal BasisAmount, int SampleCount);

/// <summary>One actual day inside the forecast's learning window, so the
/// dashboard can plot the real sales line leading into the forecast.</summary>
public record SalesForecastHistoryDayDto(
    string Date, string DayOfWeek, bool IsWeekend, decimal Amount, int OrderCount);

public record SalesForecastDto(
    DateOnly FromDate, DateOnly ToDate,
    int HistoryDays, int ForecastDays,
    decimal HistoryTotal, decimal HistoryAvgDaily, int HistoryOrderCount,
    decimal TotalPredicted, decimal AvgPredictedDaily,
    decimal TrendPercent,
    string Method,
    IReadOnlyList<SalesForecastDayDto> Rows,
    IReadOnlyList<SalesForecastHistoryDayDto> History);

public record PurchaseSummaryDto(
    DateOnly FromDate, DateOnly ToDate,
    int InvoiceCount, decimal InvoiceTotal, int ReturnCount, decimal ReturnTotal, decimal NetPurchase);

public record VatSummaryDto(
    DateOnly FromDate, DateOnly ToDate, decimal SalesVatCollected, decimal PurchaseVatPaid, decimal NetVatPayable);

public record StockValuationRowDto(Guid ProductId, string ProductName, string UnitName, decimal Balance, decimal UnitCost, decimal Value);

public record StockValuationDto(decimal TotalValue, IReadOnlyList<StockValuationRowDto> Rows);

public record TrialBalanceRowDto(
    Guid AccountId, string AccountName, string AccountType, decimal Debit, decimal Credit,
    int Level = 0, bool IsGroup = false);

public record TrialBalanceDto(DateOnly AsOfDate, decimal TotalDebit, decimal TotalCredit, IReadOnlyList<TrialBalanceRowDto> Rows,
    IReadOnlyList<TrialBalanceRowDto> GroupedRows);

/// <summary>One account/party's current net position: Debit when the balance
/// is positive (receivable), Credit when negative (payable). Amount is always
/// positive — the side carries the sign.</summary>
public record CurrentBalanceDto(Guid Id, string Name, string BalanceType, decimal Amount, DateOnly AsOfDate);

public record ProfitLossLineDto(Guid AccountId, string AccountName, decimal Amount);

/// <summary>One row of a group-hierarchical statement — the Tally-style
/// presentation where every group carries the roll-up of everything beneath
/// it and its ledgers are indented underneath.
///
/// <param name="Amount">For a group row, the SUBTOTAL of the whole subtree;
/// for a leaf, that ledger's own net. The flat IncomeLines/ExpenseLines are
/// still carried alongside on purpose — totals and exports read those, screens
/// read these.</param></summary>
public record ReportRowDto(
    Guid? AccountId, string Name, string AccountType, int Level, bool IsGroup, decimal Amount);

public record ProfitLossDto(
    DateOnly FromDate, DateOnly ToDate,
    decimal TotalIncome, decimal TotalExpenses, decimal NetProfit,
    IReadOnlyList<ProfitLossLineDto> IncomeLines, IReadOnlyList<ProfitLossLineDto> ExpenseLines,
    IReadOnlyList<ReportRowDto> IncomeRows, IReadOnlyList<ReportRowDto> ExpenseRows,
    decimal DirectIncome, decimal DirectExpenses, decimal? GrossProfit);

public record BalanceSheetLineDto(Guid AccountId, string AccountName, decimal Amount);

public record BalanceSheetDto(
    DateOnly AsOfDate,
    decimal TotalAssets, decimal TotalLiabilities, decimal TotalEquity, decimal RetainedEarnings,
    decimal TotalLiabilitiesAndEquity,
    IReadOnlyList<BalanceSheetLineDto> AssetLines, IReadOnlyList<BalanceSheetLineDto> LiabilityLines, IReadOnlyList<BalanceSheetLineDto> EquityLines,
    IReadOnlyList<ReportRowDto> AssetRows, IReadOnlyList<ReportRowDto> LiabilityRows, IReadOnlyList<ReportRowDto> EquityRows);

public record KotLineRowDto(Guid OrderLineId, string ProductName, decimal Quantity, string? Note, string KotStatus);

public record KotHistoryRowDto(
    DateTime PrintedAtUtc, string OrderNumber, string? TableName, string Station,
    bool IsReprint, string OrderStatus, string? CashierName, IReadOnlyList<KotLineRowDto> Lines);

public record KotHistoryDto(DateOnly FromDate, DateOnly ToDate, int PrintCount, IReadOnlyList<KotHistoryRowDto> Rows);

public record KotProductSearchRowDto(
    DateTime PrintedAtUtc, string OrderNumber, string? TableName, string Station,
    decimal Quantity, bool IsReprint, string OrderStatus, string? UserName);

public record KotProductSearchDto(
    DateOnly FromDate, DateOnly ToDate, string ProductName, int RowCount, IReadOnlyList<KotProductSearchRowDto> Rows);

public record KotTimelineEventDto(DateTime TimeUtc, string Kind, string Text, string? Actor);

public record KotTimelineRowDto(
    Guid OrderId, string OrderNumber, string? TableName, string OrderType, string Status,
    string? BillNo, string? TerminalName, DateTime OpenedAtUtc, DateTime? ClosedAtUtc,
    decimal GrandTotalAmount, string? UserName, IReadOnlyList<KotTimelineEventDto> Events);

public record KotTimelineDto(
    DateOnly FromDate, DateOnly ToDate, int RowCount, IReadOnlyList<KotTimelineRowDto> Rows);

public record RecipeSourcingLineDto(Guid IngredientId, string IngredientName, decimal Quantity, string UnitName, decimal Rate, decimal LineCost, decimal OnHand);

public record RecipeSourcingRowDto(Guid RecipeId, string RecipeName, decimal UnitCost, IReadOnlyList<RecipeSourcingLineDto> Ingredients);

public record RecipeSourcingDto(int RecipeCount, IReadOnlyList<RecipeSourcingRowDto> Recipes);

// ---- Sales ----

public record CashierBreakdownDto(string CashierName, decimal Amount);

public record SalesCollectionRowDto(Guid PaymentId, string OrderNumber, DateTime PaidAtUtc, string PaymentMode, string CashierName, decimal Amount);

public record SalesCollectionDto(
    DateOnly FromDate, DateOnly ToDate, decimal TotalCollected,
    IReadOnlyList<PaymentModeBreakdownDto> ByMode, IReadOnlyList<CashierBreakdownDto> ByCashier,
    IReadOnlyList<SalesCollectionRowDto> Rows);

/// <summary>One item line inside a Sales Book bill — populated only when the
/// report is run in Detail granularity; Summary keeps one row per bill and
/// carries null so the response stays as small as it is today.</summary>
public record SalesBookLineDto(string ProductName, decimal Quantity, decimal UnitPrice, decimal Amount);

public record SalesBookRowDto(
    Guid OrderId, string OrderNumber, string? BillNo, string? BillType, string OrderType,
    string? TableName, string? CustomerName, DateTime ClosedAtUtc, int LineCount,
    decimal SubTotal, decimal Discount, decimal Vat, decimal RoundOff, decimal GrandTotal,
    string? PaymentModes, string? TerminalName,
    /// <summary>The bill's free-text remark (why the credit was given, a name,
    /// a table note…). Optional on the order, so most rows carry null — the
    /// column still renders so the register reads the same every day.
    /// Credit-note rows carry the return's mandatory Reason instead.</summary>
    string? Remarks = null,
    /// <summary>The bill's items, in Detail granularity only.</summary>
    IReadOnlyList<SalesBookLineDto>? Lines = null);

public record SalesBookDto(DateOnly FromDate, DateOnly ToDate, int RowCount,
    decimal TotalSubTotal, decimal TotalDiscount, decimal TotalVat, decimal TotalGrandTotal,
    IReadOnlyList<SalesBookRowDto> Rows);

/// <summary>One row per closed bill in the IRD-style bill-wise sales register
/// ("Materialized View"). Column names mirror the tax-office export so the
/// grid/Excel can be handed over verbatim.</summary>
public record MaterializedViewRowDto(
    string FiscalYear, string BillNo, string CustomerName, string CustomerPan, string BillDate,
    decimal Amount, decimal Discount, decimal TaxableAmount, decimal TaxAmount, decimal TotalAmount,
    bool SyncWithIrd, bool IsBillPrinted, bool IsBillActive, DateTime? PrintedTime, int PrintNo,
    string EnteredBy, string PrintedBy, DateTime Edate, DateTime Stamp, bool IsRealtime,
    string PaymentMethod, decimal VatRefundAmount, string TransactionId);

public record MaterializedViewDto(DateOnly FromDate, DateOnly ToDate, int RowCount,
    decimal TotalAmount, decimal TotalDiscount, decimal TotalTaxable, decimal TotalTax, decimal TotalGrand,
    IReadOnlyList<MaterializedViewRowDto> Rows);

public record VatSalesReturnRowDto(
    string Miti, string InvoiceNo, string BuyerName, string BuyerPan, string ItemName, decimal Qty,
    decimal TotalValue, decimal NonTaxableValue, decimal TaxableValue, decimal Vat,
    decimal ExportValue, string Country, string ExportPpNo, string ExportPpDate);

public record VatSalesReturnDto(DateOnly FromDate, DateOnly ToDate, int RowCount,
    decimal TotalValue, decimal TotalNonTaxable, decimal TotalTaxable, decimal TotalVat, decimal TotalExport,
    IReadOnlyList<VatSalesReturnRowDto> Rows);

public record VatSalesRegisterRowDto(
    string Miti, string InvoiceNo, string BuyerName, string BuyerPan, string ItemName, decimal Qty, string Unit,
    decimal TotalValue, decimal NonTaxableValue, decimal TaxableValue, decimal Vat,
    decimal ExportValue, string Country, string ExportPpNo, string ExportPpDate);

public record VatSalesRegisterDto(DateOnly FromDate, DateOnly ToDate, int RowCount,
    decimal TotalValue, decimal TotalNonTaxable, decimal TotalTaxable, decimal TotalVat, decimal TotalExport,
    IReadOnlyList<VatSalesRegisterRowDto> Rows);

public record VatPurchaseReturnRowDto(
    string Miti, string ReturnNo, string SupplierName, string SupplierPan, string ItemName, decimal Qty, string Unit,
    decimal TotalValue, decimal NonTaxableValue, decimal TaxableValue, decimal Vat,
    decimal ExportValue, string Country, string ExportPpNo, string ExportPpDate);

public record VatPurchaseReturnDto(DateOnly FromDate, DateOnly ToDate, int RowCount,
    decimal TotalValue, decimal TotalNonTaxable, decimal TotalTaxable, decimal TotalVat, decimal TotalExport,
    IReadOnlyList<VatPurchaseReturnRowDto> Rows);

public record SalesItemwiseLineDto(
    Guid OrderId, string OrderNumber, Guid ProductId, string ProductName, string? CategoryName, string? CustomerName,
    string? BillNo, string OrderType, DateTime ClosedAtUtc, string? TerminalName,
    decimal Quantity, decimal UnitPrice, decimal Amount);

public record SalesItemwiseDto(DateOnly FromDate, DateOnly ToDate,
    decimal TotalQuantity, decimal TotalAmount, IReadOnlyList<SalesItemwiseLineDto> Lines);

public record SalesProfitabilityRowDto(Guid ProductId, string ProductName, decimal Quantity, decimal Revenue, decimal Cogs, decimal GrossProfit, decimal MarginPercent);

public record SalesProfitabilityDto(DateOnly FromDate, DateOnly ToDate,
    decimal TotalRevenue, decimal TotalCogs, decimal TotalGrossProfit,
    IReadOnlyList<SalesProfitabilityRowDto> Rows);

public record SellerRankingRowDto(Guid ProductId, string ProductName, decimal Quantity, decimal Amount);

public record SalesRankingDto(DateOnly FromDate, DateOnly ToDate,
    IReadOnlyList<SellerRankingRowDto> Rows);

// ---- Purchase ----

public record PurchaseBookRowDto(
    Guid InvoiceId, DateOnly InvoiceDate, string InvoiceNumber, string SupplierName, string BillType,
    int LineCount, decimal SubTotal, decimal Discount, decimal Vat, decimal RoundOff, decimal GrandTotal);

public record PurchaseBookDto(DateOnly FromDate, DateOnly ToDate, int RowCount,
    decimal TotalSubTotal, decimal TotalDiscount, decimal TotalVat, decimal TotalGrandTotal,
    IReadOnlyList<PurchaseBookRowDto> Rows);

public record PurchaseItemwiseLineDto(
    Guid InvoiceId, string InvoiceNumber, DateOnly InvoiceDate, string SupplierName,
    Guid? ProductId, string? ProductName, string? CategoryName,
    decimal Quantity, decimal Rate, decimal Amount);

public record PurchaseItemwiseDto(DateOnly FromDate, DateOnly ToDate,
    decimal TotalQuantity, decimal TotalAmount, IReadOnlyList<PurchaseItemwiseLineDto> Lines);

public record PurchaseReturnLineDto(Guid? ProductId, string? ProductName, decimal Quantity, decimal Rate, decimal Amount);

public record PurchaseReturnRowDto(Guid ReturnId, DateOnly ReturnDate, string ReturnNumber,
    string SupplierName, string? OriginalInvoiceNumber, decimal GrandTotal, IReadOnlyList<PurchaseReturnLineDto> Lines);

public record PurchaseReturnDto(DateOnly FromDate, DateOnly ToDate, int RowCount, decimal TotalAmount,
    IReadOnlyList<PurchaseReturnRowDto> Rows);

public record SalesReturnReportLineDto(Guid ProductId, string ProductName, decimal Quantity, decimal Rate, decimal Amount);

public record SalesReturnReportRowDto(Guid ReturnId, DateOnly ReturnDate, string FiscalYear,
    string CreditNoteNumber, string OriginalBillNo, string BillType, string CustomerName, string CustomerPan,
    string ReturnDateBs, decimal Amount, decimal Discount, decimal TaxableAmount, decimal TaxAmount,
    decimal TotalAmount, string Reason, DateTime ReturnedAtUtc, IReadOnlyList<SalesReturnReportLineDto> Lines);

public record SalesReturnReportDto(DateOnly FromDate, DateOnly ToDate, int RowCount,
    decimal TotalAmount, decimal TotalDiscount, decimal TotalTaxable, decimal TotalTax, decimal TotalGrand,
    IReadOnlyList<SalesReturnReportRowDto> Rows);

public record VatPurchaseRegisterRowDto(
    string Miti, string InvoiceNo, string SupplierName, string SupplierPan, string ItemName, decimal Qty, string Unit,
    decimal TotalValue, decimal NonTaxableValue, decimal TaxableValue, decimal Vat,
    decimal ExportValue, string Country, string ExportPpNo, string ExportPpDate);

public record VatPurchaseRegisterDto(DateOnly FromDate, DateOnly ToDate, int RowCount,
    decimal TotalValue, decimal TotalNonTaxable, decimal TotalTaxable, decimal TotalVat, decimal TotalExport,
    IReadOnlyList<VatPurchaseRegisterRowDto> Rows);

// ---- KOT / Orders ----

public record CancelledKotRowDto(Guid OrderId, string OrderNumber, DateTime OpenedAtUtc,
    string OrderType, string? TableName, decimal GrandTotal, string? Reason, string? CashierName);

public record CancelledKotDto(DateOnly FromDate, DateOnly ToDate, int RowCount, decimal TotalAmount,
    IReadOnlyList<CancelledKotRowDto> Rows);

// ---- Accounts ----

public record JournalRegisterRowDto(Guid LineId, Guid JournalEntryId, DateOnly EntryDate,
    string JournalNumber, string AccountName, decimal Debit, decimal Credit, string? Narration);

public record JournalRegisterDto(DateOnly FromDate, DateOnly ToDate, int EntryCount,
    decimal TotalDebit, decimal TotalCredit, IReadOnlyList<JournalRegisterRowDto> Rows);

/// <summary>One row per VOUCHER — Tally's Day Book. The Journal Register is
/// line-level (a row per account each voucher touched); this is the day the
/// way a bookkeeper reads it — one line per voucher, carrying its type
/// (Sales, Purchase, Payment, Receipt, Credit Note, Debit Note, Contra,
/// Payroll, Cheque, …), number, source document and the ledgers involved.</summary>
public record DayBookRowDto(
    Guid JournalEntryId, DateOnly EntryDate, string JournalNumber, string? VoucherType,
    string? SourceDocumentNumber, string? Narration, string Accounts,
    decimal Debit, decimal Credit);

public record DayBookDto(DateOnly FromDate, DateOnly ToDate, int EntryCount,
    decimal TotalDebit, decimal TotalCredit, IReadOnlyList<DayBookRowDto> Rows);

public record CashBookRowDto(Guid LineId, DateOnly EntryDate, string JournalNumber,
    string AccountName, decimal Debit, decimal Credit, string? Narration);

public record CashBookDto(DateOnly FromDate, DateOnly ToDate, decimal OpeningBalance,
    decimal TotalDebit, decimal TotalCredit, decimal ClosingBalance, IReadOnlyList<CashBookRowDto> Rows);

public record AccountLedgerRowDto(Guid LineId, DateOnly EntryDate, string JournalNumber,
    string? Narration, decimal Debit, decimal Credit, decimal Balance,
    Guid? SubLedgerAccountId = null, string? SubLedgerName = null, string? VoucherType = null);

public record AccountLedgerSectionDto(Guid AccountId, string AccountName, decimal OpeningBalance,
    decimal TotalDebit, decimal TotalCredit, decimal ClosingBalance, IReadOnlyList<AccountLedgerRowDto> Rows);

public record AccountLedgerDto(DateOnly FromDate, DateOnly ToDate, Guid? AccountId, string? AccountName,
    decimal OpeningBalance, decimal TotalDebit, decimal TotalCredit, decimal ClosingBalance,
    IReadOnlyList<AccountLedgerSectionDto> Sections);

public record PartyLedgerLineDto(Guid SourceId, DateOnly Date, string Reference, string? Narration,
    decimal Debit, decimal Credit, decimal Balance);

public record PartyLedgerSectionDto(Guid PartyId, string PartyName, string PartyType, decimal OpeningBalance,
    decimal ClosingBalance, IReadOnlyList<PartyLedgerLineDto> Rows);

public record PartyLedgerDto(DateOnly FromDate, DateOnly ToDate, Guid? PartyId, string? PartyName,
    string? PartyType, decimal OpeningBalance, decimal ClosingBalance,
    IReadOnlyList<PartyLedgerSectionDto> Sections);

public record DebtorsCreditorsRowDto(Guid PartyId, string PartyName, string PartyType,
    decimal Receivable, decimal Payable, int? AgeDays);

public record DebtorsCreditorsDto(DateOnly AsOfDate, decimal TotalReceivable, decimal TotalPayable,
    IReadOnlyList<DebtorsCreditorsRowDto> Rows);

public record BalanceConfirmationRowDto(Guid PartyId, string PartyName, string PartyType,
    string? Phone, string? Address, string? VatOrPanNumber,
    decimal Receivable, decimal Payable, decimal Net, int? AgeDays);

public record BalanceConfirmationDto(DateOnly AsOfDate, int PartyCount,
    decimal TotalReceivable, decimal TotalPayable,
    IReadOnlyList<BalanceConfirmationRowDto> Rows);

public record BalanceConfirmationLineDto(Guid SourceId, DateOnly Date, string Reference,
    string? Narration, decimal Debit, decimal Credit, decimal Balance);

public record BalanceConfirmationDetailDto(Guid PartyId, string PartyName, string PartyType,
    string? Phone, string? Address, string? VatOrPanNumber,
    DateOnly AsOfDate, decimal OpeningBalance, decimal ClosingBalance,
    IReadOnlyList<BalanceConfirmationLineDto> Lines);

// ---- Reconciliation ----

public record BankReconAccountDto(Guid AccountId, string AccountName, decimal Balance);

public record BankReconChequeRowDto(Guid ChequeId, string Source, string Reference,
    string BankName, string ChequeNumber, DateOnly? ChequeDate, decimal Amount);

public record CashReconAccountDto(Guid AccountId, string AccountName, decimal BookBalance);

public record BankReconciliationDto(DateOnly AsOfDate, decimal BookBalance,
    decimal DepositsInTransit, IReadOnlyList<BankReconChequeRowDto> DepositRows,
    decimal OutstandingIssued, IReadOnlyList<BankReconChequeRowDto> IssuedRows,
    decimal ComputedStatementBalance, IReadOnlyList<BankReconAccountDto> Accounts);

public record CashReconciliationDto(DateOnly AsOfDate, decimal TotalBookBalance,
    IReadOnlyList<CashReconAccountDto> Accounts);

// ---- Payroll ----

public record PayrollSheetRowDto(Guid EmployeeId, string EmployeeName, string BranchName,
    byte PeriodMonth, short PeriodYear, decimal Basic, decimal LossOfPay, decimal LateDeduction,
    decimal Allowances, decimal Overtime,
    decimal Deductions, decimal AdvanceDeduction, decimal PfEmployee, decimal PfEmployer,
    decimal SsfEmployee, decimal SsfEmployer, decimal Tds, decimal NetPay);

public record PayrollSheetDto(DateOnly FromDate, DateOnly ToDate, int RowCount,
    decimal TotalBasic, decimal TotalLossOfPay, decimal TotalLateDeduction,
    decimal TotalAllowances, decimal TotalOvertime, decimal TotalDeductions,
    decimal TotalAdvanceDeduction, decimal TotalTds, decimal TotalNetPay,
    IReadOnlyList<PayrollSheetRowDto> Rows);

public record AttendanceRegisterRowDto(Guid EmployeeId, string EmployeeName, string BranchName,
    DateOnly AttendanceDate, string Status, string? CheckIn, string? CheckOut, decimal OvertimeHours);

public record AttendanceRegisterDto(DateOnly FromDate, DateOnly ToDate,
    int PresentCount, int LateCount, int AbsentCount, int LeaveCount,
    IReadOnlyList<AttendanceRegisterRowDto> Rows);

public record AdvancesReportRowDto(Guid AdvanceId, string EmployeeName, DateOnly AdvanceDate,
    decimal Amount, decimal Recovered, decimal Outstanding, string Status, string? Reason);

public record AdvancesReportDto(DateOnly FromDate, DateOnly ToDate, int RowCount,
    decimal TotalAmount, decimal TotalRecovered, decimal TotalOutstanding,
    IReadOnlyList<AdvancesReportRowDto> Rows);

public record TdsRegisterRowDto(Guid EmployeeId, string EmployeeName, byte PeriodMonth,
    short PeriodYear, decimal TaxableIncome, decimal TdsAmount);

public record TdsRegisterDto(DateOnly FromDate, DateOnly ToDate, decimal TotalTaxableIncome,
    decimal TotalTds, IReadOnlyList<TdsRegisterRowDto> Rows);
