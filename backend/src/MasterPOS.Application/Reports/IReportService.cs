using MasterPOS.Domain.Common;

namespace MasterPOS.Application.Reports;

/// <summary>Read-only aggregates over data other modules already own —
/// nothing here writes anything. VAT, Trial Balance, Profit &amp; Loss and
/// Balance Sheet reflect the posted journal; Sales and Purchases auto-post
/// journal entries when an order closes / an invoice posts, so those
/// statements are automatically fed by real business activity on top of
/// whatever was journaled manually.</summary>
public interface IReportService
{
    Task<SalesSummaryDto> GetSalesSummaryAsync(DateOnly fromDate, DateOnly toDate, Guid? branchId = null, CancellationToken ct = default);
    Task<PurchaseSummaryDto> GetPurchaseSummaryAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<VatSummaryDto> GetVatSummaryAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<StockValuationDto> GetStockValuationAsync(Guid? warehouseId = null, CancellationToken ct = default);
    Task<TrialBalanceDto> GetTrialBalanceAsync(DateOnly asOfDate, CancellationToken ct = default);
    Task<ProfitLossDto> GetProfitLossAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<BalanceSheetDto> GetBalanceSheetAsync(DateOnly asOfDate, CancellationToken ct = default);
    Task<KotHistoryDto> GetKotHistoryAsync(DateOnly fromDate, DateOnly toDate, KotStation? station = null, string? table = null, Guid? cashierUserId = null, CancellationToken ct = default);

    Task<KotProductSearchDto> GetKotProductSearchAsync(DateOnly fromDate, DateOnly toDate, Guid productId, CancellationToken ct = default);

    Task<KotTimelineDto> GetKotTimelineAsync(DateOnly fromDate, DateOnly toDate, KotStation? station = null, string? table = null, Guid? cashierUserId = null, CancellationToken ct = default);

    Task<AccountLedgerDto> GetAccountLedgerAsync(DateOnly fromDate, DateOnly toDate, Guid? accountId = null, CancellationToken ct = default);

    Task<PartyLedgerDto> GetPartyLedgerAsync(DateOnly fromDate, DateOnly toDate, Guid? partyId = null, CancellationToken ct = default);

    Task<CurrentBalanceDto?> GetAccountCurrentBalanceAsync(Guid accountId, CancellationToken ct = default);
    Task<CurrentBalanceDto?> GetPartyCurrentBalanceAsync(Guid partyId, CancellationToken ct = default);

    Task<DebtorsCreditorsDto> GetDebtorsCreditorsAsync(DateOnly asOfDate, CancellationToken ct = default);
    Task<BalanceConfirmationDto> GetBalanceConfirmationAsync(DateOnly asOfDate, bool customers, bool suppliers, string balanceFilter, Guid[]? partyIds = null, CancellationToken ct = default);
    Task<BalanceConfirmationDetailDto> GetBalanceConfirmationDetailAsync(Guid partyId, DateOnly asOfDate, CancellationToken ct = default);
    Task<RecipeSourcingDto> GetRecipeSourcingAsync(CancellationToken ct = default);
    Task<SalesCollectionDto> GetSalesCollectionAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<SalesBookDto> GetSalesBookAsync(DateOnly fromDate, DateOnly toDate, bool includeCreditNotes = false, bool detail = false, CancellationToken ct = default);
    Task<SalesForecastDto> GetSalesForecastAsync(DateOnly fromDate, DateOnly toDate, int forecastDays = 7, CancellationToken ct = default);
    Task<MaterializedViewDto> GetMaterializedViewAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<VatSalesReturnDto> GetVatSalesReturnAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<VatSalesRegisterDto> GetVatSalesRegisterAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<SalesReturnReportDto> GetSalesReturnReportAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<VatPurchaseReturnDto> GetVatPurchaseReturnAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<SalesItemwiseDto> GetSalesItemwiseAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<SalesProfitabilityDto> GetSalesProfitabilityAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<SalesRankingDto> GetSalesRankingAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<PurchaseBookDto> GetPurchaseBookAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<PurchaseItemwiseDto> GetPurchaseItemwiseAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<PurchaseReturnDto> GetPurchaseReturnAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<VatPurchaseRegisterDto> GetVatPurchaseAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<CancelledKotDto> GetCancelledKotAsync(DateOnly fromDate, DateOnly toDate, string? table = null, Guid? cashierUserId = null, CancellationToken ct = default);
    Task<JournalRegisterDto> GetJournalRegisterAsync(DateOnly fromDate, DateOnly toDate, Guid[]? accountIds = null, CancellationToken ct = default);

    /// <summary>The Day Book: one row per voucher (any voucher type) in the
    /// period, newest first. <paramref name="voucherType"/> narrows it to a
    /// single type (the value stored on JournalEntries, e.g. "Contra").</summary>
    Task<DayBookDto> GetDayBookAsync(DateOnly fromDate, DateOnly toDate, string? voucherType = null, CancellationToken ct = default);
    Task<CashBookDto> GetCashBookAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<CashBookDto> GetBankBookAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<BankReconciliationDto> GetBankReconciliationAsync(DateOnly asOfDate, CancellationToken ct = default);
    Task<CashReconciliationDto> GetCashReconciliationAsync(DateOnly asOfDate, CancellationToken ct = default);
    Task<PayrollSheetDto> GetPayrollSheetAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<AttendanceRegisterDto> GetAttendanceRegisterAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<AdvancesReportDto> GetAdvancesReportAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<TdsRegisterDto> GetTdsRegisterAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
}
