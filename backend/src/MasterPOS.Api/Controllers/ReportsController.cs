using MasterPOS.Application.Common;
using MasterPOS.Application.Reports;
using MasterPOS.Domain.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MasterPOS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/reports")]
public class ReportsController : ControllerBase
{
    private readonly IReportService _reports;

    public ReportsController(IReportService reports) => _reports = reports;

    [HttpGet("sales-summary")]
    public async Task<ActionResult<SalesSummaryDto>> SalesSummary(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, [FromQuery] Guid? branchId, CancellationToken ct)
        => Ok(await _reports.GetSalesSummaryAsync(fromDate, toDate, branchId, ct));

    [HttpGet("purchase-summary")]
    public async Task<ActionResult<PurchaseSummaryDto>> PurchaseSummary(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetPurchaseSummaryAsync(fromDate, toDate, ct));

    [HttpGet("vat-summary")]
    public async Task<ActionResult<VatSummaryDto>> VatSummary(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetVatSummaryAsync(fromDate, toDate, ct));

    [HttpGet("stock-valuation")]
    public async Task<ActionResult<StockValuationDto>> StockValuation([FromQuery] Guid? warehouseId, CancellationToken ct)
        => Ok(await _reports.GetStockValuationAsync(warehouseId, ct));

    [HttpGet("trial-balance")]
    public async Task<ActionResult<TrialBalanceDto>> TrialBalance([FromQuery] DateOnly asOfDate, CancellationToken ct)
        => Ok(await _reports.GetTrialBalanceAsync(asOfDate, ct));

    [HttpGet("current-balance/account/{id:guid}")]
    public async Task<ActionResult<CurrentBalanceDto>> AccountCurrentBalance(Guid id, CancellationToken ct)
        => Ok(await _reports.GetAccountCurrentBalanceAsync(id, ct));

    [HttpGet("current-balance/party/{id:guid}")]
    public async Task<ActionResult<CurrentBalanceDto>> PartyCurrentBalance(Guid id, CancellationToken ct)
        => Ok(await _reports.GetPartyCurrentBalanceAsync(id, ct));

    [HttpGet("profit-loss")]
    public async Task<ActionResult<ProfitLossDto>> ProfitLoss(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetProfitLossAsync(fromDate, toDate, ct));

    [HttpGet("balance-sheet")]
    public async Task<ActionResult<BalanceSheetDto>> BalanceSheet([FromQuery] DateOnly asOfDate, CancellationToken ct)
        => Ok(await _reports.GetBalanceSheetAsync(asOfDate, ct));

    [HttpGet("kot-history")]
    public async Task<ActionResult<KotHistoryDto>> KotHistory(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate,
        [FromQuery] KotStation? station, [FromQuery] string? table, [FromQuery] Guid? cashierUserId, CancellationToken ct)
        => Ok(await _reports.GetKotHistoryAsync(fromDate, toDate, station, table, cashierUserId, ct));

    [HttpGet("kot-product-search")]
    public async Task<ActionResult<KotProductSearchDto>> KotProductSearch(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, [FromQuery] Guid productId, CancellationToken ct)
        => Ok(await _reports.GetKotProductSearchAsync(fromDate, toDate, productId, ct));

    [HttpGet("kot-timeline")]
    public async Task<ActionResult<KotTimelineDto>> KotTimeline(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate,
        [FromQuery] KotStation? station, [FromQuery] string? table, [FromQuery] Guid? cashierUserId, CancellationToken ct)
        => Ok(await _reports.GetKotTimelineAsync(fromDate, toDate, station, table, cashierUserId, ct));

    [HttpGet("account-ledger")]
    public async Task<ActionResult<AccountLedgerDto>> AccountLedger(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, [FromQuery] Guid? accountId, CancellationToken ct)
        => Ok(await _reports.GetAccountLedgerAsync(fromDate, toDate, accountId, ct));

    [HttpGet("party-ledger")]
    public async Task<ActionResult<PartyLedgerDto>> PartyLedger(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, [FromQuery] Guid? partyId, CancellationToken ct)
        => Ok(await _reports.GetPartyLedgerAsync(fromDate, toDate, partyId, ct));

    [HttpGet("debtors-creditors")]
    public async Task<ActionResult<DebtorsCreditorsDto>> DebtorsCreditors(
        [FromQuery] DateOnly asOfDate, CancellationToken ct)
        => Ok(await _reports.GetDebtorsCreditorsAsync(asOfDate, ct));

    [HttpGet("balance-confirmation")]
    public async Task<ActionResult<BalanceConfirmationDto>> BalanceConfirmation(
        [FromQuery] DateOnly asOfDate, [FromQuery] bool customers, [FromQuery] bool suppliers,
        [FromQuery] string? balanceFilter, [FromQuery] string? partyIds, CancellationToken ct)
    {
        var ids = new List<Guid>();
        if (!string.IsNullOrWhiteSpace(partyIds))
            foreach (var s in partyIds.Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (Guid.TryParse(s.Trim(), out var g))
                    ids.Add(g);
        return Ok(await _reports.GetBalanceConfirmationAsync(asOfDate, customers, suppliers, balanceFilter ?? "nonzero", ids.Count > 0 ? ids.ToArray() : null, ct));
    }

    [HttpGet("balance-confirmation/{partyId:guid}")]
    public async Task<ActionResult<BalanceConfirmationDetailDto>> BalanceConfirmationDetail(
        [FromRoute] Guid partyId, [FromQuery] DateOnly asOfDate, CancellationToken ct)
        => Ok(await _reports.GetBalanceConfirmationDetailAsync(partyId, asOfDate, ct));

    [HttpGet("recipe-sourcing")]
    public async Task<ActionResult<RecipeSourcingDto>> RecipeSourcing(CancellationToken ct)
        => Ok(await _reports.GetRecipeSourcingAsync(ct));

    [HttpGet("sales-collection")]
    public async Task<ActionResult<SalesCollectionDto>> SalesCollection(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetSalesCollectionAsync(fromDate, toDate, ct));

    [HttpGet("sales-book")]
    public async Task<ActionResult<SalesBookDto>> SalesBook(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate,
        [FromQuery] bool includeCreditNotes = false, [FromQuery] bool detail = false, CancellationToken ct = default)
        => Ok(await _reports.GetSalesBookAsync(fromDate, toDate, includeCreditNotes, detail, ct));

    [HttpGet("sales-forecast")]
    public async Task<ActionResult<SalesForecastDto>> SalesForecast(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate,
        [FromQuery] int forecastDays = 7, CancellationToken ct = default)
        => Ok(await _reports.GetSalesForecastAsync(fromDate, toDate, forecastDays, ct));

    [HttpGet("materialized-view")]
    public async Task<ActionResult<MaterializedViewDto>> MaterializedView(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetMaterializedViewAsync(fromDate, toDate, ct));

    [HttpGet("vat-sales-return")]
    public async Task<ActionResult<VatSalesReturnDto>> VatSalesReturn(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetVatSalesReturnAsync(fromDate, toDate, ct));

    [HttpGet("vat-sales-register")]
    public async Task<ActionResult<VatSalesRegisterDto>> VatSalesRegister(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetVatSalesRegisterAsync(fromDate, toDate, ct));

    [HttpGet("sales-return")]
    public async Task<ActionResult<SalesReturnReportDto>> SalesReturn(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetSalesReturnReportAsync(fromDate, toDate, ct));

    [HttpGet("vat-purchase-return")]
    public async Task<ActionResult<VatPurchaseReturnDto>> VatPurchaseReturn(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetVatPurchaseReturnAsync(fromDate, toDate, ct));

    [HttpGet("sales-itemwise")]
    public async Task<ActionResult<SalesItemwiseDto>> SalesItemwise(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetSalesItemwiseAsync(fromDate, toDate, ct));

    [HttpGet("sales-profitability")]
    public async Task<ActionResult<SalesProfitabilityDto>> SalesProfitability(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetSalesProfitabilityAsync(fromDate, toDate, ct));

    [HttpGet("sales-ranking")]
    public async Task<ActionResult<SalesRankingDto>> SalesRanking(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetSalesRankingAsync(fromDate, toDate, ct));

    [HttpGet("purchase-book")]
    public async Task<ActionResult<PurchaseBookDto>> PurchaseBook(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetPurchaseBookAsync(fromDate, toDate, ct));

    [HttpGet("purchase-itemwise")]
    public async Task<ActionResult<PurchaseItemwiseDto>> PurchaseItemwise(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetPurchaseItemwiseAsync(fromDate, toDate, ct));

    [HttpGet("purchase-return")]
    public async Task<ActionResult<PurchaseReturnDto>> PurchaseReturn(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetPurchaseReturnAsync(fromDate, toDate, ct));

    [HttpGet("vat-purchase")]
    public async Task<ActionResult<VatPurchaseRegisterDto>> VatPurchase(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetVatPurchaseAsync(fromDate, toDate, ct));

    [HttpGet("cancelled-kot")]
    public async Task<ActionResult<CancelledKotDto>> CancelledKot(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate,
        [FromQuery] string? table, [FromQuery] Guid? cashierUserId, CancellationToken ct)
        => Ok(await _reports.GetCancelledKotAsync(fromDate, toDate, table, cashierUserId, ct));

    [HttpGet("journal-register")]
    public async Task<ActionResult<JournalRegisterDto>> JournalRegister(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate,
        [FromQuery] string? accountIds, CancellationToken ct)
    {
        var ids = accountIds
            ?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => Guid.TryParse(s, out _))
            .Select(Guid.Parse)
            .ToArray();
        return Ok(await _reports.GetJournalRegisterAsync(fromDate, toDate, ids, ct));
    }

    /// <summary>The Day Book: one row per voucher (all voucher types) in the
    /// period, newest first, with an optional single-type filter.</summary>
    [HttpGet("day-book")]
    public async Task<ActionResult<DayBookDto>> DayBook(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate,
        [FromQuery] string? voucherType, CancellationToken ct)
        => Ok(await _reports.GetDayBookAsync(fromDate, toDate, voucherType, ct));

    [HttpGet("cash-book")]
    public async Task<ActionResult<CashBookDto>> CashBook(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetCashBookAsync(fromDate, toDate, ct));

    [HttpGet("bank-book")]
    public async Task<ActionResult<CashBookDto>> BankBook(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetBankBookAsync(fromDate, toDate, ct));

    [HttpGet("bank-reconciliation")]
    public async Task<ActionResult<BankReconciliationDto>> BankReconciliation(
        [FromQuery] DateOnly asOfDate, CancellationToken ct)
        => Ok(await _reports.GetBankReconciliationAsync(asOfDate, ct));

    [HttpGet("cash-reconciliation")]
    public async Task<ActionResult<CashReconciliationDto>> CashReconciliation(
        [FromQuery] DateOnly asOfDate, CancellationToken ct)
        => Ok(await _reports.GetCashReconciliationAsync(asOfDate, ct));

    [HttpGet("payroll-sheet")]
    public async Task<ActionResult<PayrollSheetDto>> PayrollSheet(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetPayrollSheetAsync(fromDate, toDate, ct));

    [HttpGet("attendance-register")]
    public async Task<ActionResult<AttendanceRegisterDto>> AttendanceRegister(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetAttendanceRegisterAsync(fromDate, toDate, ct));

    [HttpGet("advances-report")]
    public async Task<ActionResult<AdvancesReportDto>> AdvancesReport(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetAdvancesReportAsync(fromDate, toDate, ct));

    [HttpGet("tds-register")]
    public async Task<ActionResult<TdsRegisterDto>> TdsRegister(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _reports.GetTdsRegisterAsync(fromDate, toDate, ct));
}
