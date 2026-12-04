import { apiClient } from './client';
import type {
  AccountLedgerDto,
  AdvancesReportDto,
  AttendanceRegisterDto,
  BankReconciliationDto,
  BalanceConfirmationDetailDto,
  BalanceConfirmationDto,
  BalanceSheetDto,
  CancelledKotDto,
  CashBookDto,
  CurrentBalanceDto,
  DayBookDto,
  DebtorsCreditorsDto,
  JournalRegisterDto,
  KotHistoryDto,
  KotProductSearchDto,
  KotTimelineDto,
  MaterializedViewDto,
  PartyLedgerDto,
  PayrollSheetDto,
  ProfitLossDto,
  PurchaseBookDto,
  PurchaseItemwiseDto,
  PurchaseReturnDto,
  PurchaseSummaryDto,
  RecipeSourcingDto,
  ReorderSuggestionDto,
  SalesBookDto,
  SalesCollectionDto,
  SalesForecastDto,
  SalesItemwiseDto,
  SalesProfitabilityDto,
  SalesSummaryDto,
  SalesRankingDto,
  SalesReturnReportDto,
  StockValuationDto,
  TdsRegisterDto,
  TrialBalanceDto,
  VatPurchaseDto,
  VatPurchaseReturnDto,
  VatSalesRegisterDto,
  VatSalesReturnDto,
  VatSummaryDto,
} from './types';

export async function getSalesSummary(fromDate: string, toDate: string, branchId?: string | null) {
  const { data } = await apiClient.get<SalesSummaryDto>('/reports/sales-summary', { params: { fromDate, toDate, branchId } });
  return data;
}

export async function getSalesForecast(fromDate: string, toDate: string, forecastDays = 7) {
  const { data } = await apiClient.get<SalesForecastDto>('/reports/sales-forecast', { params: { fromDate, toDate, forecastDays } });
  return data;
}

export async function getSalesItemwise(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<SalesItemwiseDto>('/reports/sales-itemwise', { params: { fromDate, toDate } });
  return data;
}

export async function getPurchaseSummary(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<PurchaseSummaryDto>('/reports/purchase-summary', { params: { fromDate, toDate } });
  return data;
}

export async function getVatSummary(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<VatSummaryDto>('/reports/vat-summary', { params: { fromDate, toDate } });
  return data;
}

export async function getStockValuation(warehouseId?: string) {
  const { data } = await apiClient.get<StockValuationDto>('/reports/stock-valuation', { params: { warehouseId } });
  return data;
}

export async function getTrialBalance(asOfDate: string) {
  const { data } = await apiClient.get<TrialBalanceDto>('/reports/trial-balance', { params: { asOfDate } });
  return data;
}

export async function getProfitLoss(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<ProfitLossDto>('/reports/profit-loss', { params: { fromDate, toDate } });
  return data;
}

export async function getBalanceSheet(asOfDate: string) {
  const { data } = await apiClient.get<BalanceSheetDto>('/reports/balance-sheet', { params: { asOfDate } });
  return data;
}

export async function getKotHistory(fromDate: string, toDate: string, station?: string, table?: string, cashierUserId?: string) {
  const { data } = await apiClient.get<KotHistoryDto>('/reports/kot-history', { params: { fromDate, toDate, station, table, cashierUserId } });
  return data;
}

export async function getRecipeSourcing() {
  const { data } = await apiClient.get<RecipeSourcingDto>('/reports/recipe-sourcing');
  return data;
}

export async function getReorderSuggestions() {
  const { data } = await apiClient.get<ReorderSuggestionDto[]>('/inventory/reports/reorder-suggestions');
  return data;
}

export async function getSalesCollection(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<SalesCollectionDto>('/reports/sales-collection', { params: { fromDate, toDate } });
  return data;
}

/** `detail` adds each bill's item lines to every row (Detail granularity);
 *  Summary leaves them null so the payload stays one row per bill. */
export async function getSalesBook(fromDate: string, toDate: string, includeCreditNotes = false, detail = false) {
  const { data } = await apiClient.get<SalesBookDto>('/reports/sales-book', { params: { fromDate, toDate, includeCreditNotes, detail } });
  return data;
}

export async function getMaterializedView(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<MaterializedViewDto>('/reports/materialized-view', { params: { fromDate, toDate } });
  return data;
}

export async function getVatSalesReturn(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<VatSalesReturnDto>('/reports/vat-sales-return', { params: { fromDate, toDate } });
  return data;
}

export async function getVatSalesRegister(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<VatSalesRegisterDto>('/reports/vat-sales-register', { params: { fromDate, toDate } });
  return data;
}

export async function getSalesReturn(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<SalesReturnReportDto>('/reports/sales-return', { params: { fromDate, toDate } });
  return data;
}

export async function getVatPurchaseReturn(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<VatPurchaseReturnDto>('/reports/vat-purchase-return', { params: { fromDate, toDate } });
  return data;
}

export async function getSalesProfitability(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<SalesProfitabilityDto>('/reports/sales-profitability', { params: { fromDate, toDate } });
  return data;
}

export async function getSalesRanking(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<SalesRankingDto>('/reports/sales-ranking', { params: { fromDate, toDate } });
  return data;
}

export async function getPurchaseBook(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<PurchaseBookDto>('/reports/purchase-book', { params: { fromDate, toDate } });
  return data;
}

export async function getPurchaseItemwise(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<PurchaseItemwiseDto>('/reports/purchase-itemwise', { params: { fromDate, toDate } });
  return data;
}

export async function getPurchaseReturn(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<PurchaseReturnDto>('/reports/purchase-return', { params: { fromDate, toDate } });
  return data;
}

export async function getVatPurchase(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<VatPurchaseRegisterDto>('/reports/vat-purchase', { params: { fromDate, toDate } });
  return data;
}

export async function getCancelledKot(fromDate: string, toDate: string, table?: string, cashierUserId?: string) {
  const { data } = await apiClient.get<CancelledKotDto>('/reports/cancelled-kot', { params: { fromDate, toDate, table, cashierUserId } });
  return data;
}

export async function getKotProductSearch(fromDate: string, toDate: string, productId: string) {
  const { data } = await apiClient.get<KotProductSearchDto>('/reports/kot-product-search', { params: { fromDate, toDate, productId } });
  return data;
}

export async function getKotTimeline(fromDate: string, toDate: string, station?: string, table?: string, cashierUserId?: string) {
  const { data } = await apiClient.get<KotTimelineDto>('/reports/kot-timeline', { params: { fromDate, toDate, station, table, cashierUserId } });
  return data;
}

export async function getJournalRegister(fromDate: string, toDate: string, accountIds?: string[]) {
  const { data } = await apiClient.get<JournalRegisterDto>('/reports/journal-register', { params: { fromDate, toDate, ...(accountIds && accountIds.length ? { accountIds: accountIds.join(',') } : {}) } });
  return data;
}

export async function getCashBook(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<CashBookDto>('/reports/cash-book', { params: { fromDate, toDate } });
  return data;
}

export async function getBankBook(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<CashBookDto>('/reports/bank-book', { params: { fromDate, toDate } });
  return data;
}

export async function getAccountLedger(fromDate: string, toDate: string, accountId?: string) {
  const { data } = await apiClient.get<AccountLedgerDto>('/reports/account-ledger', { params: { fromDate, toDate, ...(accountId ? { accountId } : {}) } });
  return data;
}

export async function getPartyLedger(fromDate: string, toDate: string, partyId?: string) {
  const { data } = await apiClient.get<PartyLedgerDto>('/reports/party-ledger', { params: { fromDate, toDate, ...(partyId ? { partyId } : {}) } });
  return data;
}

export async function getDebtorsCreditors(asOfDate: string) {
  const { data } = await apiClient.get<DebtorsCreditorsDto>('/reports/debtors-creditors', { params: { asOfDate } });
  return data;
}

export async function getBalanceConfirmation(asOfDate: string, customers: boolean, suppliers: boolean, balanceFilter: string, partyIds?: string[]) {
  const { data } = await apiClient.get<BalanceConfirmationDto>('/reports/balance-confirmation', {
    params: { asOfDate, customers, suppliers, balanceFilter, ...(partyIds && partyIds.length ? { partyIds: partyIds.join(',') } : {}) },
  });
  return data;
}

export async function getBalanceConfirmationDetail(asOfDate: string, partyId: string) {
  const { data } = await apiClient.get<BalanceConfirmationDetailDto>(`/reports/balance-confirmation/${partyId}`, { params: { asOfDate } });
  return data;
}

export async function getBankReconciliation(asOfDate: string) {
  const { data } = await apiClient.get<BankReconciliationDto>('/reports/bank-reconciliation', { params: { asOfDate } });
  return data;
}

export async function getPayrollSheet(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<PayrollSheetDto>('/reports/payroll-sheet', { params: { fromDate, toDate } });
  return data;
}

export async function getAttendanceRegister(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<AttendanceRegisterDto>('/reports/attendance-register', { params: { fromDate, toDate } });
  return data;
}

export async function getAdvancesReport(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<AdvancesReportDto>('/reports/advances-report', { params: { fromDate, toDate } });
  return data;
}

export async function getTdsRegister(fromDate: string, toDate: string) {
  const { data } = await apiClient.get<TdsRegisterDto>('/reports/tds-register', { params: { fromDate, toDate } });
  return data;
}

export async function getAccountCurrentBalance(accountId: string) {
  const { data } = await apiClient.get<CurrentBalanceDto | null>(`/reports/current-balance/account/${accountId}`);
  return data;
}

export async function getPartyCurrentBalance(partyId: string) {
  const { data } = await apiClient.get<CurrentBalanceDto | null>(`/reports/current-balance/party/${partyId}`);
  return data;
}

/** The Day Book: one row per voucher (every voucher type) in the period,
 *  newest first. Pass a voucherType to narrow to one type. */
export async function getDayBook(fromDate: string, toDate: string, voucherType?: string) {
  const { data } = await apiClient.get<DayBookDto>('/reports/day-book', { params: { fromDate, toDate, voucherType } });
  return data;
}
