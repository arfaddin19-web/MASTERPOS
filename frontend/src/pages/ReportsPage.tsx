import { useEffect, useMemo, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { useParams, useNavigate, useLocation } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import * as XLSX from 'xlsx';
import { AppShell } from '../components/AppShell';
import { useAuth } from '../auth/AuthContext';
import {
  getAdvancesReport,
  getAttendanceRegister,
  getBalanceSheet,
  getBankBook,
  getCancelledKot,
  getCashBook,
  getDayBook,
  getJournalRegister,
  getKotHistory,
  getKotProductSearch,
  getKotTimeline,
  getMaterializedView,
  getPayrollSheet,
  getProfitLoss,
  getPurchaseBook,
  getPurchaseItemwise,
  getPurchaseReturn,
  getPurchaseSummary,
  getRecipeSourcing,
  getReorderSuggestions,
  getSalesBook,
  getSalesCollection,
  getSalesReturn,
  getSalesForecast,
  getSalesItemwise,
  getSalesProfitability,
  getSalesRanking,
  getStockValuation,
  getTdsRegister,
  getTrialBalance,
  getVatPurchase,
  getVatPurchaseReturn,
  getVatSalesRegister,
  getVatSalesReturn,
  getVatSummary,
  getAccountLedger,
  getPartyLedger,
  getDebtorsCreditors,
} from '../api/reports';
import { getAdjustment, getLedger, getOpeningStock, getSettlement, getStockSummary, getTransfer } from '../api/inventory';
import { getInvoice, getReturn } from '../api/purchase';
import { getOrder } from '../api/sales';
import { listAccounts } from '../api/accounting';
import { listParties, listProducts, listTables, listWarehouses } from '../api/masters';
import { listUsers } from '../api/auth-admin';
import { listAuditLog, listAuditLogChanges } from '../api/utility';
import { getCompanyProfile } from '../api/settings';
import { IS_CANTEEN } from '../lib/edition';
import type { ChartOfAccountDto, CompanyProfileDto, MaterializedViewRowDto, PartyDto, ProductDto, PurchaseBookRowDto, PurchaseItemwiseLineDto, ReportRowDto, SalesForecastDayDto, SalesItemwiseLineDto, SalesReturnReportDto, StockSummaryBreakdownDto, UserDto, VatPurchaseRegisterRowDto, VatPurchaseReturnRowDto, VatSalesRegisterRowDto, VatSalesReturnRowDto, WarehouseDto } from '../api/types';
import { formatDate, formatDateTime, formatRs, formatRsCompact, formatTime, todayIso } from '../lib/format';
import { fiscalLabelForIso, formatBsDateShort, fromBsDate, isoToBsStr } from '../lib/nepaliDate';

// ---------------------------------------------------------------------------
// Report catalog: a category list first, each expanding into its report
// options. Every report config carries its own filter needs and which data
// source (if any) it currently maps to. Reports without a backend yet are
// shown with their filters and a clear "queued" result after running.
// ---------------------------------------------------------------------------

type FilterKind = 'date-range' | 'as-of' | 'none';

interface ReportConfig {
  id: string;
  name: string;
  /** Which granularity options are meaningful to this report. */
  granularity?: ('Summary' | 'Detail')[];
  /** Which break-down dimensions apply, in display order. */
  breakdown?: string[];
  /** Layout orientations this report can render in (first entry is the default). */
  views?: ('Horizontal' | 'Vertical')[];
  /** Period control this report needs. */
  filter: FilterKind;
  /** Backed by a real endpoint? */
  source?: 'sales-itemwise' | 'purchase-summary' | 'vat-summary' | 'stock-valuation' | 'trial-balance' | 'profit-loss' | 'balance-sheet' | 'kot-history' | 'recipe-sourcing' | 'stock-summary' | 'stock-ledger' | 'reorder' | 'sales-collection' | 'sales-book' | 'sales-return' | 'sales-forecast' | 'materialized-view' | 'sales-profitability' | 'sales-ranking' | 'purchase-book' | 'purchase-itemwise' | 'purchase-return' | 'vat-purchase' | 'vat-sales-register' | 'vat-sales-return' | 'vat-purchase-return' | 'kot-cancelled' | 'kot-product-search' | 'kot-timeline' | 'journal' | 'day-book' | 'account-ledger' | 'party-ledger' | 'debtors-creditors' | 'cash-book' | 'bank-book' | 'payroll-sheet' | 'attendance' | 'advances' | 'tds' | 'audit-trail';
  /** Short hint shown under the report name. */
  hint?: string;
}

interface CategoryConfig {
  id: string;
  name: string;
  reports: ReportConfig[];
}

const CATALOG: CategoryConfig[] = [
  {
    id: 'sales',
    name: 'Sales',
    reports: [
      { id: 'sales-collection', name: 'Sales Collection', granularity: ['Summary', 'Detail'], breakdown: ['Payment Mode', 'Cashier'], filter: 'date-range', source: 'sales-collection', hint: 'Daily/period cash & mode-wise collections.' },
      { id: 'sales-book', name: 'Sales Book', granularity: ['Summary', 'Detail'], breakdown: ['Billwise', 'Customerwise'], filter: 'date-range', source: 'sales-book', hint: 'Full bill-wise sales register — Summary is one row per bill, Detail shows each bill with the items inside it.' },
      { id: 'sales-itemwise', name: 'Sales Itemwise', granularity: ['Summary', 'Detail'], breakdown: ['Itemwise', 'Billwise', 'Category', 'Customerwise'], filter: 'date-range', source: 'sales-itemwise', hint: 'Items sold — grouped by item, bill, category or customer, in detail or summary.' },
      { id: 'sales-profitability', name: 'Sales Profitability', granularity: ['Detail'], breakdown: ['Itemwise', 'Category', 'Customerwise', 'Billwise'], filter: 'date-range', source: 'sales-profitability', hint: 'Revenue vs. cost of goods to show gross margin.' },
      { id: 'sales-ranking', name: 'Top Sellers', granularity: ['Summary'], breakdown: ['Itemwise'], filter: 'date-range', source: 'sales-ranking', hint: 'Every item sold in the period, highest to lowest quantity.' },
      { id: 'sales-forecast', name: 'Sales Forecast', granularity: ['Summary'], breakdown: ['Daywise'], filter: 'date-range', source: 'sales-forecast', hint: 'Predicts the next 7 days from the weekday pattern and trend of the selected period.' },
      { id: 'sales-return', name: 'Sales Return', granularity: ['Summary', 'Detail'], breakdown: ['Billwise'], filter: 'date-range', source: 'sales-return', hint: 'Credit notes (sales returns) in the period — Summary is bill-wise, Detail adds the items returned on each bill.' },
    ],
  },
  {
    id: 'purchase',
    name: 'Purchase',
    reports: [
      { id: 'purchase-book', name: 'Purchase Book', granularity: ['Summary', 'Detail'], breakdown: ['Billwise', 'Supplierwise'], filter: 'date-range', source: 'purchase-book', hint: 'Full bill-wise purchase register; Detail drills into the items on each bill.' },
      { id: 'purchase-summary', name: 'Purchase Summary', granularity: ['Summary'], breakdown: ['Supplierwise', 'Category', 'Itemwise'], filter: 'date-range', source: 'purchase-summary', hint: 'Invoices, returns and net purchase.' },
      { id: 'purchase-itemwise', name: 'Purchase Itemwise', granularity: ['Summary', 'Detail'], breakdown: ['Itemwise', 'Billwise', 'Category', 'Supplierwise'], filter: 'date-range', source: 'purchase-itemwise', hint: 'Items bought — grouped by item, bill, category or supplier, in detail or summary.' },
      { id: 'purchase-return', name: 'Purchase Return', granularity: ['Summary', 'Detail'], breakdown: ['Billwise', 'Supplierwise', 'Itemwise'], filter: 'date-range', source: 'purchase-return', hint: 'Returns posted in the period; Detail shows which items were returned on each bill.' },
    ],
  },
  {
    id: 'vat',
    name: 'VAT Reports',
    reports: [
      { id: 'vat-sales', name: 'VAT Sales', granularity: ['Detail'], breakdown: ['Billwise', 'Customerwise'], filter: 'date-range', source: 'vat-sales-register', hint: 'IRD VAT Sales Register: item-wise bill lines, each split into taxable (value / 1.13) + VAT; PAN bills under non-taxable; export columns reserved.' },
      { id: 'vat-purchase', name: 'VAT Purchase', granularity: ['Detail'], breakdown: ['Billwise', 'Supplierwise'], filter: 'date-range', source: 'vat-purchase', hint: 'IRD VAT Purchase Register: item-wise purchase bill lines, each split into taxable (net) + input VAT; PAN bills under non-taxable; export columns reserved.' },
      { id: 'vat-sales-return', name: 'VAT Sales Return', granularity: ['Detail'], breakdown: ['Billwise', 'Customerwise'], filter: 'date-range', source: 'vat-sales-return', hint: 'Item-wise IRD VAT sales register for credit notes: each returned line split into taxable (value / 1.13) + VAT; PAN bills under non-taxable, exports columns reserved.' },
      { id: 'vat-purchase-return', name: 'VAT Purchase Return', granularity: ['Detail'], breakdown: ['Billwise', 'Supplierwise'], filter: 'date-range', source: 'vat-purchase-return', hint: 'IRD VAT Purchase Return Register: item-wise debit note lines, each split into taxable (net) + input VAT offset; PAN bills under non-taxable; export columns reserved.' },
      { id: 'tax-register', name: 'Tax (TDS) Register', granularity: ['Detail'], breakdown: ['Employee'], filter: 'date-range', source: 'tds', hint: 'TDS deducted per employee (payroll).' },
      { id: 'materialized-view', name: 'Materialized View', granularity: ['Detail'], breakdown: ['Billwise', 'Customerwise'], filter: 'date-range', source: 'materialized-view', hint: 'IRD-style bill-wise sales register — one row per bill, tax-office export columns.' },
      { id: 'audit-trail', name: 'Audit Trail', granularity: ['Detail'], breakdown: ['Entity', 'User'], filter: 'date-range', source: 'audit-trail', hint: 'Every business-significant action logged: who changed what, when — the compliance trail behind VAT sales & purchase vouchers.' },
    ],
  },
  {
    id: 'kot',
    name: 'KOT',
    reports: [
      { id: 'kot-history', name: 'KOT History', granularity: ['Detail'], breakdown: ['Station', 'Table', 'User'], filter: 'date-range', source: 'kot-history', hint: 'Every KOT printed, per station, table or the user who took the order.' },
      { id: 'kot-cancelled', name: 'Cancelled KOT', granularity: ['Detail'], breakdown: ['Table', 'User'], filter: 'date-range', source: 'kot-cancelled', hint: 'Cancelled orders & reasons, filtered by table or the user who took the order.' },
    { id: 'kot-product', name: 'KOT Product Search', granularity: ['Detail'], breakdown: ['All'], filter: 'date-range', source: 'kot-product-search', hint: 'Find every KOT that had a given product between two dates — pick the product in Filters.' },
    { id: 'kot-timeline', name: 'KOT Timeline', granularity: ['Detail'], breakdown: ['Table', 'User', 'Station'], filter: 'date-range', source: 'kot-timeline', hint: 'Full life of each KOT: punched items, who printed, transfers, splits, merges, payments, bill close or cancel.' },
    ],
  },
  {
    id: 'accounts',
    name: 'Accounts',
    reports: [
      { id: 'ledger', name: 'Ledger Report', granularity: ['Summary', 'Detail'], breakdown: ['Accountwise'], filter: 'date-range', source: 'account-ledger', hint: 'Summary shows each account\'s opening, movement and closing balance; Detail adds every posted entry with its sub-ledger.' },
      { id: 'party-ledger', name: 'Party Ledger', granularity: ['Detail'], breakdown: ['Partywise'], filter: 'date-range', source: 'party-ledger', hint: 'One party\'s full ledger: opening balances, purchase invoices & returns, receipts and payments, with running balance.' },
      { id: 'debtors-creditors', name: 'Debtors & Creditors', granularity: ['Summary'], breakdown: ['Partywise', 'Group'], filter: 'as-of', source: 'debtors-creditors', hint: 'Who owes you (debtors) and who you owe (creditors) at a date, with age.' },
      { id: 'trial-balance', name: 'Trial Balance', granularity: ['Summary'], breakdown: ['Accountwise', 'Group'], filter: 'as-of', source: 'trial-balance', hint: 'Debit vs. credit for all accounts.' },
      { id: 'profit-loss', name: 'Profit & Loss', granularity: ['Detail'], breakdown: ['Accountwise', 'Group'], views: ['Vertical', 'Horizontal'], filter: 'date-range', source: 'profit-loss', hint: 'Income, expenses and net result — vertical statement or horizontal T-format.' },
      { id: 'balance-sheet', name: 'Balance Sheet', granularity: ['Summary'], breakdown: ['Accountwise', 'Group'], views: ['Vertical', 'Horizontal'], filter: 'as-of', source: 'balance-sheet', hint: 'Assets, liabilities and equity at a date — vertical statement or horizontal T-format.' },
      { id: 'journal', name: 'Journal Register', granularity: ['Detail'], breakdown: ['Voucherwise'], filter: 'date-range', source: 'journal', hint: 'All journal entries in the period.' },
      { id: 'day-book', name: 'Day Book', granularity: ['Detail'], breakdown: ['Voucherwise'], filter: 'date-range', source: 'day-book', hint: 'One row per voucher of every type — sales, purchases, payments, receipts, credit/debit notes, contra — the day as a bookkeeper reads it.' },
      { id: 'cash-book', name: 'Cash Book', granularity: ['Detail'], breakdown: ['Voucherwise'], filter: 'date-range', source: 'cash-book', hint: 'All cash receipts & payments.' },
      { id: 'bank-book', name: 'Bank Book', granularity: ['Detail'], breakdown: ['Voucherwise'], filter: 'date-range', source: 'bank-book', hint: 'All bank receipts & payments.' },
    ],
  },
  {
    id: 'inventory',
    name: 'Inventory',
    reports: [
      { id: 'stock-summary', name: 'Stock Summary', granularity: ['Summary', 'Detail'], filter: 'date-range', source: 'stock-summary', hint: 'Opening, in/out and closing stock per item with rate & value.' },
      { id: 'stock-ledger', name: 'Stock Ledger', granularity: ['Detail'], breakdown: ['Itemwise', 'Warehousewise'], filter: 'date-range', source: 'stock-ledger', hint: 'In/out movement & running balance per item.' },
      { id: 'stock-valuation', name: 'Stock Valuation', granularity: ['Summary', 'Detail'], breakdown: ['Itemwise', 'Category', 'Warehousewise'], filter: 'none', source: 'stock-valuation', hint: 'Total value of stock on hand.' },
      { id: 'bom-recipe', name: 'BOM / Recipe', granularity: ['Detail'], breakdown: ['Itemwise'], filter: 'none', source: 'recipe-sourcing', hint: 'Recipe unit cost and ingredient sourcing.' },
      { id: 'reorder', name: 'Reorder', granularity: ['Summary'], breakdown: ['Itemwise'], filter: 'none', source: 'reorder', hint: 'Items below their reorder level.' },
    ],
  },
  {
    id: 'payroll',
    name: 'Payroll',
    reports: [
      { id: 'payroll-sheet', name: 'Payroll Sheet', granularity: ['Detail'], breakdown: ['Employee', 'Branch'], filter: 'date-range', source: 'payroll-sheet', hint: 'Per-employee earnings & deductions.' },
      { id: 'attendance', name: 'Attendance Register', granularity: ['Summary', 'Detail'], breakdown: ['Employee', 'Branch', 'Daywise'], filter: 'date-range', source: 'attendance', hint: 'Present / absent / overtime summary.' },
      { id: 'advances', name: 'Advances Report', granularity: ['Detail'], breakdown: ['Employee'], filter: 'date-range', source: 'advances', hint: 'Advance given and recovered.' },
    ],
  },
];

function categoryLabel(id: string): string {
  return CATALOG.find((c) => c.id === id)?.name ?? id;
}

function reportById(id: string): { category: CategoryConfig; report: ReportConfig } | null {
  for (const c of CATALOG) {
    const r = c.reports.find((x) => x.id === id);
    if (r) return { category: c, report: r };
  }
  return null;
}

// ---------------------------------------------------------------------------
// Filter model (shared by every report). AD dates are authoritative; the BS
// column mirrors them so a user can type either and the other follows.
// ---------------------------------------------------------------------------

interface ReportFilters {
  from: string;
  to: string;
  asOf: string;
  granularity: 'Summary' | 'Detail';
  breakdown: string;
  view: 'Horizontal' | 'Vertical';
  customer?: string;
  supplier?: string;
  station?: string;
  table?: string;
  cashier?: string;
  productId?: string;
  accountId?: string;
  accountIds?: string[];
  accountMode?: 'all' | 'single' | 'multi';
  partyId?: string;
  warehouseId?: string;
  dcType?: 'all' | 'debtors' | 'creditors';
  entityType?: string;
  includeCreditNotes?: boolean;
}

function defaultFilters(report: ReportConfig): ReportFilters {
  return {
    from: todayIso(),
    to: todayIso(),
    asOf: todayIso(),
    granularity: report.granularity?.[0] ?? 'Summary',
    breakdown: report.breakdown?.[0] ?? 'Itemwise',
    view: report.views?.[0] ?? 'Vertical',
  };
}

// ---------------------------------------------------------------------------
// Components
// ---------------------------------------------------------------------------

interface TCell {
  t: string;
  right?: boolean;
  strong?: boolean;
  danger?: boolean;
  onClick?: () => void;
}

function DataTable({ cols, groupCols, rows, footer, stickyLast, stickyHead }: { cols: { label: string; right?: boolean }[]; groupCols?: { label: string; span: number }[]; rows: TCell[][]; footer?: TCell[]; stickyLast?: boolean; stickyHead?: boolean }) {
  return (
    <div className={`scroll-x${stickyLast ? ' sticky-last' : ''}${stickyHead ? ' sticky-head' : ''}`}>
      <table>
        <thead>
          {groupCols && (
            <tr>
              {groupCols.map((g, i) => (
                <th key={i} colSpan={g.span}>{g.label}</th>
              ))}
            </tr>
          )}
          <tr>{cols.map((c, i) => <th key={i} style={c.right ? { textAlign: 'right' } : undefined}>{c.label}</th>)}</tr>
        </thead>
        <tbody>
          {rows.map((cells, i) => (
            <tr key={i}>
              {cells.map((c, j) => (
                // A cell follows its COLUMN's alignment, not just its own flag:
                // totals are built with ts() (bold, no `right`), so under a
                // right-aligned amount column they were rendering left-aligned
                // — the bill total sat at the column's left edge instead of
                // under the amounts ("Rs. 380.00 must be exactly below the
                // Rs. 200.00s"). One rule here fixes every report table.
                <td key={j} style={{ textAlign: (c.right || cols[j]?.right) ? 'right' : undefined, color: c.strong ? 'var(--text)' : c.danger ? 'var(--danger)' : undefined }}>
                  {c.onClick ? (
                    <button type="button" className="table-link" onClick={c.onClick}><span className={c.right ? 'tabular' : undefined}>{c.t}</span></button>
                  ) : (
                    <span className={c.right ? 'tabular' : undefined}>{c.t}</span>
                  )}
                </td>
              ))}
            </tr>
          ))}
          {rows.length === 0 && <tr><td colSpan={cols.length} className="muted" style={{ textAlign: 'center', padding: 30 }}>Nothing to show.</td></tr>}
        </tbody>
        {footer && (
          <tfoot>
            <tr>
              {footer.map((c, j) => (
                <td key={j} style={{ textAlign: (c.right || cols[j]?.right) ? 'right' : undefined, color: c.strong ? 'var(--text)' : c.danger ? 'var(--danger)' : undefined }}>
                  <span className={c.right ? 'tabular' : undefined}>{c.t}</span>
                </td>
              ))}
            </tr>
          </tfoot>
        )}
      </table>
    </div>
  );
}

function t(s: string): TCell { return { t: s }; }
function tr(s: string): TCell { return { t: s, right: true }; }
function ts(s: string, onClick?: () => void): TCell { return { t: s, strong: true, onClick }; }
function tsr(s: string): TCell { return { t: s, strong: true, right: true }; }
function bal(s: number): string { return formatRs(Math.abs(s)) + (s < 0 ? ' Cr' : ' Dr'); }
function q(s: number): string { return s.toLocaleString('en-IN', { maximumFractionDigits: 2 }); }

const STOCK_REF_LABELS: Record<string, string> = {
  PurchaseInvoice: 'Purchase',
  PurchaseReturn: 'Purchase Return',
  Order: 'Sales',
  SalesReturn: 'Sales Return',
  Adjustment: 'Adjustment',
  TransferIn: 'Transfer In',
  TransferOut: 'Transfer Out',
  OpeningStock: 'Opening Stock',
  Settlement: 'Stock Settlement',
};
function stockRefLabel(ref: string): string { return STOCK_REF_LABELS[ref] ?? ref; }

const VOUCHER_TYPE_LABELS: Record<string, string> = {
  Journal: 'Journal',
  Sales: 'Sales',
  Purchase: 'Purchase',
  Receipt: 'Receipt',
  Payment: 'Payment',
  Payout: 'Payout',
  DebitNote: 'Debit Note',
  CreditNote: 'Credit Note',
  Payroll: 'Payroll',
  Advance: 'Advance',
  Cheque: 'Cheque',
  Reversal: 'Reversal',
};
function voucherTypeLabel(vt: string | null | undefined): string {
  if (!vt) return '—';
  return VOUCHER_TYPE_LABELS[vt] ?? vt;
}

const SS_COLS: { ref: string; label: string; side: 'in' | 'out' }[] = [
  { ref: 'PurchaseInvoice', label: 'Purchase In', side: 'in' },
  { ref: 'SalesReturn', label: 'Sales Return In', side: 'in' },
  { ref: 'Adjustment', label: 'Adjustment In', side: 'in' },
  { ref: 'TransferIn', label: 'Transfer In', side: 'in' },
  { ref: 'OpeningStock', label: 'Opening Stock', side: 'in' },
  { ref: 'Order', label: 'Sales Out', side: 'out' },
  { ref: 'PurchaseReturn', label: 'Purchase Return Out', side: 'out' },
  { ref: 'Adjustment', label: 'Adjustment Out', side: 'out' },
  { ref: 'TransferOut', label: 'Transfer Out', side: 'out' },
  { ref: 'Settlement', label: 'Settlement Out', side: 'out' },
];
function ssVal(b: StockSummaryBreakdownDto[], ref: string, side: 'in' | 'out') {
  const f = b.find((x) => x.referenceType === ref);
  const v = f ? (side === 'in' ? f.quantityIn : f.quantityOut) : 0;
  return v;
}

/** Which unit a Stock Summary row is shown in under its item's own unit
 *  switch, plus the factor that converts the ledger's stored base-unit
 *  quantities into it. The ledger always stores base units, so a row shown
 *  in a bulk unit divides its quantities by the factor and multiplies its
 *  rate by it — the rupee amount never moves. A product that doesn't offer
 *  the requested unit simply stays in its own base unit, and the returned
 *  `unitId` is always one that product actually has (so the dropdown's
 *  value can never point at a missing option). */
function ssUnitFor(product: ProductDto | undefined, selectedUnitId: string): { unitId: string; name: string; factor: number } {
  if (!product) return { unitId: '', name: '', factor: 1 };
  if (selectedUnitId && product.unitId !== selectedUnitId) {
    const conv = (product.unitConversions ?? []).find((c) => c.unitId === selectedUnitId);
    if (conv && conv.factor > 0) return { unitId: conv.unitId, name: conv.unitName, factor: conv.factor };
  }
  return { unitId: product.unitId, name: product.unitName, factor: 1 };
}

/** Group-hierarchical statement rows (the view accountants trained on Tally
 *  expect): the group carries its subtree roll-up on its own line and its
 *  ledgers are indented underneath. Group rows are bold + tinted so a
 *  subtotal can never be mistaken for a ledger, and each amount is the
 *  subtree total — summing a group together with its children would double
 *  count, which is why totals keep coming from the flat lines. */
function groupRowsHtml(rows: ReportRowDto[] | undefined, negate = false) {
  return (rows ?? []).map((r) => (
    <tr
      key={`${r.isGroup ? 'g' : 'l'}-${r.accountId ?? r.name}-${r.level}`}
      style={r.isGroup ? { fontWeight: 600, background: 'var(--surface2)' } : undefined}
    >
      <td style={{ paddingLeft: 8 + r.level * 16 }}>
        {r.level > 0 && <span style={{ color: 'var(--text-faint)', marginRight: 6 }}>·</span>}
        {r.name}
      </td>
      <td className="tabular" style={{ textAlign: 'right', fontWeight: r.isGroup ? 600 : 400 }}>
        {negate ? '– ' : ''}{formatRs(r.amount)}
      </td>
    </tr>
  ));
}

/** The same hierarchy as div rows, for the vertical Profit & Loss layout. */
function groupRowsDivs(rows: ReportRowDto[] | undefined, negate = false) {
  return (rows ?? []).map((r) => (
    <div
      className="pl-row"
      key={`${r.isGroup ? 'g' : 'l'}-${r.accountId ?? r.name}-${r.level}`}
      style={r.isGroup ? { fontWeight: 600 } : undefined}
    >
      <span style={{ paddingLeft: r.level * 16 }}>
        {r.level > 0 && <span style={{ color: 'var(--text-faint)', marginRight: 6 }}>·</span>}
        {r.name}
      </span>
      <span className="tabular">{negate ? '– ' : ''}{formatRs(r.amount)}</span>
    </div>
  ));
}

/** Account-wise (FLAT) statement rows — one ledger per line, no hierarchy.
 *  This is what the Accountwise breakdown selects; the Group breakdown renders
 *  the rolled-up hierarchy above (groupRows*). ProfitLossLineDto and
 *  BalanceSheetLineDto share this shape, so one helper serves both reports —
 *  the filter used to be decorative because only the grouped rows were ever
 *  rendered, which is why Accountwise and Group looked identical. */
type FlatStatementLine = { accountId: string; accountName: string; amount: number };

function flatLinesHtml(lines: FlatStatementLine[] | undefined, negate = false) {
  return (lines ?? []).map((l) => (
    <tr key={l.accountId}>
      <td style={{ paddingLeft: 8 }}>{l.accountName}</td>
      <td className="tabular" style={{ textAlign: 'right' }}>{negate ? '– ' : ''}{formatRs(l.amount)}</td>
    </tr>
  ));
}

function flatLinesDivs(lines: FlatStatementLine[] | undefined, negate = false) {
  return (lines ?? []).map((l) => (
    <div className="pl-row" key={l.accountId}>
      <span>{l.accountName}</span>
      <span className="tabular">{negate ? '– ' : ''}{formatRs(l.amount)}</span>
    </div>
  ));
}

// ---------------------------------------------------------------------------
// Voucher drill-down: clicking a voucher in the Stock Ledger opens a detail
// modal. Each reference type is fetched by id and normalized to one shape.
// ---------------------------------------------------------------------------

interface LedgerVoucherLine {
  productId?: string;
  productName: string;
  unitName?: string | null;
  quantity?: number;
  rate?: number;
  amount?: number;
  systemQty?: number;
  countedQty?: number;
  variance?: number;
}

interface LedgerVoucherView {
  title: string;
  status: string;
  number: string;
  dateAd: string;
  dateBs?: string | null;
  partyLabel: string;
  partyValue: string;
  type: 'Adjustment' | 'Generic';
  meta: { label: string; value: string }[];
  lines: LedgerVoucherLine[];
  totals: { label: string; value: string }[];
  note?: string | null;
}

async function fetchLedgerVoucher(type: string, id: string): Promise<LedgerVoucherView> {
  switch (type) {
    case 'PurchaseInvoice': {
      const d = await getInvoice(id);
      return {
        title: 'Purchase Invoice',
        status: d.status,
        type: 'Generic',
        number: d.invoiceNumber,
        dateAd: d.invoiceDate,
        dateBs: d.invoiceDateBs,
        partyLabel: 'Supplier',
        partyValue: d.supplierName,
        meta: [
          { label: 'Bill Type', value: d.billType },
          { label: 'Supplier Ref No.', value: d.supplierReferenceNo ?? '—' },
          { label: 'Payment Terms', value: d.paymentTerms ?? '—' },
        ],
        lines: d.lines.map((l) => ({ productId: l.productId, productName: l.productName, unitName: l.unitName, quantity: l.quantity, rate: l.rate, amount: l.lineAmount })),
        totals: [
          { label: 'Sub Total', value: formatRs(d.subTotalAmount) },
          ...(d.discountAmount ? [{ label: 'Discount', value: '-' + formatRs(d.discountAmount) }] : []),
          ...(d.vatAmount ? [{ label: 'VAT', value: formatRs(d.vatAmount) }] : []),
          ...(d.roundOffAmount ? [{ label: 'Round Off', value: formatRs(d.roundOffAmount) }] : []),
          { label: 'Grand Total', value: formatRs(d.grandTotalAmount) },
          { label: 'Amount Paid', value: formatRs(d.amountPaid) },
          { label: 'Balance', value: formatRs(d.amountRemaining) },
        ],
        note: d.narration,
      };
    }
    case 'PurchaseReturn': {
      const d = await getReturn(id);
      return {
        title: 'Purchase Return',
        status: d.status,
        type: 'Generic',
        number: d.returnNumber,
        dateAd: d.returnDate,
        dateBs: d.returnDateBs,
        partyLabel: 'Supplier',
        partyValue: d.supplierName,
        meta: [
          { label: 'Bill Type', value: d.billType },
          { label: 'Ref Invoice', value: d.refInvoiceNumber ?? '—' },
        ],
        lines: d.lines.map((l) => ({ productId: l.productId, productName: l.productName, unitName: l.unitName, quantity: l.quantity, rate: l.rate, amount: l.lineAmount })),
        totals: [
          { label: 'Sub Total', value: formatRs(d.subTotalAmount) },
          ...(d.discountAmount ? [{ label: 'Discount', value: '-' + formatRs(d.discountAmount) }] : []),
          ...(d.vatAmount ? [{ label: 'VAT', value: formatRs(d.vatAmount) }] : []),
          ...(d.roundOffAmount ? [{ label: 'Round Off', value: formatRs(d.roundOffAmount) }] : []),
          { label: 'Grand Total', value: formatRs(d.grandTotalAmount) },
        ],
        note: d.narration,
      };
    }
    case 'Order': {
      const d = await getOrder(id);
      return {
        title: 'Sales Order',
        status: d.status,
        type: 'Generic',
        number: d.orderNumber,
        dateAd: d.closedAtUtc ?? d.openedAtUtc,
        dateBs: null,
        partyLabel: 'Customer',
        partyValue: d.customerName ?? 'Walk-in Customer',
        meta: [
          { label: 'Order Type', value: d.orderType },
          { label: 'Table', value: d.tableNumber ?? '—' },
          { label: 'Bill No.', value: d.billNo ?? '—' },
          { label: 'Terminal', value: d.terminalName ?? '—' },
        ],
        lines: d.lines.map((l) => ({ productId: l.productId, productName: l.productName, quantity: l.quantity, rate: l.unitPrice, amount: l.lineTotalAmount })),
        totals: [
          { label: 'Sub Total', value: formatRs(d.subTotalAmount) },
          ...(d.discountAmount ? [{ label: 'Discount', value: '-' + formatRs(d.discountAmount) }] : []),
          ...(d.vatAmount ? [{ label: 'VAT', value: formatRs(d.vatAmount) }] : []),
          ...(d.roundOffAmount ? [{ label: 'Round Off', value: formatRs(d.roundOffAmount) }] : []),
          { label: 'Grand Total', value: formatRs(d.grandTotalAmount) },
          { label: 'Paid', value: formatRs(d.amountPaid) },
          ...(d.amountRemaining ? [{ label: 'Remaining', value: formatRs(d.amountRemaining) }] : []),
        ],
        note: d.note || (d.tableNumber ? `Table ${d.tableNumber}` : null),
      };
    }
    case 'Adjustment': {
      const d = await getAdjustment(id);
      return {
        title: 'Stock Adjustment',
        status: d.status,
        type: 'Adjustment',
        number: d.adjustmentNumber,
        dateAd: d.adjustmentDate,
        dateBs: d.adjustmentDateBs,
        partyLabel: 'Warehouse',
        partyValue: d.warehouseName,
        meta: [],
        lines: d.lines.map((l) => ({ productId: l.productId, productName: l.productName, systemQty: l.systemQuantity, countedQty: l.countedQuantity, variance: l.variance })),
        totals: [
          { label: 'Items Adjusted', value: String(d.lines.length) },
          { label: 'Net Variance', value: d.lines.reduce((s, l) => s + l.variance, 0).toLocaleString('en-IN', { maximumFractionDigits: 2 }) },
        ],
        note: d.narration,
      };
    }
    case 'TransferIn':
    case 'TransferOut': {
      const d = await getTransfer(id);
      return {
        title: 'Stock Transfer',
        status: d.status,
        type: 'Generic',
        number: d.transferNumber,
        dateAd: d.transferDate,
        dateBs: d.transferDateBs,
        partyLabel: 'Route',
        partyValue: `${d.fromWarehouseName} → ${d.toWarehouseName}`,
        meta: [
          { label: 'From', value: d.fromWarehouseName },
          { label: 'To', value: d.toWarehouseName },
          { label: 'Type', value: type === 'TransferIn' ? 'Received In' : 'Sent Out' },
        ],
        lines: d.lines.map((l) => ({ productId: l.productId, productName: l.productName, unitName: l.unitName, quantity: l.quantity })),
        totals: [
          { label: 'Total Items', value: String(d.lines.length) },
          { label: 'Total Qty', value: d.lines.reduce((s, l) => s + l.quantity, 0).toLocaleString('en-IN', { maximumFractionDigits: 2 }) },
        ],
        note: d.narration,
      };
    }
    case 'OpeningStock': {
      const d = await getOpeningStock(id);
      return {
        title: 'Opening Stock Voucher',
        status: d.status,
        type: 'Generic',
        number: d.voucherNumber,
        dateAd: d.openingDate,
        dateBs: d.openingDateBs,
        partyLabel: 'Warehouse',
        partyValue: d.warehouseName,
        meta: [],
        lines: d.lines.map((l) => ({ productId: l.productId, productName: l.productName, quantity: l.quantity, rate: l.unitCost, amount: Math.round(l.quantity * l.unitCost * 100) / 100 })),
        totals: [{ label: 'Total Value', value: formatRs(d.totalValue) }],
        note: d.narration,
      };
    }
    case 'Settlement': {
      const d = await getSettlement(id);
      return {
        title: 'Stock Settlement',
        status: d.status,
        // A write-off is a quantity variance, so reuse the System/Counted/
        // Variance rendering rather than the Qty/Rate/Amount one: a settlement
        // line carries no price, and "Counted" here is what is left after the
        // write-off, so the variance IS the write-off (negative).
        type: 'Adjustment',
        number: d.settlementNumber,
        dateAd: d.settlementDate,
        dateBs: d.settlementDateBs,
        partyLabel: 'Warehouse',
        partyValue: d.warehouseName,
        meta: [
          { label: 'Reason', value: d.reason ?? '—' },
          { label: 'Items Written Off', value: String(d.lines.length) },
        ],
        lines: d.lines.map((l) => ({
          productId: l.productId,
          productName: l.productName,
          systemQty: l.systemQuantity,
          countedQty: l.remainingQuantity,
          variance: -l.writeOffQuantity,
        })),
        totals: [
          { label: 'Total Written Off', value: d.lines.reduce((s, l) => s + l.writeOffQuantity, 0).toLocaleString('en-IN', { maximumFractionDigits: 2 }) },
        ],
        note: d.narration,
      };
    }
    default:
      throw new Error('Unknown voucher type');
  }
}

function voucherStatusClass(status: string): string {
  if (status === 'Posted' || status === 'Completed') return 'badge-success';
  if (status === 'Cancelled') return 'badge-danger';
  return 'badge-neutral';
}

// ---------------------------------------------------------------------------
// Excel export. Reads the already-rendered output area so every report
// (statements, single tables, multi-section reports) exports exactly what the
// user sees — as a genuine .xlsx workbook (no format-mismatch warnings).
// ---------------------------------------------------------------------------

type XRow = (string | number)[];

// Amount cells in report tables are rendered as "Rs. 1,234.50" (or the
// older "�??" dash forms). For the Excel download we convert plain money
// cells to numeric values so they are calculable — only row totals (tfoot)
// and summary lines keep the Rs. text.
const RS_MONEY_RE = /^[–\\-]?\s?Rs\.\s?[–\\-]?\s?([\d,]+(?:\.\d+)?)$/;
function moneyToNumber(text: string): number | null {
  const m = text.match(RS_MONEY_RE);
  if (!m) return null;
  const t = text.trim();
  const neg = t.startsWith('–') || t.startsWith('-') || t.includes('Rs. -') || t.includes('Rs. –');
  return (neg ? -1 : 1) * Number(m[1].replace(/,/g, ''));
}

function excelAoa(root: HTMLElement, boldCells: [number, number][]): XRow[] {
  const out: XRow[] = [];
  let r = 0;
  const boldAll = (n: number) => {
    for (let c = 0; c < n; c++) boldCells.push([r, c]);
  };
  const walk = (el: Element) => {
    for (const child of Array.from(el.children)) {
      const c = (child as HTMLElement).classList ?? [];
      if (c.contains('r-report-head') || c.contains('page-sub') || c.contains('empty-state') || c.contains('pending-state')) continue;
      if (c.contains('pl-section')) {
        walk(child);
        continue;
      }
      if (c.contains('pl-label')) {
        out.push([(child.textContent ?? '').trim()]);
        boldAll(1);
        r += 1;
      } else if (c.contains('pl-row')) {
        out.push(Array.from(child.children).map((cell) => (cell.textContent ?? '').trim()));
        boldCells.push([r, 0]);
        r += 1;
      } else if (child.tagName === 'TABLE') {
        const ths = Array.from(child.querySelectorAll('thead th')).map((h) => (h.textContent ?? '').trim());
        if (ths.length) {
          out.push(ths);
          boldAll(ths.length);
          r += 1;
        }
        for (const tr of Array.from(child.querySelectorAll('tbody tr'))) {
          out.push(
            Array.from(tr.children).map((cell) => {
              // A Unit cell may hold a <select> (Stock Summary's per-item unit
              // switch). textContent would concatenate every option label
              // ("GmkgPktBundle"), so read the SELECTED option instead.
              const sel = cell.querySelector('select');
              const text = (sel instanceof HTMLSelectElement
                ? (sel.options[sel.selectedIndex]?.text ?? '')
                : (cell.textContent ?? '')).trim();
              const n = moneyToNumber(text);
              return n !== null ? n : text;
            }),
          );
          r += 1;
        }
        const foot = child.querySelector('tfoot');
        if (foot) {
          for (const tr of Array.from(foot.querySelectorAll('tr'))) {
            out.push(Array.from(tr.children).map((cell) => (cell.textContent ?? '').trim()));
            boldAll(Array.from(tr.children).length);
            r += 1;
          }
        }
      } else if (child instanceof HTMLElement && child.querySelector('table, .pl-row, .pl-label, .pl-section')) {
        walk(child);
      }
    }
  };
  walk(root);
  return out;
}

function exportReportAsExcel(headLines: string[], root: HTMLElement | null, period?: PeriodSpan[]) {
  if (!root) return;
  const boldCells: [number, number][] = [];
  const data: XRow[] = [];
  for (const line of headLines) {
    boldCells.push([data.length, 0]);
    data.push([line]);
  }
  if (period && period.length > 0) {
    data.push([period.map((s) => s.text).join('')]);
  }
  data.push([]);
  data.push(...excelAoa(root, boldCells));

  const ws = XLSX.utils.aoa_to_sheet(data);
  for (const [row, col] of boldCells) {
    const cell = ws[XLSX.utils.encode_cell({ r: row, c: col })];
    if (cell) cell.s = { font: { bold: true } };
  }
  if (period && period.length > 0) {
    const periodCell = ws[XLSX.utils.encode_cell({ r: headLines.length, c: 0 })];
    if (periodCell) {
      periodCell.r = period.map((s) => ({ t: s.text, s: s.bold ? { font: { bold: true } } : {} }));
    }
  }
  const widths: { wch: number }[] = [];
  for (const row of data) {
    row.forEach((cell, i) => {
      const len = String(cell).length;
      if (!widths[i] || len > widths[i].wch) widths[i] = { wch: Math.min(len + 2, 40) };
    });
  }
  ws['!cols'] = widths;

  const wb = XLSX.utils.book_new();
  XLSX.utils.book_append_sheet(wb, ws, 'Report');
  const slug = (headLines[0] ?? 'report').replace(/[^a-z0-9]+/gi, '-').replace(/^-+|-+$/g, '') || 'report';
  XLSX.writeFile(wb, `${slug}.xlsx`);
}

// ---------------------------------------------------------------------------
// Report letterhead — company name/address/PAN on top, then the report title
// and the period it covers. Rendered inside the output area so it appears on
// screen, in the PDF (print) and is skipped by the Excel walker above (which
// writes its own header lines).
// ---------------------------------------------------------------------------

function companyHeaderLines(c?: CompanyProfileDto | null): string[] {
  if (!c) return [];
  const lines = [c.companyName];
  const addr = [c.branchName, c.address, c.city].filter(Boolean).join(', ');
  if (addr) lines.push(addr);
  if (c.phone) lines.push(`Tel: ${c.phone}`);
  const regNo = c.taxRegistrationType === 'Vat' ? c.vatRegistrationNumber : c.panNumber;
  const reg = regNo
    ? `${c.taxRegistrationType === 'Vat' ? 'VAT Reg No' : 'PAN No'}: ${regNo}`
    : '';
  if (reg) lines.push(reg);
  return lines;
}

// The period line is written in both AD and Nepali (BS) so it appears in the
// report heading and in Excel/PDF exports. Rendered only via props so the same
// string is reused everywhere.
type PeriodSpan = { text: string; bold?: boolean };

function dateSpan(iso: string): string {
  return `${formatDate(iso)} (${isoToBsStr(iso)} BS)`;
}

function periodSpans(report: ReportConfig, f: ReportFilters): PeriodSpan[] {
  if (report.filter === 'date-range') {
    return [
      { text: 'Report from ' },
      { text: dateSpan(f.from), bold: true },
      { text: ' to ' },
      { text: dateSpan(f.to), bold: true },
    ];
  }
  if (report.filter === 'as-of') {
    return [{ text: 'Report as of ' }, { text: dateSpan(f.asOf), bold: true }];
  }
  return [];
}

function ReportHeader({ company, name, period }: { company?: CompanyProfileDto | null; name: string; period: PeriodSpan[] }) {
  const addr = [company?.branchName, company?.address, company?.city].filter(Boolean).join(', ');
  const regNo = company?.taxRegistrationType === 'Vat' ? company?.vatRegistrationNumber : company?.panNumber;
  const reg = regNo
    ? `${company?.taxRegistrationType === 'Vat' ? 'VAT Reg No' : 'PAN No'}: ${regNo}`
    : null;
  return (
    <div className="r-report-head">
      <div className="r-head-brand">{company?.companyName ?? '\u00A0'}</div>
      {(addr || company?.phone || reg) && (
        <div className="r-head-meta">
          {addr && <span>{addr}</span>}
          {company?.phone && <span>Tel: {company.phone}</span>}
          {reg && <span>{reg}</span>}
        </div>
      )}
      <div className="r-head-title">{name}</div>
      {period.length > 0 && (
        <div className="r-head-period">
          {period.map((s, i) =>
            s.bold ? <b key={i}>{s.text}</b> : <span key={i}>{s.text}</span>,
          )}
        </div>
      )}
    </div>
  );
}

function CustomerFilter({ parties, value, onChange, placeholder = 'Search customer…', noun = 'customer' }: { parties: PartyDto[] | undefined; value: string; onChange: (v: string) => void; placeholder?: string; noun?: string }) {
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState(value);
  const inputRef = useRef<HTMLInputElement>(null);
  // Where the floating list sits. It is portalled to <body> with FIXED
  // coordinates: its natural home (.rf-customer, absolute) lives inside
  // .rfilter-pop, which is both overflow:auto AND transformed — so the list was
  // clipped away by the filter popup ("the customer list is hidden inside the
  // filter page" whenever breakdown = Customerwise/Supplierwise). Fixed
  // positioning escapes that clipping entirely.
  const [anchor, setAnchor] = useState<{ top: number; left: number; width: number } | null>(null);
  const LIST_H = 232; // list max-height 220 + the 5px gap + slack

  const measure = () => {
    const el = inputRef.current;
    if (!el) return;
    const r = el.getBoundingClientRect();
    // open upward when the list would fall past the viewport bottom
    const flip = r.bottom + LIST_H > window.innerHeight;
    setAnchor({ top: flip ? Math.max(8, r.top - LIST_H) : r.bottom + 5, left: r.left, width: r.width });
  };

  const openList = () => {
    measure();
    setOpen(true);
  };

  // Stay glued to the input while the filter popup (or the page) scrolls.
  useEffect(() => {
    if (!open) return;
    window.addEventListener('scroll', measure, true);
    window.addEventListener('resize', measure);
    return () => {
      window.removeEventListener('scroll', measure, true);
      window.removeEventListener('resize', measure);
    };
  }, [open]);

  if (query !== value) setQuery(value);

  const q = query.trim().toLowerCase();
  const filtered = (parties ?? [])
    .filter((p) => p.name.toLowerCase().includes(q))
    .slice(0, 80);

  return (
    <div className="rf-customer">
      <div className="rf-customer-input">
        <input
          ref={inputRef}
          className="input"
          type="text"
          placeholder={placeholder}
          value={query}
          onFocus={openList}
          onBlur={() => window.setTimeout(() => setOpen(false), 120)}
          onChange={(e) => {
            setQuery(e.target.value);
            onChange(e.target.value);
          }}
        />
        {value && (
          <button
            type="button"
            className="rf-customer-clear"
            aria-label={`Clear ${noun} filter`}
            onMouseDown={(e) => {
              e.preventDefault();
              openList();
              setQuery('');
              onChange('');
            }}
          >
            ✕
          </button>
        )}
      </div>
      {open && anchor &&
        createPortal(
          <div
            className="rf-customer-list"
            style={{ position: 'fixed', top: anchor.top, left: anchor.left, right: 'auto', width: anchor.width, zIndex: 700 }}
            onMouseDown={(e) => e.preventDefault()}
          >
            {parties == null && <div className="rf-customer-empty">Loading {noun}s…</div>}
            {parties != null && filtered.length === 0 && <div className="rf-customer-empty">No {noun}s found.</div>}
            {filtered.map((p) => (
              <button
                key={p.id}
                type="button"
                className="rf-customer-opt"
                onMouseDown={(e) => {
                  e.preventDefault();
                  onChange(p.name);
                  setQuery(p.name);
                  setOpen(false);
                }}
              >
                <span>{p.name}</span>
                {p.phone && <span className="rf-customer-phone">{p.phone}</span>}
              </button>
            ))}
          </div>,
          document.body,
        )}
    </div>
  );
}

function BsInput({ value, onAD }: { value: string; onAD: (ad: string) => void }) {
  const [text, setText] = useState(isoToBsStr(value));
  const [lastAD, setLastAD] = useState(value);

  if (value !== lastAD) {
    setText(isoToBsStr(value));
    setLastAD(value);
  }

  return (
    <input
      className="input"
      type="text"
      placeholder="2083/03/01"
      value={text}
      onChange={(e) => {
        const t = e.target.value;
        setText(t);
        const m = t.match(/^(\d{4})\/(\d{2})\/(\d{2})$/);
        if (m) {
          const ad = fromBsDate(Number(m[1]), Number(m[2]), Number(m[3]));
          if (ad) {
            onAD(ad);
            setLastAD(ad);
          }
        }
      }}
    />
  );
}

function ProductFilter({ products, value, onChange }: { products: ProductDto[] | undefined; value: string; onChange: (id: string, name: string) => void }) {
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState('');

  const q = query.trim().toLowerCase();
  const filtered = (products ?? [])
    .filter((p) => p.name.toLowerCase().includes(q) || (p.itemCode ?? '').toLowerCase().includes(q))
    .slice(0, 80);

  return (
    <div className="rf-customer">
      <div className="rf-customer-input">
        <input
          className="input"
          type="text"
          placeholder="Search product…"
          value={query}
          onFocus={() => setOpen(true)}
          onBlur={() => window.setTimeout(() => setOpen(false), 120)}
          onChange={(e) => {
            setQuery(e.target.value);
            if (!value) onChange('', '');
          }}
        />
        {value && (
          <button
            type="button"
            className="rf-customer-clear"
            aria-label="Clear product filter"
            onMouseDown={(e) => {
              e.preventDefault();
              setOpen(true);
              setQuery('');
              onChange('', '');
            }}
          >
            ✕
          </button>
        )}
      </div>
      {open && (
        <div className="rf-customer-list">
          {products == null && <div className="rf-customer-empty">Loading products…</div>}
          {products != null && filtered.length === 0 && <div className="rf-customer-empty">No products found.</div>}
          {filtered.map((p) => (
            <button
              key={p.id}
              type="button"
              className="rf-customer-opt"
              onMouseDown={(e) => {
                e.preventDefault();
                onChange(p.id, p.name);
                setQuery(p.name);
                setOpen(false);
              }}
            >
              <span>{p.name}</span>
              {p.itemCode && <span className="rf-customer-phone">{p.itemCode}</span>}
            </button>
          ))}
        </div>
      )}
    </div>
  );
}

function FilterPanel({
  report,
  f,
  set,
  onRun,
  onClose,
  running,
  parties,
  tables,
  users,
  products,
  accounts,
  warehouses,
}: {
  report: ReportConfig;
  f: ReportFilters;
  set: (patch: Partial<ReportFilters>) => void;
  onRun: () => void;
  onClose: () => void;
  running: boolean;
  parties: PartyDto[] | undefined;
  tables: { id: string; tableNumber: string }[] | undefined;
  users: UserDto[] | undefined;
  products: ProductDto[] | undefined;
  accounts: ChartOfAccountDto[] | undefined;
  warehouses: WarehouseDto[] | undefined;
}) {
  const renderDate = (label: string, ad: string, onAD: (v: string) => void) => (
    <div className="rfilter-card">
      <div className="rfilter-title">{label}</div>
      <div className="rfilter-fields">
        <label className="field">
          <span className="flabel">AD</span>
          <input className="input" type="date" value={ad} onChange={(e) => onAD(e.target.value)} />
        </label>
        <label className="field">
          <span className="flabel">BS</span>
          <BsInput value={ad} onAD={onAD} />
        </label>
      </div>
    </div>
  );

  return (
    <div className="rfilter-pop" onClick={(e) => e.stopPropagation()}>
      <div className="rfilter-pop-head">
        <div className="rfilter-pop-title">Filters</div>
        <button type="button" className="rfilter-pop-close" onClick={onClose} aria-label="Close filters">✕</button>
      </div>
      <div className="rfilter-grid">
        {report.filter === 'date-range' && renderDate('From', f.from, (v) => set({ from: v }))}
        {report.filter === 'date-range' && renderDate('To', f.to, (v) => set({ to: v }))}
        {report.filter === 'as-of' && renderDate('As of', f.asOf, (v) => set({ asOf: v }))}

        {/* Sales Book's own filter row: GRANULARITY on the left and GROUP BY on
            the right of the same line, "include credit notes" directly under
            granularity, and the customer picker directly under group by — so
            the two controls that decide the shape of the report sit together
            instead of being scattered across the auto-fit grid. This report's
            granularity / breakdown / credit-notes / customer controls are
            rendered here only; the shared blocks below are gated off for it. */}
        {report.source === 'sales-book' && (
          <div className="rfilter-salesbook">
            {report.granularity && report.granularity.length > 1 && (
              <label className="field rfilter-cell">
                <span className="flabel">Granularity</span>
                <select className="input" value={f.granularity} onChange={(e) => set({ granularity: e.target.value as 'Summary' | 'Detail' })}>
                  {report.granularity.map((g) => (
                    <option key={g}>{g}</option>
                  ))}
                </select>
              </label>
            )}
            {report.breakdown && (
              <label className="field rfilter-cell">
                <span className="flabel">Group by</span>
                <select className="input" value={f.breakdown} onChange={(e) => set({ breakdown: e.target.value })}>
                  {report.breakdown.map((b) => (
                    <option key={b}>{b}</option>
                  ))}
                </select>
              </label>
            )}
            <label className="rfilter-toggle">
              <input type="checkbox" checked={f.includeCreditNotes === true} onChange={(e) => set({ includeCreditNotes: e.target.checked })} />
              <span>Include credit notes</span>
            </label>
            {f.breakdown === 'Customerwise' && (
              <div className="rfilter-cell">
                <span className="flabel">Customer</span>
                <CustomerFilter parties={parties} value={f.customer ?? ''} onChange={(v) => set({ customer: v })} />
              </div>
            )}
          </div>
        )}

        {report.granularity && report.granularity.length > 1 && report.source !== 'sales-book' && (
          <label className="field rfilter-cell">
            <span className="flabel">Granularity</span>
            <select className="input" value={f.granularity} onChange={(e) => set({ granularity: e.target.value as 'Summary' | 'Detail' })}>
              {report.granularity.map((g) => (
                <option key={g}>{g}</option>
              ))}
            </select>
          </label>
        )}

        {report.views && report.views.length > 1 && (
          <label className="field rfilter-cell">
            <span className="flabel">View</span>
            <select className="input" value={f.view} onChange={(e) => set({ view: e.target.value as 'Horizontal' | 'Vertical' })}>
              {report.views.map((v) => (
                <option key={v}>{v}</option>
              ))}
            </select>
          </label>
        )}

        {report.breakdown && report.source !== 'sales-book' && (
          <label className="field rfilter-cell">
            <span className="flabel">Group by</span>
            <select className="input" value={f.breakdown} onChange={(e) => set({ breakdown: e.target.value })}>
              {report.breakdown.map((b) => (
                <option key={b}>{b}</option>
              ))}
            </select>
          </label>
        )}

        {f.breakdown === 'Customerwise' && report.source !== 'sales-book' && (
          <div className="rfilter-cell">
            <span className="flabel">Customer</span>
            <CustomerFilter parties={parties} value={f.customer ?? ''} onChange={(v) => set({ customer: v })} />
          </div>
        )}

        {f.breakdown === 'Supplierwise' && (
          <div className="rfilter-cell">
            <span className="flabel">Supplier</span>
            <CustomerFilter
              parties={parties?.filter((p) => p.partyType === 'Supplier' || p.partyType === 'Both')}
              value={f.supplier ?? ''}
              onChange={(v) => set({ supplier: v })}
              placeholder="Search supplier…"
              noun="supplier"
            />
          </div>
        )}

        {f.breakdown === 'Station' && (
          <label className="field rfilter-cell">
            <span className="flabel">Station</span>
            <select className="input" value={f.station ?? ''} onChange={(e) => set({ station: e.target.value || undefined })}>
              <option value="">All stations</option>
              <option value="Kitchen">Kitchen</option>
              <option value="Bar">Bar</option>
            </select>
          </label>
        )}

        {f.breakdown === 'Table' && (
          <label className="field rfilter-cell">
            <span className="flabel">Table</span>
            <select className="input" value={f.table ?? ''} onChange={(e) => set({ table: e.target.value || undefined })}>
              <option value="">All tables</option>
              {(tables ?? []).map((t) => (
                <option key={t.id} value={t.tableNumber}>{t.tableNumber}</option>
              ))}
            </select>
          </label>
        )}

        {f.breakdown === 'Entity' && (
          <label className="field rfilter-cell">
            <span className="flabel">Entity</span>
            <select className="input" value={f.entityType ?? ''} onChange={(e) => set({ entityType: e.target.value || undefined })}>
              <option value="">All entities</option>
              <option value="Sales.Orders">Sales Orders</option>
              <option value="Sales.SalesReturns">Sales Returns</option>
              <option value="Sales.OrderPayments">Order Payments</option>
              <option value="Sales.CashPayouts">Cash Payouts</option>
              <option value="Sales.PosSessions">POS Sessions</option>
              <option value="Sales.BusinessDays">Business Days</option>
              <option value="Purchase.PurchaseInvoices">Purchase Invoices</option>
              <option value="Purchase.PurchaseReturns">Purchase Returns</option>
              <option value="Accounting.JournalEntries">Journal Entries</option>
              <option value="Accounting.PartyPayments">Party Payments</option>
              <option value="Inventory.StockAdjustments">Stock Adjustments</option>
              <option value="Inventory.StockTransfers">Stock Transfers</option>
              <option value="Masters.Parties">Parties</option>
              <option value="Masters.Products">Products</option>
              <option value="Workforce.Attendance">Attendance</option>
              <option value="Workforce.Employees">Employees</option>
              <option value="Workforce.PayrollRuns">Payroll Runs</option>
              <option value="Auth.Users">Users</option>
              <option value="Auth.Roles">Roles</option>
              <option value="Settings.CompanyProfile">Company Profile</option>
              <option value="Settings.FiscalYear">Fiscal Year</option>
            </select>
          </label>
        )}

        {f.breakdown === 'User' && (
          <label className="field rfilter-cell">
            <span className="flabel">User</span>
            <select className="input" value={f.cashier ?? ''} onChange={(e) => set({ cashier: e.target.value || undefined })}>
              <option value="">All users</option>
              {(users ?? []).map((u) => (
                <option key={u.id} value={u.id}>{u.fullName}</option>
              ))}
            </select>
          </label>
        )}

        {report.source === 'kot-product-search' && (
          <div className="rfilter-cell">
            <span className="flabel">Product</span>
            <ProductFilter products={products} value={f.productId ?? ''} onChange={(id) => set({ productId: id || undefined })} />
          </div>
        )}

        {(report.source === 'stock-ledger' || report.source === 'stock-summary') && (
          <div className="rfilter-cell">
            <span className="flabel">Item</span>
            <ProductFilter products={report.source === 'stock-ledger' ? (products ?? []).filter((p) => p.productType !== 'Service') : products} value={f.productId ?? ''} onChange={(id) => set({ productId: id || undefined })} />
          </div>
        )}

        {(report.source === 'stock-ledger' || report.source === 'stock-summary') && (
          <label className="field rfilter-cell">
            <span className="flabel">Warehouse</span>
            <select className="input" value={f.warehouseId ?? ''} onChange={(e) => set({ warehouseId: e.target.value || undefined })}>
              <option value="">All warehouses</option>
              {(warehouses ?? []).map((w) => (
                <option key={w.id} value={w.id}>{w.name}</option>
              ))}
            </select>
          </label>
        )}

        {report.source === 'account-ledger' && (
          <label className="field rfilter-cell">
            <span className="flabel">Account</span>
            <select className="input" value={f.accountId ?? ''} onChange={(e) => set({ accountId: e.target.value || undefined })}>
              <option value="">All accounts</option>
              {(accounts ?? []).map((a) => (
                <option key={a.id} value={a.id}>{a.name}</option>
              ))}
            </select>
          </label>
        )}

        {report.source === 'party-ledger' && (
          <label className="field rfilter-cell">
            <span className="flabel">Party</span>
            <select className="input" value={f.partyId ?? ''} onChange={(e) => set({ partyId: e.target.value || undefined })}>
              <option value="">All parties</option>
              {(parties ?? []).map((p) => (
                <option key={p.id} value={p.id}>{p.name}</option>
              ))}
            </select>
          </label>
        )}

        {report.source === 'debtors-creditors' && (
          <label className="field rfilter-cell">
            <span className="flabel">Show</span>
            <select className="input" value={f.dcType ?? 'all'} onChange={(e) => set({ dcType: e.target.value as 'all' | 'debtors' | 'creditors' })}>
              <option value="all">All</option>
              <option value="debtors">Debtors</option>
              <option value="creditors">Creditors</option>
            </select>
          </label>
        )}

        {report.source === 'journal' && (
          <>
            <label className="field rfilter-cell">
              <span className="flabel">Accounts</span>
              <select className="input" value={f.accountMode ?? 'all'} onChange={(e) => set({ accountMode: e.target.value as 'all' | 'single' | 'multi' })}>
                <option value="all">All accounts</option>
                <option value="single">Single account</option>
                <option value="multi">Multiple accounts</option>
              </select>
            </label>
            {(f.accountMode ?? 'all') === 'single' && (
              <label className="field rfilter-cell">
                <span className="flabel">Account</span>
                <select className="input" value={f.accountId ?? ''} onChange={(e) => set({ accountId: e.target.value || undefined })}>
                  <option value="">Select account</option>
                  {(accounts ?? []).map((a) => (
                    <option key={a.id} value={a.id}>{a.name}</option>
                  ))}
                </select>
              </label>
            )}
            {(f.accountMode ?? 'all') === 'multi' && (
              <label className="field rfilter-cell">
                <span className="flabel">Accounts</span>
                <select multiple size={6} className="input" value={f.accountIds ?? []} onChange={(e) => set({ accountIds: Array.from(e.target.selectedOptions).map((o) => o.value) })}>
                  {(accounts ?? []).map((a) => (
                    <option key={a.id} value={a.id}>{a.name}</option>
                  ))}
                </select>
              </label>
            )}
          </>
        )}
      </div>

      <div className="rfilter-foot">
        {report.filter === 'date-range' && (
          <div className="rfilter-meta">
            {formatDate(f.from)} → {formatDate(f.to)} · FY {fiscalLabelForIso(f.from)}
          </div>
        )}
        {report.filter === 'as-of' && <div className="rfilter-meta">As of {formatDate(f.asOf)}</div>}

        <div className="rfilter-actions">
          <button className="btn btn-gold" disabled={running} onClick={onRun}>
            {running ? <span className="spinner" /> : 'Run Report'}
          </button>
        </div>
      </div>
    </div>
  );
}

// ---------------------------------------------------------------------------
// The page
// ---------------------------------------------------------------------------

export function ReportsPage() {
  const { session } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const { reportId: urlReportId } = useParams();

  // The company profile is read up here — not with the other master queries —
  // because the catalog below needs the tax registration type on first render.
  const profileQuery = useQuery({ queryKey: ['company-profile'], queryFn: () => getCompanyProfile() });

  // The TDS Register and the whole payroll block are module-level toggles
  // captured during Initial Setup — drop them from the catalog when those
  // switches are off. A PAN-registered business has no IRD VAT registers, so
  // the four vat-* reports drop out too; the rest of that group (TDS,
  // Materialized View, Audit Trail) is unrelated and stays.
  const catalog = useMemo(() => {
    const payrollOff = session?.payrollEnabled === false;
    const tdsOff = session?.tdsEnabled === false;
    const vatOff = IS_CANTEEN && profileQuery.data?.taxRegistrationType?.toLowerCase() === 'pan';
    if (!payrollOff && !tdsOff && !vatOff) return CATALOG;
    return CATALOG
      .map((c) => {
        if (c.id === 'payroll' && payrollOff) return null;
        const reports = vatOff ? c.reports.filter((r) => !r.id.startsWith('vat-')) : c.reports;
        return { ...c, reports: reports.filter((r) => !(tdsOff && r.id === 'tax-register')) };
      })
      .filter((c): c is CategoryConfig => Boolean(c) && c.reports.length > 0);
  }, [session?.tdsEnabled, session?.payrollEnabled, profileQuery.data?.taxRegistrationType]);

  const firstReport = catalog[0].reports[0];

  // The active report is decided by the URL. Unknown/missing report id (or one
  // the role/TDS toggles made unavailable) falls back to the first visible one.
  const activeId = urlReportId && catalog.some((c) => c.reports.some((r) => r.id === urlReportId)) ? urlReportId : firstReport.id;

  const [filters, setFilters] = useState<Record<string, ReportFilters>>(() => ({ [firstReport.id]: defaultFilters(firstReport) }));
  const [ranId, setRanId] = useState<string | null>(null);
  const [filterOpen, setFilterOpen] = useState(true);
  const [voucherRef, setVoucherRef] = useState<{ type: string; id: string } | null>(null);
  // Stock Summary's per-item unit switch: each row's Unit cell is a dropdown
  // (only for items that actually have a bulk conversion), so clicking a unit
  // re-expresses THAT item — quantities ÷ factor, rate × factor, the rupee
  // amount never moves. Keyed by product so one choice covers every warehouse
  // row of that item. The ledger stores base units, so the default needs no
  // entry here.
  const [unitByProduct, setUnitByProduct] = useState<Record<string, string>>({});
  const outputRef = useRef<HTMLDivElement>(null);

  const partyLedgerId = catalog.flatMap((c) => c.reports).find((r) => r.source === 'party-ledger')?.id;

  // URL change → reset the run state and make sure a filter instance exists
  // (report sits on the fresh filter panel until the user runs it). A drill
  // from Debtors & Creditors arrives in location.state with a party id and
  // auto-runs the Party Ledger instead of waiting for an explicit run.
  useEffect(() => {
    const drillPartyId = (location.state as { drillPartyId?: string } | null)?.drillPartyId;
    if (drillPartyId && partyLedgerId && activeId === partyLedgerId) {
      const plReport = reportById(partyLedgerId)?.report;
      setFilters((prev) => ({ ...prev, [partyLedgerId]: { ...(prev[partyLedgerId] ?? defaultFilters(plReport ?? report ?? firstReport)), partyId: drillPartyId } }));
      setRanId(partyLedgerId);
      setFilterOpen(false);
      navigate(location.pathname, { replace: true, state: null });
      return;
    }
    setRanId(null);
    setFilterOpen(true);
    const r = reportById(activeId)?.report;
    if (r) setFilters((prev) => (prev[activeId] ? prev : { ...prev, [activeId]: defaultFilters(r) }));
  }, [activeId]);

  const selected = reportById(activeId);
  const report = selected?.report;
  const f = filters[activeId] ?? (report ? defaultFilters(report) : defaultFilters(firstReport));

  function setCurrent(patch: Partial<ReportFilters>) {
    setFilters((prev) => ({ ...prev, [activeId]: { ...(prev[activeId] ?? defaultFilters(report ?? firstReport)), ...patch } }));
  }

  // Drill from Debtors & Creditors into a specific party's Party Ledger.
  function drillToParty(partyId: string) {
    if (!partyLedgerId) return;
    const cat = catalog.find((c) => c.reports.some((x) => x.id === partyLedgerId));
    if (cat) navigate(`/reports/${cat.id}/${partyLedgerId}`, { state: { drillPartyId: partyId } });
  }

  // ---- Data sources (only fetched once a report is run) ----
  const enabled = ranId === activeId;
  const fromDate = f.from;
  const toDate = f.to;
  const salesItemwiseQuery = useQuery({ queryKey: ['report-sales-itemwise', fromDate, toDate], queryFn: () => getSalesItemwise(fromDate, toDate), enabled: enabled && report?.source === 'sales-itemwise' });
  const purchaseQuery = useQuery({ queryKey: ['report-purchase-summary', fromDate, toDate], queryFn: () => getPurchaseSummary(fromDate, toDate), enabled: enabled && report?.source === 'purchase-summary' });
  const vatQuery = useQuery({ queryKey: ['report-vat-summary', fromDate, toDate], queryFn: () => getVatSummary(fromDate, toDate), enabled: enabled && report?.source === 'vat-summary' });
  const stockQuery = useQuery({ queryKey: ['report-stock-valuation'], queryFn: () => getStockValuation(), enabled: enabled && report?.source === 'stock-valuation' });
  const trialQuery = useQuery({ queryKey: ['report-trial-balance', f.asOf], queryFn: () => getTrialBalance(f.asOf), enabled: enabled && report?.source === 'trial-balance' });
  const pnlQuery = useQuery({ queryKey: ['report-profit-loss', fromDate, toDate], queryFn: () => getProfitLoss(fromDate, toDate), enabled: enabled && report?.source === 'profit-loss' });
  const sheetQuery = useQuery({ queryKey: ['report-balance-sheet', f.asOf], queryFn: () => getBalanceSheet(f.asOf), enabled: enabled && report?.source === 'balance-sheet' });
  const kotQuery = useQuery({ queryKey: ['report-kot-history', fromDate, toDate, f.station, f.table, f.cashier], queryFn: () => getKotHistory(fromDate, toDate, f.station, f.table, f.cashier), enabled: enabled && report?.source === 'kot-history' });
  const recipeQuery = useQuery({ queryKey: ['report-recipe-sourcing'], queryFn: () => getRecipeSourcing(), enabled: enabled && report?.source === 'recipe-sourcing' });
  const stockSummaryQuery = useQuery({ queryKey: ['report-stock-summary', fromDate, toDate, f.warehouseId, f.productId], queryFn: () => getStockSummary(fromDate, toDate, f.warehouseId, f.productId), enabled: enabled && report?.source === 'stock-summary' });
  const stockLedgerQuery = useQuery({ queryKey: ['report-stock-ledger', fromDate, toDate, f.productId, f.warehouseId], queryFn: () => getLedger({ productId: f.productId, warehouseId: f.warehouseId, fromDate, toDate }), enabled: enabled && report?.source === 'stock-ledger' });
  const voucherQuery = useQuery({
    queryKey: ['ledger-voucher', voucherRef?.type, voucherRef?.id],
    queryFn: () => fetchLedgerVoucher(voucherRef!.type, voucherRef!.id),
    enabled: !!voucherRef,
  });
  const reorderQuery = useQuery({ queryKey: ['report-reorder'], queryFn: () => getReorderSuggestions(), enabled: enabled && report?.source === 'reorder' });
  const salesCollectionQuery = useQuery({ queryKey: ['report-sales-collection', fromDate, toDate], queryFn: () => getSalesCollection(fromDate, toDate), enabled: enabled && report?.source === 'sales-collection' });
  const salesBookQuery = useQuery({ queryKey: ['report-sales-book', fromDate, toDate, f.includeCreditNotes === true, f.granularity], queryFn: () => getSalesBook(fromDate, toDate, f.includeCreditNotes === true, f.granularity === 'Detail'), enabled: enabled && report?.source === 'sales-book' });
  const salesForecastQuery = useQuery({ queryKey: ['report-sales-forecast', fromDate, toDate], queryFn: () => getSalesForecast(fromDate, toDate), enabled: enabled && report?.source === 'sales-forecast' });
  const materializedQuery = useQuery({ queryKey: ['report-materialized-view', fromDate, toDate], queryFn: () => getMaterializedView(fromDate, toDate), enabled: enabled && report?.source === 'materialized-view' });
  const profitabilityQuery = useQuery({ queryKey: ['report-sales-profitability', fromDate, toDate], queryFn: () => getSalesProfitability(fromDate, toDate), enabled: enabled && report?.source === 'sales-profitability' });
  const rankingQuery = useQuery({ queryKey: ['report-sales-ranking', fromDate, toDate], queryFn: () => getSalesRanking(fromDate, toDate), enabled: enabled && report?.source === 'sales-ranking' });
  const purchaseBookQuery = useQuery({ queryKey: ['report-purchase-book', fromDate, toDate], queryFn: () => getPurchaseBook(fromDate, toDate), enabled: enabled && (report?.source === 'purchase-book' || report?.source === 'purchase-summary') });
  const purchaseItemwiseQuery = useQuery({ queryKey: ['report-purchase-itemwise', fromDate, toDate], queryFn: () => getPurchaseItemwise(fromDate, toDate), enabled: enabled && (report?.source === 'purchase-itemwise' || report?.source === 'purchase-book' || report?.source === 'purchase-summary') });
  const purchaseReturnQuery = useQuery({ queryKey: ['report-purchase-return', fromDate, toDate], queryFn: () => getPurchaseReturn(fromDate, toDate), enabled: enabled && (report?.source === 'purchase-return' || report?.source === 'purchase-summary') });
  const vatPurchaseQuery = useQuery({ queryKey: ['report-vat-purchase', fromDate, toDate], queryFn: () => getVatPurchase(fromDate, toDate), enabled: enabled && report?.source === 'vat-purchase' });
  const vatSalesRegisterQuery = useQuery({ queryKey: ['report-vat-sales-register', fromDate, toDate], queryFn: () => getVatSalesRegister(fromDate, toDate), enabled: enabled && report?.source === 'vat-sales-register' });
  const vatSalesReturnQuery = useQuery({ queryKey: ['report-vat-sales-return', fromDate, toDate], queryFn: () => getVatSalesReturn(fromDate, toDate), enabled: enabled && report?.source === 'vat-sales-return' });
  const salesReturnQuery = useQuery({ queryKey: ['report-sales-return', fromDate, toDate], queryFn: () => getSalesReturn(fromDate, toDate), enabled: enabled && report?.source === 'sales-return' });
  const vatPurchaseReturnQuery = useQuery({ queryKey: ['report-vat-purchase-return', fromDate, toDate], queryFn: () => getVatPurchaseReturn(fromDate, toDate), enabled: enabled && report?.source === 'vat-purchase-return' });
  const cancelledKotQuery = useQuery({ queryKey: ['report-cancelled-kot', fromDate, toDate, f.table, f.cashier], queryFn: () => getCancelledKot(fromDate, toDate, f.table, f.cashier), enabled: enabled && report?.source === 'kot-cancelled' });
  const kotProductQuery = useQuery({ queryKey: ['report-kot-product-search', fromDate, toDate, f.productId], queryFn: () => getKotProductSearch(fromDate, toDate, f.productId!), enabled: enabled && report?.source === 'kot-product-search' && !!f.productId });
  const kotTimelineQuery = useQuery({ queryKey: ['report-kot-timeline', fromDate, toDate, f.station, f.table, f.cashier], queryFn: () => getKotTimeline(fromDate, toDate, f.station, f.table, f.cashier), enabled: enabled && report?.source === 'kot-timeline' });
  const accountLedgerQuery = useQuery({ queryKey: ['report-account-ledger', fromDate, toDate, f.accountId], queryFn: () => getAccountLedger(fromDate, toDate, f.accountId), enabled: enabled && report?.source === 'account-ledger' });
  const partyLedgerQuery = useQuery({ queryKey: ['report-party-ledger', fromDate, toDate, f.partyId], queryFn: () => getPartyLedger(fromDate, toDate, f.partyId), enabled: enabled && report?.source === 'party-ledger' });
  const debtorsCreditorsQuery = useQuery({ queryKey: ['report-debtors-creditors', f.asOf], queryFn: () => getDebtorsCreditors(f.asOf), enabled: enabled && report?.source === 'debtors-creditors' });
  const journalAccountIds = report?.source === 'journal'
    ? (f.accountMode ?? 'all') === 'single' && f.accountId
      ? [f.accountId]
      : (f.accountMode ?? 'all') === 'multi' && f.accountIds && f.accountIds.length
        ? f.accountIds
        : undefined
    : undefined;
  const journalQuery = useQuery({ queryKey: ['report-journal', fromDate, toDate, journalAccountIds?.join(',') ?? ''], queryFn: () => getJournalRegister(fromDate, toDate, journalAccountIds), enabled: enabled && report?.source === 'journal' });
  // Client-side type filter for the Day Book: the whole range comes back in
  // one call, so narrowing to one voucher type never needs another round trip.
  const [dayBookType, setDayBookType] = useState('');
  const dayBookQuery = useQuery({ queryKey: ['report-day-book', fromDate, toDate, dayBookType], queryFn: () => getDayBook(fromDate, toDate, dayBookType || undefined), enabled: enabled && report?.source === 'day-book' });
  const cashBookQuery = useQuery({ queryKey: ['report-cash-book', fromDate, toDate], queryFn: () => getCashBook(fromDate, toDate), enabled: enabled && report?.source === 'cash-book' });
  const bankBookQuery = useQuery({ queryKey: ['report-bank-book', fromDate, toDate], queryFn: () => getBankBook(fromDate, toDate), enabled: enabled && report?.source === 'bank-book' });
  const payrollSheetQuery = useQuery({ queryKey: ['report-payroll-sheet', fromDate, toDate], queryFn: () => getPayrollSheet(fromDate, toDate), enabled: enabled && report?.source === 'payroll-sheet' });
  const attendanceQuery = useQuery({ queryKey: ['report-attendance', fromDate, toDate], queryFn: () => getAttendanceRegister(fromDate, toDate), enabled: enabled && report?.source === 'attendance' });
  const advancesQuery = useQuery({ queryKey: ['report-advances', fromDate, toDate], queryFn: () => getAdvancesReport(fromDate, toDate), enabled: enabled && report?.source === 'advances' });
  const tdsQuery = useQuery({ queryKey: ['report-tds', fromDate, toDate], queryFn: () => getTdsRegister(fromDate, toDate), enabled: enabled && report?.source === 'tds' });
  const auditQuery = useQuery({
    queryKey: ['report-audit-trail', fromDate, toDate, f.entityType, f.cashier],
    queryFn: () => listAuditLog({ fromDate, toDate, entityType: f.entityType }),
    enabled: enabled && report?.source === 'audit-trail',
  });
  // Structured, field-level trail (the IRD-required "old��new diff" the flat
  // prose rows can't show). Each entry carries old/new per changed property so
  // the UI renders the actual before→after, not a sentence.
  const auditChangesQuery = useQuery({
    queryKey: ['report-audit-trail-changes', fromDate, toDate, f.entityType, f.cashier],
    queryFn: () => listAuditLogChanges({ fromDate, toDate, entityType: f.entityType }),
    enabled: enabled && report?.source === 'audit-trail',
  });
  const partiesQuery = useQuery({ queryKey: ['masters-parties'], queryFn: () => listParties({ activeOnly: true }) });
  const tablesQuery = useQuery({ queryKey: ['masters-tables'], queryFn: () => listTables() });
  const usersQuery = useQuery({ queryKey: ['masters-users'], queryFn: () => listUsers(true) });
  const productsQuery = useQuery({ queryKey: ['masters-products'], queryFn: () => listProducts() });
  const accountsQuery = useQuery({ queryKey: ['masters-accounts'], queryFn: () => listAccounts() });
  const warehousesQuery = useQuery({ queryKey: ['masters-warehouses'], queryFn: () => listWarehouses() });

  // Stock Summary's Unit column and its per-item unit switch. One product
  // lookup serves every row (a per-row find would be O(rows × products)); the
  // row's own selected unit comes from `unitByProduct`, so each item can be
  // shown in a different unit independently of its neighbours.
  const ssProductsById = useMemo(
    () => new Map((productsQuery.data ?? []).map((p) => [p.id, p] as const)),
    [productsQuery.data],
  );
  const ssRows = useMemo(
    () => (stockSummaryQuery.data ?? []).map((r) => {
      const u = ssUnitFor(ssProductsById.get(r.productId), unitByProduct[r.productId] ?? '');
      return {
        ...r,
        unit: u.name,
        unitId: u.unitId,
        opening: r.opening / u.factor,
        stockIn: r.stockIn / u.factor,
        stockOut: r.stockOut / u.factor,
        balance: r.balance / u.factor,
        rate: r.rate * u.factor,
        breakdown: r.breakdown.map((b) => ({ ...b, quantityIn: b.quantityIn / u.factor, quantityOut: b.quantityOut / u.factor })),
      };
    }),
    [stockSummaryQuery.data, ssProductsById, unitByProduct],
  );

  if (!report) return <AppShell title="Reports" subtitle="Sales, purchase, KOT, accounts & inventory"><div className="empty-state">Report not found.</div></AppShell>;

  const activeSource = report.source;
  const all = [salesItemwiseQuery, purchaseQuery, vatQuery, stockQuery, trialQuery, pnlQuery, sheetQuery, kotQuery, recipeQuery, stockSummaryQuery, stockLedgerQuery, reorderQuery, salesCollectionQuery, salesBookQuery, salesForecastQuery, materializedQuery, profitabilityQuery, rankingQuery, purchaseBookQuery, purchaseItemwiseQuery, purchaseReturnQuery, vatPurchaseQuery, vatSalesReturnQuery, salesReturnQuery, vatPurchaseReturnQuery, cancelledKotQuery, kotProductQuery, kotTimelineQuery, accountLedgerQuery, partyLedgerQuery, debtorsCreditorsQuery, journalQuery, cashBookQuery, bankBookQuery, payrollSheetQuery, attendanceQuery, advancesQuery, tdsQuery, auditQuery];
  const running = activeSource != null && enabled && all.some((q) => q.isFetching);
  const loading = enabled && activeSource != null && all.some((q) => q.isLoading);

  const exportable = ranId === activeId && activeSource != null && !loading;
  const periodSp = periodSpans(report, f);

  function exportExcel() {
    exportReportAsExcel(
      companyHeaderLines(profileQuery.data)
        .concat([report!.name])
        .filter((x) => x !== ''),
      outputRef.current,
      periodSp,
    );
  }

  return (
    <AppShell noTopbar>
      <div className="reports-layout">
        <div className="rmain">
          <div className="rmain-head">
            <div>
              <div className="rtitle">{report.name}</div>
              <div className="rsub">{categoryLabel(selected!.category.id)}</div>
            </div>
            <div className="r-tools">
              <button type="button" className={`r-tool${filterOpen ? ' on' : ''}`} onClick={() => setFilterOpen((v) => !v)}>
                <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"><polygon points="22 3 2 3 10 12.46 10 19 14 21 14 12.46 22 3" /></svg>
                Filters
              </button>
              <button type="button" className="r-tool" disabled={!exportable} onClick={exportExcel}>
                <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"><path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z" /><polyline points="14 2 14 8 20 8" /><path d="M8 13l2 0 2 3 2-3 2 0" /></svg>
                Excel
              </button>
              <button type="button" className="r-tool" disabled={!exportable} onClick={() => window.print()}>
                <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"><polyline points="6 9 6 2 18 2 18 9" /><path d="M6 18H4a2 2 0 0 1-2-2v-5a2 2 0 0 1 2-2h16a2 2 0 0 1 2 2v5a2 2 0 0 1-2 2h-2" /><rect x="6" y="14" width="12" height="8" /></svg>
                PDF
              </button>
            </div>
          </div>

          {filterOpen && (
            <div className="rfilter-backdrop" onClick={() => setFilterOpen(false)}>
              <FilterPanel
                report={report}
                f={f}
                set={setCurrent}
                onRun={() => { setRanId(activeId); setFilterOpen(false); }}
                onClose={() => setFilterOpen(false)}
                running={running}
                parties={partiesQuery.data}
                tables={tablesQuery.data}
                users={usersQuery.data}
                products={productsQuery.data}
                accounts={accountsQuery.data}
                warehouses={warehousesQuery.data}
              />
            </div>
          )}

          <div className="r-output" ref={outputRef}>
            <ReportHeader company={profileQuery.data} name={report.name} period={periodSp} />

          {ranId === activeId && activeSource == null && (
            <div className="empty-state pending-state">
              <div className="pending-title">{report.name}</div>
              <div className="muted">
                This report is queued for build-out. The filter panel above is active — the generator will use these filters
                when it ships.
              </div>
            </div>
          )}

          {ranId === activeId && activeSource != null && loading && (
            <div className="empty-state">
              <span className="spinner" />
            </div>
          )}

          {ranId === activeId && activeSource === 'sales-itemwise' && !loading && (() => {
              const lines = salesItemwiseQuery.data?.lines ?? [];
              const totalQty = lines.reduce((s, l) => s + l.quantity, 0);
              const totalAmount = lines.reduce((s, l) => s + l.amount, 0);
              const total = (name: string, qty: number) => <div className="pl-row net" style={{ borderTop: 'none' }}><span>{name}</span><span className="tabular">{qty}</span></div>;
              const groupBy = (key: (l: SalesItemwiseLineDto) => string) => {
                const m = new Map<string, SalesItemwiseLineDto[]>();
                for (const l of lines) {
                  const k = key(l);
                  const arr = m.get(k);
                  if (arr) arr.push(l);
                  else m.set(k, [l]);
                }
                return [...m.entries()].map(([name, ls]) => ({
                  name,
                  qty: ls.reduce((s, l) => s + l.quantity, 0),
                  amount: ls.reduce((s, l) => s + l.amount, 0),
                  bills: new Set(ls.map((l) => l.billNo ?? '')).size,
                  ls,
                })).sort((a, b) => b.amount - a.amount);
              };
              if (lines.length === 0) {
                return <div className="empty-state"><span className="muted">No sales in this range.</span></div>;
              }
              const billsByDate = (() => {
                const m = new Map<string, { name: string; qty: number; amount: number; ls: SalesItemwiseLineDto[] }[]>();
                for (const b of groupBy((l) => l.billNo ?? l.orderNumber)) {
                  const d = formatDate(b.ls[0].closedAtUtc);
                  const arr = m.get(d);
                  if (arr) arr.push(b);
                  else m.set(d, [b]);
                }
                return [...m.entries()]
                  .map(([date, bills]) => ({
                    date,
                    qty: bills.reduce((s, b) => s + b.qty, 0),
                    amount: bills.reduce((s, b) => s + b.amount, 0),
                    bills: bills.sort((a, b) => (a.ls[0].closedAtUtc < b.ls[0].closedAtUtc ? -1 : 1)),
                  }))
                  .sort((a, b) => (a.date < b.date ? -1 : 1));
              })();
              const billwiseView = () => (
                <>
                  {total(`Items sold (${lines.length}) · ${totalQty} qty`, totalAmount)}
                  {billsByDate.map((d) => (
                    <div className="pl-section" key={d.date}>
                      <div className="pl-label">{d.date}<span className="tabular" style={{ float: 'right', fontWeight: 600 }}>{d.bills.length} bills · {d.qty} qty · {formatRs(d.amount)}</span></div>
                      {d.bills.map((r) => (
                        <div className="pl-section" key={r.name}>
                          {/* The bill total belongs in the item table's Bill Total row, under
                              the Amount column — floating it here put it on the header line
                              instead, which is what "not on the same line as the amount" was. */}
                          <div className="pl-label">Bill {r.name}</div>
                          <div className="page-sub">{formatTime(r.ls[0].closedAtUtc)} · {r.ls.length} items{ r.ls[0].orderType ? ` · ${r.ls[0].orderType}` : ''}{r.ls[0].terminalName ? ` · ${r.ls[0].terminalName}` : ''}{r.ls[0].customerName ? ` · ${r.ls[0].customerName}` : ''}</div>
                          <DataTable
                            cols={[{ label: 'Item' }, { label: 'Qty', right: true }, { label: 'Rate', right: true }, { label: 'Amount', right: true }]}
                            rows={r.ls.map((l) => [ts(l.productName), tr(String(l.quantity)), tr(formatRs(l.unitPrice)), tr(formatRs(l.amount))])}
                            footer={[t('Bill Total'), tr(String(r.qty)), t(''), ts(formatRs(r.amount))]}
                          />
                        </div>
                      ))}
                    </div>
                  ))}
                </>
              );
              if (f.granularity === 'Summary') {
                if (f.breakdown === 'Billwise') {
                  return billwiseView();
                }
                if (f.breakdown === 'Category') {
                  const rows = groupBy((l) => l.categoryName ?? 'Uncategorized');
                  return (
                    <>
                      {total(`Items sold (${lines.length}) · ${totalQty} qty`, totalAmount)}
                      <DataTable
                        cols={[{ label: 'Category' }, { label: 'Items', right: true }, { label: 'Qty', right: true }, { label: 'Amount', right: true }]}
                        rows={rows.map((r) => [ts(r.name), tr(String(r.ls.length)), tr(String(r.qty)), tr(formatRs(r.amount))])}
                        footer={[t('Total'), tr(String(lines.length)), tr(String(totalQty)), ts(formatRs(totalAmount))]}
                      />
                    </>
                  );
                }
                if (f.breakdown === 'Customerwise') {
                  const rows = groupBy((l) => l.customerName ?? 'Walk-in');
                  return (
                    <>
                      {total(`Items sold (${lines.length}) · ${totalQty} qty`, totalAmount)}
                      <DataTable
                        cols={[{ label: 'Customer' }, { label: 'Bills', right: true }, { label: 'Items', right: true }, { label: 'Qty', right: true }, { label: 'Amount', right: true }]}
                        rows={rows.map((r) => [ts(r.name), tr(String(r.bills)), tr(String(r.ls.length)), tr(String(r.qty)), tr(formatRs(r.amount))])}
                        footer={[t('Total'), t(''), tr(String(lines.length)), tr(String(totalQty)), ts(formatRs(totalAmount))]}
                      />
                    </>
                  );
                }
                const rows = groupBy((l) => l.productName);
                return (
                  <>
                    {total(`Items sold (${lines.length}) · ${totalQty} qty`, totalAmount)}
                    <DataTable
                      cols={[{ label: 'Item' }, { label: 'Qty', right: true }, { label: 'Amount', right: true }]}
                      rows={rows.map((r) => [ts(r.name), tr(String(r.qty)), tr(formatRs(r.amount))])}
                      footer={[t('Total'), tr(String(totalQty)), ts(formatRs(totalAmount))]}
                    />
                  </>
                );
              }
              if (f.breakdown === 'Billwise') {
                return billwiseView();
              }
              return (
                <>
                  {total(`Items sold (${lines.length}) · ${totalQty} qty`, totalAmount)}
                  <DataTable
                    cols={[{ label: 'Date' }, { label: 'Bill No' }, { label: 'Item' }, { label: 'Type' }, { label: 'Qty', right: true }, { label: 'Rate', right: true }, { label: 'Amount', right: true }]}
                    rows={lines.map((l) => [t(`${formatDate(l.closedAtUtc)} ${formatTime(l.closedAtUtc)}`), t(l.billNo ?? l.orderNumber), ts(l.productName), t(l.orderType), tr(String(l.quantity)), tr(formatRs(l.unitPrice)), tr(formatRs(l.amount))])}
                    footer={[t('Total'), t(''), t(''), t(''), tr(String(totalQty)), t(''), ts(formatRs(totalAmount))]}
                  />
                </>
              );
            })()}

          {ranId === activeId && activeSource === 'purchase-summary' && !loading && (() => {
              const sup = f.supplier ?? '';
              const lines = (purchaseItemwiseQuery.data?.lines ?? []).filter((l) => !sup || l.supplierName === sup);
              const invs = (purchaseBookQuery.data?.rows ?? []).filter((r) => !sup || r.supplierName === sup);
              const rets = (purchaseReturnQuery.data?.rows ?? []).filter((r) => !sup || r.supplierName === sup);
              const invTotal = invs.reduce((s, r) => s + r.grandTotal, 0);
              const retTotal = rets.reduce((s, r) => s + r.grandTotal, 0);
              const netTotal = invTotal - retTotal;
              const categories = (() => {
                const m = new Map<string, { name: string; qty: number; amount: number }>();
                for (const l of lines) {
                  const k = l.categoryName ?? 'Uncategorized';
                  const e = m.get(k) ?? { name: k, qty: 0, amount: 0 };
                  e.qty += l.quantity;
                  e.amount += l.amount;
                  m.set(k, e);
                }
                return [...m.values()].sort((a, b) => b.amount - a.amount);
              })();
              const catTotal = categories.reduce((s, c) => s + c.amount, 0);
              const maxPct = Math.max(1, ...categories.map((c) => (catTotal ? (c.amount / catTotal) * 100 : 0)));
              return (
                <>
                  {!sup ? (
                    <div className="pl-section">
                      <div className="pl-row"><span>Invoices Posted</span><span className="tabular">{purchaseQuery.data?.invoiceCount ?? 0}</span></div>
                      <div className="pl-row"><span>Invoice Total</span><span className="tabular">{formatRs(purchaseQuery.data?.invoiceTotal)}</span></div>
                      <div className="pl-row"><span>Returns Posted</span><span className="tabular">{purchaseQuery.data?.returnCount ?? 0}</span></div>
                      <div className="pl-row"><span>Return Total</span><span className="tabular">– {formatRs(purchaseQuery.data?.returnTotal)}</span></div>
                      <div className="pl-row net"><span>Net Purchase</span><span className="tabular">{formatRs(purchaseQuery.data?.netPurchase)}</span></div>
                    </div>
                  ) : (
                    <div className="pl-section">
                      <div className="pl-label">Supplier: {sup}</div>
                      <div className="pl-row"><span>Invoices Posted</span><span className="tabular">{invs.length}</span></div>
                      <div className="pl-row"><span>Invoice Total</span><span className="tabular">{formatRs(invTotal)}</span></div>
                      <div className="pl-row"><span>Returns Posted</span><span className="tabular">{rets.length}</span></div>
                      <div className="pl-row"><span>Return Total</span><span className="tabular">– {formatRs(retTotal)}</span></div>
                      <div className="pl-row net"><span>Net Purchase</span><span className="tabular">{formatRs(netTotal)}</span></div>
                    </div>
                  )}
                  <div className="pl-section">
                    <div className="pl-label">Category-wise spend<span className="tabular" style={{ float: 'right', fontWeight: 600 }}>{formatRs(catTotal)}</span></div>
                    {categories.length === 0 && <div className="muted" style={{ padding: '8px 2px' }}>No purchases in this range.</div>}
                    {categories.map((c) => {
                      const pct = catTotal ? (c.amount / catTotal) * 100 : 0;
                      return (
                        <div key={c.name}>
                          <div className="pl-row"><span>{c.name}</span><span className="tabular">{formatRs(c.amount)} · {pct.toFixed(1)}%</span></div>
                          <div style={{ height: 5, borderRadius: 4, background: 'var(--gold-soft)', margin: '2px 0 10px' }}>
                            <div style={{ height: '100%', width: `${(pct / maxPct) * 100}%`, borderRadius: 4, background: 'var(--gold)' }} />
                          </div>
                        </div>
                      );
                    })}
                    {categories.length > 0 && (
                      <div className="pl-row net"><span>Total ({categories.length} categories)</span><span className="tabular">{formatRs(catTotal)}</span></div>
                    )}
                  </div>
                </>
              );
            })()}

          {ranId === activeId && activeSource === 'vat-summary' && !loading && (
            <div className="pl-section">
              <div className="pl-row"><span>Sales VAT Collected</span><span className="tabular">{formatRs(vatQuery.data?.salesVatCollected)}</span></div>
              <div className="pl-row"><span>Purchase VAT Paid</span><span className="tabular">– {formatRs(vatQuery.data?.purchaseVatPaid)}</span></div>
              <div className="pl-row net"><span>Net VAT Payable</span><span className="tabular">{formatRs(vatQuery.data?.netVatPayable)}</span></div>
            </div>
          )}

          {ranId === activeId && activeSource === 'stock-valuation' && !loading && (
            <>
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>Items ({stockQuery.data?.rows.length ?? 0})</span><span className="tabular">{formatRs(stockQuery.data?.totalValue)}</span></div>
              <div className="scroll-x" style={{ marginTop: 16 }}>
                <table className="ss-table">
                  <thead>
                    <tr>
                      <th>Item</th>
                      <th>Unit</th>
                      <th style={{ textAlign: 'right' }}>Stock</th>
                      <th style={{ textAlign: 'right' }}>Cost Rate</th>
                      <th style={{ textAlign: 'right' }}>Total Amount</th>
                    </tr>
                  </thead>
                  <tbody>
                    {(stockQuery.data?.rows ?? []).map((r) => (
                      <tr key={r.productId}>
                        <td style={{ color: 'var(--text)' }}>{r.productName}</td>
                        <td>{r.unitName || '—'}</td>
                        <td style={{ textAlign: 'right' }} className="tabular">{q(r.balance)}</td>
                        <td style={{ textAlign: 'right' }} className="tabular">{formatRs(r.unitCost)}</td>
                        <td style={{ textAlign: 'right', color: 'var(--text)' }} className="tabular">{formatRs(r.value)}</td>
                      </tr>
                    ))}
                    {(stockQuery.data?.rows.length ?? 0) === 0 && <tr><td colSpan={5} className="muted" style={{ textAlign: 'center', padding: 30 }}>No stock on hand.</td></tr>}
                  </tbody>
                  <tfoot>
                    <tr>
                      <td style={{ color: 'var(--text)', fontWeight: 600 }}>Total</td>
                      <td></td>
                      <td style={{ textAlign: 'right', fontWeight: 600 }} className="tabular">{q((stockQuery.data?.rows ?? []).reduce((s, r) => s + r.balance, 0))}</td>
                      <td></td>
                      <td style={{ textAlign: 'right', color: 'var(--text)', fontWeight: 600 }} className="tabular">{formatRs(stockQuery.data?.totalValue ?? 0)}</td>
                    </tr>
                  </tfoot>
                </table>
              </div>
            </>
          )}

          {ranId === activeId && activeSource === 'stock-summary' && !loading && (
            <>
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>Items ({ssRows.length})</span><span className="tabular">{formatRs(ssRows.reduce((s, r) => s + r.amount, 0))}</span></div>
              {f.granularity === 'Detail' ? (
                <div className="scroll-x" style={{ marginTop: 16 }}>
                  <table className="ss-table">
                    <thead>
                      <tr>
                        <th>Item</th>
                        <th>Unit</th>
                        <th style={{ textAlign: 'right' }}>Opening</th>
                        {SS_COLS.map((c) => <th key={c.label} style={{ textAlign: 'right' }}>{c.label}</th>)}
                        <th style={{ textAlign: 'right' }}>Balance</th>
                        <th style={{ textAlign: 'right' }}>Rate</th>
                        <th style={{ textAlign: 'right' }}>Amount</th>
                        <th>Warehouse</th>
                      </tr>
                    </thead>
                    <tbody>
                      {ssRows.map((r) => {
                        const p = ssProductsById.get(r.productId);
                        const convs = p?.unitConversions ?? [];
                        return (
                        <tr key={r.productId + r.warehouseId}>
                          <td style={{ color: 'var(--text)' }}>{r.productName}</td>
                          <td>
                            {/* Only an item with a real bulk conversion gets a
                                switch — a dropdown with one option would be
                                noise. Keyed by product, so every warehouse row
                                of this item moves together. */}
                            {p && convs.length > 0 ? (
                              <select
                                className="ss-unit"
                                value={r.unitId}
                                onChange={(e) => setUnitByProduct((m) => ({ ...m, [r.productId]: e.target.value }))}
                                aria-label={`Unit for ${r.productName}`}
                              >
                                <option value={p.unitId}>{p.unitName}</option>
                                {convs.map((c) => <option key={c.unitId} value={c.unitId}>{c.unitName}</option>)}
                              </select>
                            ) : (r.unit || '—')}
                          </td>
                          <td style={{ textAlign: 'right' }} className="tabular">{q(r.opening)}</td>
                          {SS_COLS.map((c) => {
                            const v = ssVal(r.breakdown, c.ref, c.side);
                            return <td key={c.label} style={{ textAlign: 'right' }} className="tabular">{v !== 0 ? q(v) : '—'}</td>;
                          })}
                          <td style={{ textAlign: 'right' }} className="tabular">{q(r.balance)}</td>
                          <td style={{ textAlign: 'right' }} className="tabular">{formatRs(r.rate)}</td>
                          <td style={{ textAlign: 'right' }} className="tabular">{formatRs(r.amount)}</td>
                          <td>{r.warehouseName}</td>
                        </tr>
                        );
                      })}
                      {ssRows.length === 0 && <tr><td colSpan={17} className="muted" style={{ textAlign: 'center', padding: 30 }}>No stock movements in this range.</td></tr>}
                    </tbody>
                    <tfoot>
                      <tr>
                        <td style={{ color: 'var(--text)', fontWeight: 600 }}>Total</td>
                        <td></td>
                        <td style={{ textAlign: 'right', fontWeight: 600 }} className="tabular">{q(ssRows.reduce((s, r) => s + r.opening, 0))}</td>
                        {SS_COLS.map((c) => (
                          <td key={c.label} style={{ textAlign: 'right', fontWeight: 600 }} className="tabular">
                            {q(ssRows.reduce((s, r) => s + ssVal(r.breakdown, c.ref, c.side), 0))}
                          </td>
                        ))}
                        <td style={{ textAlign: 'right', fontWeight: 600 }} className="tabular">{q(ssRows.reduce((s, r) => s + r.balance, 0))}</td>
                        <td></td>
                        <td style={{ textAlign: 'right', fontWeight: 600 }} className="tabular">{formatRs(ssRows.reduce((s, r) => s + r.amount, 0))}</td>
                        <td></td>
                      </tr>
                    </tfoot>
                  </table>
                </div>
              ) : (
                <div className="scroll-x" style={{ marginTop: 16 }}>
                  <table className="ss-table">
                    <thead>
                      <tr>
                        <th>Item</th>
                        <th>Unit</th>
                        <th style={{ textAlign: 'right' }}>Opening</th>
                        <th style={{ textAlign: 'right' }}>Stock In</th>
                        <th style={{ textAlign: 'right' }}>Stock Out</th>
                        <th style={{ textAlign: 'right' }}>Balance</th>
                        <th style={{ textAlign: 'right' }}>Rate</th>
                        <th style={{ textAlign: 'right' }}>Amount</th>
                        <th>Warehouse</th>
                      </tr>
                    </thead>
                    <tbody>
                      {ssRows.map((r) => {
                        const p = ssProductsById.get(r.productId);
                        const convs = p?.unitConversions ?? [];
                        return (
                        <tr key={r.productId + r.warehouseId}>
                          <td style={{ color: 'var(--text)' }}>{r.productName}</td>
                          <td>
                            {p && convs.length > 0 ? (
                              <select
                                className="ss-unit"
                                value={r.unitId}
                                onChange={(e) => setUnitByProduct((m) => ({ ...m, [r.productId]: e.target.value }))}
                                aria-label={`Unit for ${r.productName}`}
                              >
                                <option value={p.unitId}>{p.unitName}</option>
                                {convs.map((c) => <option key={c.unitId} value={c.unitId}>{c.unitName}</option>)}
                              </select>
                            ) : (r.unit || '—')}
                          </td>
                          <td style={{ textAlign: 'right' }} className="tabular">{q(r.opening)}</td>
                          <td style={{ textAlign: 'right' }} className="tabular">{q(r.stockIn)}</td>
                          <td style={{ textAlign: 'right' }} className="tabular">{q(r.stockOut)}</td>
                          <td style={{ textAlign: 'right' }} className="tabular">{q(r.balance)}</td>
                          <td style={{ textAlign: 'right' }} className="tabular">{formatRs(r.rate)}</td>
                          <td style={{ textAlign: 'right' }} className="tabular">{formatRs(r.amount)}</td>
                          <td>{r.warehouseName}</td>
                        </tr>
                        );
                      })}
                      {ssRows.length === 0 && <tr><td colSpan={9} className="muted" style={{ textAlign: 'center', padding: 30 }}>No stock movements in this range.</td></tr>}
                    </tbody>
                    <tfoot>
                      <tr>
                        <td style={{ color: 'var(--text)', fontWeight: 600 }}>Total</td>
                        <td></td>
                        <td style={{ textAlign: 'right', fontWeight: 600 }} className="tabular">{q(ssRows.reduce((s, r) => s + r.opening, 0))}</td>
                        <td style={{ textAlign: 'right', fontWeight: 600 }} className="tabular">{q(ssRows.reduce((s, r) => s + r.stockIn, 0))}</td>
                        <td style={{ textAlign: 'right', fontWeight: 600 }} className="tabular">{q(ssRows.reduce((s, r) => s + r.stockOut, 0))}</td>
                        <td style={{ textAlign: 'right', fontWeight: 600 }} className="tabular">{q(ssRows.reduce((s, r) => s + r.balance, 0))}</td>
                        <td></td>
                        <td style={{ textAlign: 'right', fontWeight: 600 }} className="tabular">{formatRs(ssRows.reduce((s, r) => s + r.amount, 0))}</td>
                        <td></td>
                      </tr>
                    </tfoot>
                  </table>
                </div>
              )}
            </>
          )}

          {ranId === activeId && activeSource === 'stock-ledger' && !loading && (
            (() => {
              const led = (stockLedgerQuery.data ?? []).slice().sort((a, b) => a.movementDate < b.movementDate ? -1 : a.movementDate > b.movementDate ? 1 : 0);
              const opening = led.length ? Math.round((led[0].runningBalance - led[0].quantityIn + led[0].quantityOut) * 100) / 100 : 0;
              const closing = led.length ? Math.round(led[led.length - 1].runningBalance * 100) / 100 : 0;
              const totalIn = led.reduce((s, r) => s + r.quantityIn, 0);
              const totalOut = led.reduce((s, r) => s + r.quantityOut, 0);
              const itemName = f.productId ? (productsQuery.data ?? []).find((p) => p.id === f.productId)?.name : null;
              const whName = f.warehouseId ? (warehousesQuery.data ?? []).find((w) => w.id === f.warehouseId)?.name : 'All Warehouses';
              const unitOf = (productId: string) => (productsQuery.data ?? []).find((p) => p.id === productId)?.unitName ?? '';
              const cols = f.productId ? 11 : 12;
              return (
                <>
                  {f.productId && (
                    <>
                      <div className="pl-row"><span>Item</span><span style={{ color: 'var(--text)' }}>{itemName}</span></div>
                      <div className="pl-row"><span>Warehouse</span><span style={{ color: 'var(--text)' }}>{whName}</span></div>
                      <div className="pl-row" style={{ borderTop: 'none' }}><span>Opening / Closing</span><span className="tabular">{q(opening)} / {q(closing)}</span></div>
                    </>
                  )}
                  <div className="pl-row net" style={{ borderTop: 'none' }}><span>Movements in period</span><span className="tabular">In {q(totalIn)} · Out {q(totalOut)}</span></div>
                  <div className="scroll-x" style={{ marginTop: 16 }}>
                    <table>
                      <thead>
                        <tr>
                          {!f.productId && <th>Item</th>}
                          <th>Date (AD)</th>
                          <th>Date (BS)</th>
                          <th>Invoice No.</th>
                          <th>Invoice</th>
                          <th>Party</th>
                          <th>Unit</th>
                          <th style={{ textAlign: 'right' }}>Rate</th>
                          <th style={{ textAlign: 'right' }}>In Qty</th>
                          <th style={{ textAlign: 'right' }}>Out Qty</th>
                          <th style={{ textAlign: 'right' }}>Closing</th>
                          <th>Warehouse</th>
                        </tr>
                      </thead>
                      <tbody>
                        {led.length > 0 && f.productId && (
                          <tr>
                            <td className="muted"><b>Opening Balance</b></td>
                            <td></td><td></td><td></td><td></td><td></td><td></td>
                            <td></td><td></td><td></td>
                            <td style={{ textAlign: 'right' }} className="tabular">{q(opening)}</td>
                            <td></td>
                          </tr>
                        )}
                        {led.map((r) => (
                          <tr key={r.id}>
                            {!f.productId && <td style={{ color: 'var(--text)' }}>{r.productName}</td>}
                            <td className="tabular">{formatDate(r.movementDate)}</td>
                            <td className="tabular">{formatBsDateShort(r.movementDate)}</td>
                            <td><button type="button" className="btn-link" onClick={() => setVoucherRef({ type: r.referenceType, id: r.referenceId })}>{r.referenceNo ?? '—'}</button></td>
                            <td><button type="button" className="btn-link" onClick={() => setVoucherRef({ type: r.referenceType, id: r.referenceId })}><span className="badge badge-neutral">{stockRefLabel(r.referenceType)}</span></button></td>
                            <td>{r.partyName ?? '—'}</td>
                            <td>{unitOf(r.productId)}</td>
                            <td style={{ textAlign: 'right' }} className="tabular">{r.unitPrice > 0 ? formatRs(r.unitPrice) : '—'}</td>
                            <td style={{ textAlign: 'right', color: r.quantityIn > 0 ? 'var(--success-ink)' : undefined }} className="tabular">{r.quantityIn > 0 ? q(r.quantityIn) : '—'}</td>
                            <td style={{ textAlign: 'right', color: r.quantityOut > 0 ? 'var(--danger-ink)' : undefined }} className="tabular">{r.quantityOut > 0 ? q(r.quantityOut) : '—'}</td>
                            <td style={{ textAlign: 'right', color: 'var(--text)' }} className="tabular">{q(r.runningBalance)}</td>
                            <td>{r.warehouseName}</td>
                          </tr>
                        ))}
                        {led.length === 0 && <tr><td colSpan={cols} className="muted" style={{ textAlign: 'center', padding: 30 }}>No movements in this range.</td></tr>}
                      </tbody>
                      <tfoot>
                        <tr>
                          {!f.productId && <td></td>}
                          <td colSpan={7} style={{ color: 'var(--text)', fontWeight: 600 }}>Total</td>
                          <td></td>
                          <td style={{ textAlign: 'right', color: 'var(--text)', fontWeight: 600 }} className="tabular">{q(totalIn)}</td>
                          <td style={{ textAlign: 'right', color: 'var(--text)', fontWeight: 600 }} className="tabular">{q(totalOut)}</td>
                          <td style={{ textAlign: 'right', color: 'var(--text)', fontWeight: 600 }} className="tabular">{q(closing)}</td>
                          <td></td>
                        </tr>
                      </tfoot>
                    </table>
                  </div>
                </>
              );
            })()
          )}

          {ranId === activeId && activeSource === 'reorder' && !loading && (
            <>
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>Items below reorder level</span><span className="tabular">{(reorderQuery.data ?? []).length}</span></div>
              <div className="scroll-x" style={{ marginTop: 16 }}>
                <table>
                  <thead><tr><th>Item</th><th style={{ textAlign: 'right' }}>On Hand</th><th style={{ textAlign: 'right' }}>Reorder Level</th><th style={{ textAlign: 'right' }}>Short By</th></tr></thead>
                  <tbody>
                    {(reorderQuery.data ?? []).map((r) => (
                      <tr key={r.productId}><td style={{ color: 'var(--text)' }}>{r.productName}</td><td style={{ textAlign: 'right', color: 'var(--danger)' }} className="tabular">{r.currentBalance}</td><td style={{ textAlign: 'right' }} className="tabular">{r.reorderLevel}</td><td style={{ textAlign: 'right', color: 'var(--danger)' }} className="tabular">{r.shortBy}</td></tr>
                    ))}
                    {(reorderQuery.data?.length ?? 0) === 0 && <tr><td colSpan={4} className="muted" style={{ textAlign: 'center', padding: 30 }}>All items above reorder level.</td></tr>}
                  </tbody>
                  <tfoot><tr><td style={{ color: 'var(--text)', fontWeight: 600 }}>Total</td><td></td><td></td><td style={{ textAlign: 'right', color: 'var(--danger)', fontWeight: 600 }} className="tabular">{(reorderQuery.data ?? []).reduce((s, r) => s + r.shortBy, 0)}</td></tr></tfoot>
                </table>
              </div>
            </>
          )}

          {ranId === activeId && activeSource === 'trial-balance' && !loading && (
            <>
              <div className="scroll-x">
                <table>
                  <thead><tr><th>Account</th><th>Type</th><th style={{ textAlign: 'right' }}>Debit</th><th style={{ textAlign: 'right' }}>Credit</th></tr></thead>
                  <tbody>
                    {(f.breakdown === 'Group'
                      ? ((trialQuery.data?.groupedRows?.length ? trialQuery.data.groupedRows : trialQuery.data?.rows) ?? [])
                      : (trialQuery.data?.rows ?? [])
                    ).map((r) => (
                      <tr key={`${r.isGroup ? 'g' : 'l'}-${r.accountId}-${r.level}`} style={r.isGroup ? { fontWeight: 600, background: 'var(--surface2)' } : undefined}>
                        <td style={{ paddingLeft: 8 + r.level * 16, color: 'var(--text)' }}>
                          {r.level > 0 && <span style={{ color: 'var(--text-faint)', marginRight: 6 }}>·</span>}
                          {r.accountName}
                        </td>
                        <td>{r.accountType}</td>
                        <td style={{ textAlign: 'right' }} className="tabular">{r.debit > 0 ? formatRs(r.debit) : '—'}</td>
                        <td style={{ textAlign: 'right' }} className="tabular">{r.credit > 0 ? formatRs(r.credit) : '—'}</td>
                      </tr>
                    ))}
                    {((trialQuery.data?.groupedRows?.length ?? 0) === 0 && (trialQuery.data?.rows.length ?? 0) === 0) && <tr><td colSpan={4} className="muted" style={{ textAlign: 'center', padding: 30 }}>Nothing posted yet.</td></tr>}
                  </tbody>
                  <tfoot><tr><td style={{ color: 'var(--text)', fontWeight: 600 }}>Total</td><td></td><td style={{ textAlign: 'right' }} className="tabular">{formatRs(trialQuery.data?.totalDebit ?? 0)}</td><td style={{ textAlign: 'right' }} className="tabular">{formatRs(trialQuery.data?.totalCredit ?? 0)}</td></tr></tfoot>
                </table>
              </div>
              <div className="pl-row net"><span>Total</span><span className="tabular" style={{ color: trialQuery.data && trialQuery.data.totalDebit === trialQuery.data.totalCredit ? 'var(--success)' : 'var(--danger)' }}>{formatRs(trialQuery.data?.totalDebit)} / {formatRs(trialQuery.data?.totalCredit)}</span></div>
            </>
          )}

          {ranId === activeId && activeSource === 'profit-loss' && !loading && (f.view === 'Horizontal' ? (
            <>
              {/* Horizontal (T-format): income on the left, expenses on the
                  right, the net result spanning both underneath. Both sides
                  are boxed tables so the statement reads as cleanly as the
                  balance sheet does in this orientation. */}
              <div className="pl-grid">
                <table className="pl-table">
                  <thead><tr><th>Income</th><th style={{ textAlign: 'right' }}>Amount</th></tr></thead>
                  <tbody>
                    {f.breakdown === 'Group' ? groupRowsHtml(pnlQuery.data?.incomeRows) : flatLinesHtml(pnlQuery.data?.incomeLines)}
                    {(pnlQuery.data?.incomeLines.length ?? 0) === 0 && (
                      <tr><td colSpan={2} className="muted" style={{ textAlign: 'center', padding: 14 }}>No income posted in this range.</td></tr>
                    )}
                    <tr className="pl-tot"><td>Total Income</td><td className="tabular" style={{ textAlign: 'right' }}>{formatRs(pnlQuery.data?.totalIncome)}</td></tr>
                  </tbody>
                </table>
                <table className="pl-table">
                  <thead><tr><th>Expenses</th><th style={{ textAlign: 'right' }}>Amount</th></tr></thead>
                  <tbody>
                    {f.breakdown === 'Group' ? groupRowsHtml(pnlQuery.data?.expenseRows, true) : flatLinesHtml(pnlQuery.data?.expenseLines, true)}
                    {(pnlQuery.data?.expenseLines.length ?? 0) === 0 && (
                      <tr><td colSpan={2} className="muted" style={{ textAlign: 'center', padding: 14 }}>No expenses posted in this range.</td></tr>
                    )}
                    <tr className="pl-tot"><td>Total Expenses</td><td className="tabular" style={{ textAlign: 'right' }}>– {formatRs(pnlQuery.data?.totalExpenses)}</td></tr>
                  </tbody>
                </table>
              </div>
              {pnlQuery.data?.grossProfit != null && (
                <div className="pl-row">
                  <span>Gross Profit / (Loss) <span className="muted" style={{ fontSize: 11 }}>Trading accounts</span></span>
                  <span className="tabular" style={{ fontWeight: 600, color: (pnlQuery.data?.grossProfit ?? 0) >= 0 ? 'var(--success)' : 'var(--danger)' }}>{formatRs(pnlQuery.data.grossProfit)}</span>
                </div>
              )}
              <div className="pl-row net"><span>Net Profit / (Loss)</span><span className="tabular" style={{ color: (pnlQuery.data?.netProfit ?? 0) >= 0 ? 'var(--success)' : 'var(--danger)' }}>{formatRs(pnlQuery.data?.netProfit)}</span></div>
            </>
          ) : (
            <>
              <div className="pl-section">
                <div className="pl-label">Income</div>
                {f.breakdown === 'Group' ? groupRowsDivs(pnlQuery.data?.incomeRows) : flatLinesDivs(pnlQuery.data?.incomeLines)}
                {(pnlQuery.data?.incomeLines.length ?? 0) === 0 && <div className="page-sub">No income posted in this range.</div>}
                <div className="pl-row net"><span>Total Income</span><span className="tabular">{formatRs(pnlQuery.data?.totalIncome)}</span></div>
              </div>
              <div className="pl-section">
                <div className="pl-label">Expenses</div>
                {f.breakdown === 'Group' ? groupRowsDivs(pnlQuery.data?.expenseRows, true) : flatLinesDivs(pnlQuery.data?.expenseLines, true)}
                {(pnlQuery.data?.expenseLines.length ?? 0) === 0 && <div className="page-sub">No expenses posted in this range.</div>}
                <div className="pl-row net"><span>Total Expenses</span><span className="tabular">– {formatRs(pnlQuery.data?.totalExpenses)}</span></div>
                {pnlQuery.data?.grossProfit != null && (
                  <div className="pl-row"><span>Gross Profit / (Loss)</span><span className="tabular" style={{ fontWeight: 600, color: (pnlQuery.data?.grossProfit ?? 0) >= 0 ? 'var(--success)' : 'var(--danger)' }}>{formatRs(pnlQuery.data.grossProfit)}</span></div>
                )}
                <div className="pl-row net"><span>Net Profit / (Loss)</span><span className="tabular" style={{ color: (pnlQuery.data?.netProfit ?? 0) >= 0 ? 'var(--success)' : 'var(--danger)' }}>{formatRs(pnlQuery.data?.netProfit)}</span></div>
              </div>
            </>
          ))}

          {ranId === activeId && activeSource === 'balance-sheet' && !loading && (
            <>
              {f.view === 'Horizontal' ? (
                /* Horizontal (T-format): assets on the left, liabilities and
                   equity on the right. */
                <div className="bs-grid">
                  <div className="pl-section">
                    <table className="bs-table">
                      <thead><tr><th>Assets</th><th style={{ textAlign: 'right' }}>Amount</th></tr></thead>
                      <tbody>
                        {f.breakdown === 'Group' ? groupRowsHtml(sheetQuery.data?.assetRows) : flatLinesHtml(sheetQuery.data?.assetLines)}
                        {(sheetQuery.data?.assetLines.length ?? 0) === 0 && (
                          <tr><td colSpan={2} className="muted" style={{ textAlign: 'center', padding: 14 }}>No assets.</td></tr>
                        )}
                        <tr className="bs-tot"><td>Total Assets</td><td className="tabular" style={{ textAlign: 'right' }}>{formatRs(sheetQuery.data?.totalAssets)}</td></tr>
                      </tbody>
                    </table>
                  </div>
                  <div className="pl-section">
                    <table className="bs-table">
                      <thead><tr><th>Liabilities and Stockholders' Equity</th><th style={{ textAlign: 'right' }}>Amount</th></tr></thead>
                      <tbody>
                        <tr className="bs-sub"><td colSpan={2}>Liabilities</td></tr>
                        {f.breakdown === 'Group' ? groupRowsHtml(sheetQuery.data?.liabilityRows) : flatLinesHtml(sheetQuery.data?.liabilityLines)}
                        {(sheetQuery.data?.liabilityLines.length ?? 0) === 0 && (
                          <tr><td colSpan={2} className="muted" style={{ textAlign: 'center', padding: 14 }}>No liabilities.</td></tr>
                        )}
                        <tr className="bs-tot"><td>Total Liabilities</td><td className="tabular" style={{ textAlign: 'right' }}>{formatRs(sheetQuery.data?.totalLiabilities)}</td></tr>
                        <tr className="bs-sub"><td colSpan={2}>Stockholders' Equity</td></tr>
                        {f.breakdown === 'Group' ? groupRowsHtml(sheetQuery.data?.equityRows) : flatLinesHtml(sheetQuery.data?.equityLines)}
                        <tr><td>Retained Earnings</td><td className="tabular" style={{ textAlign: 'right' }}>{formatRs(sheetQuery.data?.retainedEarnings)}</td></tr>
                        <tr className="bs-tot"><td>Total Equity</td><td className="tabular" style={{ textAlign: 'right' }}>{formatRs(sheetQuery.data ? sheetQuery.data.totalEquity + sheetQuery.data.retainedEarnings : undefined)}</td></tr>
                        <tr className="bs-tot bs-outer"><td>Total Liabilities &amp; Equity</td><td className="tabular" style={{ textAlign: 'right' }}>{formatRs(sheetQuery.data?.totalLiabilitiesAndEquity)}</td></tr>
                      </tbody>
                    </table>
                  </div>
                </div>
              ) : (
                /* Vertical statement: assets, then liabilities, then equity —
                   read top to bottom in one column. */
                <>
                  <div className="pl-section">
                    <table className="bs-table">
                      <thead><tr><th>Assets</th><th style={{ textAlign: 'right' }}>Amount</th></tr></thead>
                      <tbody>
                        {f.breakdown === 'Group' ? groupRowsHtml(sheetQuery.data?.assetRows) : flatLinesHtml(sheetQuery.data?.assetLines)}
                        {(sheetQuery.data?.assetLines.length ?? 0) === 0 && (
                          <tr><td colSpan={2} className="muted" style={{ textAlign: 'center', padding: 14 }}>No assets.</td></tr>
                        )}
                        <tr className="bs-tot"><td>Total Assets</td><td className="tabular" style={{ textAlign: 'right' }}>{formatRs(sheetQuery.data?.totalAssets)}</td></tr>
                      </tbody>
                    </table>
                  </div>
                  <div className="pl-section">
                    <table className="bs-table">
                      <thead><tr><th>Liabilities</th><th style={{ textAlign: 'right' }}>Amount</th></tr></thead>
                      <tbody>
                        {f.breakdown === 'Group' ? groupRowsHtml(sheetQuery.data?.liabilityRows) : flatLinesHtml(sheetQuery.data?.liabilityLines)}
                        {(sheetQuery.data?.liabilityLines.length ?? 0) === 0 && (
                          <tr><td colSpan={2} className="muted" style={{ textAlign: 'center', padding: 14 }}>No liabilities.</td></tr>
                        )}
                        <tr className="bs-tot"><td>Total Liabilities</td><td className="tabular" style={{ textAlign: 'right' }}>{formatRs(sheetQuery.data?.totalLiabilities)}</td></tr>
                      </tbody>
                    </table>
                  </div>
                  <div className="pl-section">
                    <table className="bs-table">
                      <thead><tr><th>Stockholders' Equity</th><th style={{ textAlign: 'right' }}>Amount</th></tr></thead>
                      <tbody>
                        {f.breakdown === 'Group' ? groupRowsHtml(sheetQuery.data?.equityRows) : flatLinesHtml(sheetQuery.data?.equityLines)}
                        <tr><td>Retained Earnings</td><td className="tabular" style={{ textAlign: 'right' }}>{formatRs(sheetQuery.data?.retainedEarnings)}</td></tr>
                        <tr className="bs-tot"><td>Total Equity</td><td className="tabular" style={{ textAlign: 'right' }}>{formatRs(sheetQuery.data ? sheetQuery.data.totalEquity + sheetQuery.data.retainedEarnings : undefined)}</td></tr>
                        <tr className="bs-tot bs-outer"><td>Total Liabilities &amp; Equity</td><td className="tabular" style={{ textAlign: 'right' }}>{formatRs(sheetQuery.data?.totalLiabilitiesAndEquity)}</td></tr>
                      </tbody>
                    </table>
                  </div>
                </>
              )}
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>Balance</span><span className="tabular" style={{ color: sheetQuery.data && Math.abs(sheetQuery.data.totalAssets - sheetQuery.data.totalLiabilitiesAndEquity) < 0.01 ? 'var(--success)' : 'var(--danger)' }}>{sheetQuery.data ? (Math.abs(sheetQuery.data.totalAssets - sheetQuery.data.totalLiabilitiesAndEquity) < 0.01 ? 'Balanced' : 'Out of balance') : '—'}</span></div>
            </>
          )}

          {ranId === activeId && activeSource === 'kot-history' && !loading && (
            <>
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>KOTs printed</span><span className="tabular">{kotQuery.data?.printCount ?? 0}</span></div>
              <div className="scroll-x" style={{ marginTop: 16 }}>
                <table>
                  <thead><tr><th>Printed At</th><th>Order</th><th>Table</th><th>Station</th><th>User</th><th>Type</th><th>Order Status</th><th>Items</th></tr></thead>
                  <tbody>
                    {(kotQuery.data?.rows ?? []).map((r) => (
                      <tr key={r.printedAtUtc + r.orderNumber}><td className="tabular">{formatDateTime(r.printedAtUtc)}</td><td style={{ color: 'var(--text)' }}>{r.orderNumber}</td><td>{r.tableName ?? '—'}</td><td>{r.station}</td><td>{r.cashierName ?? '—'}</td><td>{r.isReprint ? 'Reprint' : 'Print'}</td><td>{r.orderStatus}</td><td>{r.lines.map((l) => `${l.quantity} × ${l.productName}${l.note ? ` (${l.note})` : ''}`).join(', ')}</td></tr>
                    ))}
                    {(kotQuery.data?.rows.length ?? 0) === 0 && <tr><td colSpan={8} className="muted" style={{ textAlign: 'center', padding: 30 }}>No KOTs printed in this range.</td></tr>}
                  </tbody>
                </table>
              </div>
            </>
          )}

          {ranId === activeId && activeSource === 'kot-product-search' && !loading && (
            <>
              <div className="pl-row net" style={{ borderTop: 'none' }}>
                <span>KOTs containing {kotProductQuery.data?.productName}</span>
                <span className="tabular">{kotProductQuery.data?.rowCount ?? 0}</span>
              </div>
              {!f.productId && <div className="muted" style={{ padding: 24, textAlign: 'center' }}>Open Filters and pick a product.</div>}
              {f.productId && (
                <div className="scroll-x" style={{ marginTop: 16 }}>
                  <table>
                    <thead><tr><th>Printed At</th><th>Order</th><th>Table</th><th>Station</th><th>Qty</th><th>User</th><th>Type</th><th>Order Status</th></tr></thead>
                    <tbody>
                      {(kotProductQuery.data?.rows ?? []).map((r) => (
                        <tr key={r.printedAtUtc + r.orderNumber}><td className="tabular">{formatDateTime(r.printedAtUtc)}</td><td style={{ color: 'var(--text)' }}>{r.orderNumber}</td><td>{r.tableName ?? '—'}</td><td>{r.station}</td><td className="tabular">{r.quantity}</td><td>{r.userName ?? '—'}</td><td>{r.isReprint ? 'Reprint' : 'Print'}</td><td>{r.orderStatus}</td></tr>
                      ))}
                      {(kotProductQuery.data?.rows.length ?? 0) === 0 && <tr><td colSpan={8} className="muted" style={{ textAlign: 'center', padding: 30 }}>No KOTs for this product in the range.</td></tr>}
                    </tbody>
                  </table>
                </div>
              )}
            </>
          )}

          {ranId === activeId && activeSource === 'kot-timeline' && !loading && (
            <>
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>KOTs in range</span><span className="tabular">{kotTimelineQuery.data?.rowCount ?? 0}</span></div>
              {(kotTimelineQuery.data?.rows ?? []).map((r) => (
                <div className="pl-section" key={r.orderId} style={{ marginTop: 12 }}>
                  <div className="pl-section-head">
                    <span style={{ color: 'var(--text)' }}>{r.orderNumber}</span>
                    <span className="muted">{r.orderType} · {r.tableName ?? 'Counter'}</span>
                    <span className="kt-badge kt-badge-{r.status}">{r.status}</span>
                    <span style={{ marginLeft: 'auto' }} className="tabular">{formatRs(r.grandTotalAmount)}</span>
                  </div>
                  <div className="pl-section-sub muted">
                    Opened {formatDateTime(r.openedAtUtc)} · User: {r.userName ?? '—'}{r.billNo ? ` · Bill ${r.billNo}` : ''}{r.terminalName ? ` · ${r.terminalName}` : ''}{r.closedAtUtc ? ` · Closed ${formatDateTime(r.closedAtUtc)}` : ''}
                  </div>
                  <div className="scroll-x" style={{ marginTop: 8 }}>
                    <table>
                      <thead><tr><th>Time</th><th>Event</th><th>By</th></tr></thead>
                      <tbody>
                        {r.events.map((e, i) => (
                          <tr key={i}><td className="tabular">{formatDateTime(e.timeUtc)}</td><td className="kt-ev-{e.kind}">{e.text}</td><td>{e.actor ?? '—'}</td></tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                </div>
              ))}
              {(kotTimelineQuery.data?.rows.length ?? 0) === 0 && <div className="muted" style={{ padding: 24, textAlign: 'center' }}>No KOTs in this range.</div>}
            </>
          )}

          {ranId === activeId && activeSource === 'recipe-sourcing' && !loading && (
            <>
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>Recipes</span><span className="tabular">{recipeQuery.data?.recipeCount ?? 0}</span></div>
              {(recipeQuery.data?.recipes ?? []).map((r) => (
                <div className="pl-section" key={r.recipeId}>
                  <div className="pl-label">{r.recipeName}<span className="tabular" style={{ float: 'right', fontWeight: 600 }}>Unit Cost {formatRs(r.unitCost)}</span></div>
                  <div className="scroll-x">
                    <table>
                      <thead><tr><th>Ingredient</th><th style={{ textAlign: 'right' }}>Qty</th><th>Unit</th><th style={{ textAlign: 'right' }}>Rate</th><th style={{ textAlign: 'right' }}>Line Cost</th><th style={{ textAlign: 'right' }}>On Hand</th></tr></thead>
                      <tbody>
                        {r.ingredients.map((i) => (
                          <tr key={i.ingredientId}><td style={{ color: 'var(--text)' }}>{i.ingredientName}</td><td style={{ textAlign: 'right' }} className="tabular">{i.quantity}</td><td>{i.unitName}</td><td style={{ textAlign: 'right' }} className="tabular">{formatRs(i.rate)}</td><td style={{ textAlign: 'right' }} className="tabular">{formatRs(i.lineCost)}</td><td style={{ textAlign: 'right' }} className="tabular">{i.onHand}</td></tr>
                        ))}
                        {r.ingredients.length === 0 && <tr><td colSpan={6} className="muted" style={{ textAlign: 'center', padding: 20 }}>No ingredients defined.</td></tr>}
                      </tbody>
                    </table>
                  </div>
                </div>
              ))}
              {(recipeQuery.data?.recipes.length ?? 0) === 0 && <div className="empty-state"><span className="muted">No recipe products yet.</span></div>}
            </>
          )}

          {ranId === activeId && activeSource === 'sales-collection' && !loading && (
            <>
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>Total Collected</span><span className="tabular">{formatRs(salesCollectionQuery.data?.totalCollected)}</span></div>
              {f.granularity === 'Summary' ? (
                <>
                  <div className="pl-section">
                    <div className="pl-label">By Payment Mode</div>
                    {(salesCollectionQuery.data?.byMode ?? []).map((r) => <div className="pl-row" key={r.paymentMode}><span>{r.paymentMode}</span><span className="tabular">{formatRs(r.amount)}</span></div>)}
                  </div>
                  <div className="pl-section">
                    <div className="pl-label">By Cashier</div>
                    {(salesCollectionQuery.data?.byCashier ?? []).map((r) => <div className="pl-row" key={r.cashierName}><span>{r.cashierName}</span><span className="tabular">{formatRs(r.amount)}</span></div>)}
                  </div>
                </>
              ) : (
                <DataTable
                  cols={[{ label: 'Bill No' }, { label: 'Date' }, { label: 'Mode' }, { label: 'Cashier' }, { label: 'Amount', right: true }]}
                  rows={(salesCollectionQuery.data?.rows ?? []).map((r) => [ts(r.orderNumber), t(formatDateTime(r.paidAtUtc)), t(r.paymentMode), t(r.cashierName), tr(formatRs(r.amount))])}
                  footer={[t('Total'), t(''), t(''), t(''), ts(formatRs(salesCollectionQuery.data?.totalCollected ?? 0))]}
                />
              )}
            </>
          )}

          {ranId === activeId && activeSource === 'sales-book' && !loading && (() => {
              const q = (f.customer ?? '').trim().toLowerCase();
              const rows = (salesBookQuery.data?.rows ?? []).filter((r) => {
                if (!q) return true;
                const name = r.customerName?.toLowerCase() ?? '';
                const bill = r.billNo?.toLowerCase() ?? '';
                return name.includes(q) || bill.includes(q);
              });
              const items = rows.reduce((s, r) => s + r.lineCount, 0);
              const subTotal = rows.reduce((s, r) => s + r.subTotal, 0);
              const discount = rows.reduce((s, r) => s + r.discount, 0);
              const grandTotal = rows.reduce((s, r) => s + r.grandTotal, 0);
              // Rows whose Subtotal doesn't reconcile to Total via discount alone
              // (legacy bills stored VAT-exclusive — VAT was added on top at close).
              const legacyRows = rows.filter((r) => Math.abs(r.subTotal - r.discount - r.grandTotal) > 1).length;
              return (
                <>
                  <div className="pl-row net" style={{ borderTop: 'none' }}><span>{(f.includeCreditNotes ? 'Bills + credit notes' : 'Bills')} ({rows.length})</span><span className="tabular">{formatRs(grandTotal)}</span></div>
                  {f.granularity === 'Detail' ? (
                    // Detail: one block per bill — the header carries the same
                    // facts the Summary row shows (when, which bill, who paid,
                    // remark), then that bill's own items underneath. Summary
                    // keeps the one-row-per-bill table untouched below.
                    rows.map((r) => (
                      <div className="pl-section" key={r.orderId}>
                        <div className="pl-label">
                          {formatDate(r.closedAtUtc)} {formatTime(r.closedAtUtc)} · {r.billNo ?? '—'}
                          {IS_CANTEEN && r.orderNumber && r.orderNumber !== r.billNo ? ` · ${r.orderNumber}` : ''}
                        </div>
                        <div className="page-sub">
                          {r.terminalName ?? '—'} · {r.customerName ?? '—'} · {r.paymentModes ?? '—'} · {r.lineCount} item{r.lineCount === 1 ? '' : 's'}
                          {r.remarks ? ` · ${r.remarks}` : ''}
                        </div>
                        {r.lines && r.lines.length > 0 ? (
                          <DataTable
                            cols={[
                              { label: 'Item' },
                              { label: 'Qty', right: true },
                              { label: 'Rate', right: true },
                              { label: 'Amount', right: true },
                            ]}
                            rows={r.lines.map((l) => [
                              ts(l.productName),
                              tr(String(l.quantity)),
                              tr(formatRs(l.unitPrice)),
                              tr(formatRs(l.amount)),
                            ])}
                            footer={[t('Bill Total'), tr(String(r.lineCount)), t(''), ts(formatRs(r.grandTotal))]}
                          />
                        ) : (
                          <div className="muted" style={{ fontSize: 12, padding: '4px 2px' }}>
                            No item lines recorded for this bill.
                          </div>
                        )}
                      </div>
                    ))
                  ) : (
                  <DataTable
                    stickyLast
                    cols={[
                      { label: 'BS Date' },
                      { label: 'AD Date' },
                      { label: 'Time' },
                      { label: 'Bill No' },
                      // Canteen: the token/order number is what the counter and
                      // the kitchen actually work from — surfaced next to the
                      // bill number. Hidden on the POS edition, where the same
                      // value would just be an unexplained "Order No".
                      ...(IS_CANTEEN ? [{ label: 'Token' }] : []),
                      { label: 'Terminal' },
                      { label: 'Customer' },
                      { label: 'Payment' },
                      { label: 'Remarks' },
                      { label: 'Items', right: true },
                      { label: 'Subtotal', right: true },
                      { label: 'Discount', right: true },
                      { label: 'Total', right: true },
                    ]}
                    rows={rows.map((r) => [
                      t(isoToBsStr(r.closedAtUtc)),
                      t(formatDate(r.closedAtUtc)),
                      t(formatTime(r.closedAtUtc)),
                      ts(r.billNo ?? '—'),
                      ...(IS_CANTEEN ? [ts(r.orderNumber ?? '—')] : []),
                      t(r.terminalName ?? '—'),
                      t(r.customerName ?? '—'),
                      t(r.paymentModes ?? '—'),
                      t(r.remarks ?? '—'),
                      tr(String(r.lineCount)),
                      tr(formatRs(r.subTotal)),
                      tr(formatRs(r.discount)),
                      ts(formatRs(r.grandTotal)),
                    ])}
                    footer={[
                      t('Total'),
                      t(''),
                      t(''),
                      t(''),
                      ...(IS_CANTEEN ? [t('')] : []),
                      t(''),
                      t(''),
                      t(''),
                      t(''),
                      tr(String(items)),
                      tr(formatRs(subTotal)),
                      tr(discount < 0 ? formatRs(discount) : `–${formatRs(discount)}`),
                      ts(formatRs(grandTotal)),
                    ]}
                  />
                  )}
                  {f.includeCreditNotes && (rows.some((r) => r.billNo?.startsWith('CN')) ? (
                    <div className="muted" style={{ padding: '8px 2px', fontSize: 12 }}>
                      Credit notes (CN) are refunds against paid bills, shown as negative amounts — the total above is
                      money collected minus refunds.
                    </div>
                  ) : null)}
                  {legacyRows > 0 && (
                    <div className="muted" style={{ padding: '8px 2px', fontSize: 12 }}>
                      {legacyRows} bill(s) in this period stored Subtotal exclusive of VAT (VAT added on top when closed),
                      so Subtotal + VAT = Total for them — that is why their Subtotal differs from Total even with zero
                      discount. The Bills total above is the amount actually collected.
                    </div>
                  )}
                </>
              );
            })()}

          {ranId === activeId && activeSource === 'materialized-view' && !loading && (() => {
              const q = (f.customer ?? '').trim().toLowerCase();
              const rows = (materializedQuery.data?.rows ?? []).filter((r) => {
                if (!q) return true;
                const name = r.customerName?.toLowerCase() ?? '';
                const bill = r.billNo?.toLowerCase() ?? '';
                const pan = r.customerPan?.toLowerCase() ?? '';
                return name.includes(q) || bill.includes(q) || pan.includes(q);
              });
              const sum = (fn: (r: MaterializedViewRowDto) => number) => rows.reduce((s, r) => s + fn(r), 0);
              const yn = (b: boolean) => (b ? 'Yes' : 'No');
              return (
                <>
                  <div className="pl-row net" style={{ borderTop: 'none' }}>
                    <span>Bills ({rows.length})</span>
                    <span className="tabular">{formatRs(sum((r) => r.totalAmount))}</span>
                  </div>
                  <DataTable
                    stickyHead
                    cols={[
                      { label: 'Fiscal Year' }, { label: 'Bill No' }, { label: 'Customer Name' }, { label: 'Customer PAN' },
                      { label: 'Bill Date' }, { label: 'Amount', right: true }, { label: 'Discount', right: true },
                      { label: 'Taxable Amount', right: true }, { label: 'Tax Amount', right: true }, { label: 'Total Amount', right: true },
                      { label: 'Sync With IRD' }, { label: 'Bill Printed' }, { label: 'Bill Active' }, { label: 'Printed Time' },
                      { label: 'Print Nos', right: true }, { label: 'Entered By' }, { label: 'Printed By' }, { label: 'Edate' },
                      { label: 'Stamp' }, { label: 'Is Realtime' }, { label: 'Payment Method' }, { label: 'VAT Refund', right: true },
                      { label: 'Transaction Id' },
                    ]}
                    rows={rows.map((r) => [
                      t(r.fiscalYear || '—'), ts(r.billNo || '—'), t(r.customerName), t(r.customerPan),
                      t(r.billDate || (r.stamp ? isoToBsStr(r.stamp) : '—')), tr(formatRs(r.amount)), tr(formatRs(r.discount)), tr(formatRs(r.taxableAmount)),
                      tr(formatRs(r.taxAmount)), ts(formatRs(r.totalAmount)), t(yn(r.syncWithIrd)), t(yn(r.isBillPrinted)),
                      t(yn(r.isBillActive)), t(r.printedTime ? formatTime(r.printedTime) : ''), tr(String(r.printNo)),
                      t(r.enteredBy || '—'), t(r.printedBy || '—'), t(formatDate(r.edate)), t(formatDateTime(r.stamp)),
                      t(yn(r.isRealtime)), t(r.paymentMethod || '—'), tr(formatRs(r.vatRefundAmount)), t(r.transactionId),
                    ])}
                    footer={[
                      ts('Total'), t(''), t(''), t(''), t(''),
                      tr(formatRs(sum((r) => r.amount))), tr(formatRs(sum((r) => r.discount))), tr(formatRs(sum((r) => r.taxableAmount))),
                      tr(formatRs(sum((r) => r.taxAmount))), ts(formatRs(sum((r) => r.totalAmount))), t(''), t(''), t(''), t(''),
                      tr(String(sum((r) => r.printNo))), t(''), t(''), t(''), t(''), t(''), t(''),
                      tr(formatRs(sum((r) => r.vatRefundAmount))), t(''),
                    ]}
                  />
                </>
              );
            })()}

          {ranId === activeId && activeSource === 'sales-forecast' && !loading && (() => {
              const d = salesForecastQuery.data;
              const rows = d?.rows ?? [];
              const max = Math.max(1, ...rows.map((r) => r.predictedAmount));
              return (
                <>
                  <div className="pl-row net" style={{ borderTop: 'none' }}>
                    <span>Next {rows.length} days forecast</span>
                    <span className="tabular">{formatRs(d?.totalPredicted ?? 0)}</span>
                  </div>
                  <div className="fc-bars">
                    {rows.map((r) => (
                      <div className="fc-col" key={r.date} title={`${r.dayOfWeek} - ${formatRs(r.predictedAmount)}`}>
                        <div className="fc-amt">{formatRsCompact(r.predictedAmount)}</div>
                        <div className="fc-bar-wrap">
                          <div className={`fc-bar${r.isWeekend ? ' weekend' : ''}`} style={{ height: `${Math.max(2, (r.predictedAmount / max) * 100)}%` }} />
                        </div>
                        <div className="fc-lbl">{r.dayOfWeek.slice(0, 3)}</div>
                        <div className="fc-sub">{isoToBsStr(r.date)}</div>
                      </div>
                    ))}
                  </div>
                  <DataTable
                    cols={[
                      { label: 'Date (BS)' }, { label: 'Day' }, { label: 'Predicted Sales', right: true },
                      { label: 'Est. Orders', right: true }, { label: 'Same-Day Avg', right: true }, { label: 'Data Points', right: true },
                    ]}
                    rows={rows.map((r: SalesForecastDayDto) => [
                      ts(isoToBsStr(r.date)), t(r.dayOfWeek), ts(formatRs(r.predictedAmount)),
                      tr(String(r.predictedOrders)), tr(formatRs(r.basisAmount)), tr(String(r.sampleCount)),
                    ])}
                    footer={[
                      ts('Total'), t(''), ts(formatRs(d?.totalPredicted ?? 0)),
                      tr(String(rows.reduce((s, r) => s + r.predictedOrders, 0))), t(''), t(''),
                    ]}
                  />
                  {d && (
                    <div className="page-sub" style={{ marginTop: 8 }}>
                      Learned from {d.historyDays} days ({formatDate(d.fromDate)} – {formatDate(d.toDate)}): {formatRs(d.historyTotal)} total,{' '}
                      {formatRs(d.historyAvgDaily)}/day. Recent trend {d.trendPercent >= 0 ? '+' : ''}{d.trendPercent}%. {d.method}
                    </div>
                  )}
                </>
              );
            })()}

          {ranId === activeId && activeSource === 'sales-profitability' && !loading && (() => {
              const rows = profitabilityQuery.data?.rows ?? [];
              const totalQty = rows.reduce((s, r) => s + r.quantity, 0);
              const rev = profitabilityQuery.data?.totalRevenue ?? 0;
              const cogs = profitabilityQuery.data?.totalCogs ?? 0;
              const gp = profitabilityQuery.data?.totalGrossProfit ?? 0;
              const margin = rev > 0 ? Math.round((gp / rev) * 10000) / 100 : 0;
              return (
                <>
                  <div className="pl-row net" style={{ borderTop: 'none' }}><span>Gross Profit</span><span className="tabular" style={{ color: gp >= 0 ? 'var(--success)' : 'var(--danger)' }}>{formatRs(gp)}</span></div>
                  <DataTable
                    cols={[{ label: 'Item' }, { label: 'Qty', right: true }, { label: 'Revenue', right: true }, { label: 'COGS', right: true }, { label: 'Gross Profit', right: true }, { label: 'Profit %', right: true }]}
                    rows={rows.map((r) => [ts(r.productName), tr(String(r.quantity)), tr(formatRs(r.revenue)), tr(formatRs(r.cogs)), ts(formatRs(r.grossProfit)), tr(`${r.marginPercent}%`)])}
                    footer={[ts('Total'), tr(String(totalQty)), tr(formatRs(rev)), tr(formatRs(cogs)), ts(formatRs(gp)), ts(`${margin}%`)]}
                  />
                </>
              );
            })()}

          {ranId === activeId && activeSource === 'sales-ranking' && !loading && (() => {
              const rows = rankingQuery.data?.rows ?? [];
              return (
                <>
                  <div className="pl-row net" style={{ borderTop: 'none' }}><span>Items sold ({rows.length})</span><span className="tabular">{formatRs(rows.reduce((s, r) => s + r.amount, 0))}</span></div>
                  <DataTable
                    cols={[{ label: 'Item' }, { label: 'Qty', right: true }, { label: 'Amount', right: true }]}
                    rows={rows.map((r) => [ts(r.productName), tr(String(r.quantity)), tr(formatRs(r.amount))])}
                    footer={[t('Total'), tr(String(rows.reduce((s, r) => s + r.quantity, 0))), ts(formatRs(rows.reduce((s, r) => s + r.amount, 0)))]}
                  />
                </>
              );
            })()}

          {ranId === activeId && activeSource === 'purchase-book' && !loading && (() => {
              const sup = f.supplier ?? '';
              const bookRows = (purchaseBookQuery.data?.rows ?? []).filter((r) => !sup || r.supplierName === sup);
              const lines = (purchaseItemwiseQuery.data?.lines ?? []).filter((l) => !sup || l.supplierName === sup);
              const totalQty = lines.reduce((s, l) => s + l.quantity, 0);
              const invByNo = (() => {
                const m = new Map<string, PurchaseItemwiseLineDto[]>();
                for (const l of lines) {
                  const arr = m.get(l.invoiceNumber);
                  if (arr) arr.push(l);
                  else m.set(l.invoiceNumber, [l]);
                }
                return [...m.entries()].map(([name, ls]) => ({
                  name,
                  supplier: ls[0].supplierName,
                  date: ls[0].invoiceDate,
                  qty: ls.reduce((s, l) => s + l.quantity, 0),
                  amount: ls.reduce((s, l) => s + l.amount, 0),
                  ls,
                })).sort((a, b) => (a.date < b.date ? -1 : 1));
              })();
              const total = (name: string, amt: number) => <div className="pl-row net" style={{ borderTop: 'none' }}><span>{name}</span><span className="tabular">{formatRs(amt)}</span></div>;
              if (f.granularity === 'Summary') {
                if (f.breakdown === 'Supplierwise') {
                  const rows = (() => {
                    const m = new Map<string, PurchaseBookRowDto[]>();
                    for (const r of bookRows) {
                      const arr = m.get(r.supplierName);
                      if (arr) arr.push(r);
                      else m.set(r.supplierName, [r]);
                    }
                    return [...m.entries()].map(([name, rs]) => ({
                      name,
                      bills: rs.length,
                      lineCount: rs.reduce((s, r) => s + r.lineCount, 0),
                      subTotal: rs.reduce((s, r) => s + r.subTotal, 0),
                      discount: rs.reduce((s, r) => s + r.discount, 0),
                      vat: rs.reduce((s, r) => s + r.vat, 0),
                      grandTotal: rs.reduce((s, r) => s + r.grandTotal, 0),
                    })).sort((a, b) => b.grandTotal - a.grandTotal);
                  })();
                  return (
                    <>
                      {total(`Invoices (${bookRows.length})`, bookRows.reduce((s, r) => s + r.grandTotal, 0))}
                      <DataTable
                        cols={[{ label: 'Supplier' }, { label: 'Bills', right: true }, { label: 'Lines', right: true }, { label: 'Subtotal', right: true }, { label: 'VAT', right: true }, { label: 'Total', right: true }]}
                        rows={rows.map((r) => [ts(r.name), tr(String(r.bills)), tr(String(r.lineCount)), tr(formatRs(r.subTotal)), tr(formatRs(r.vat)), ts(formatRs(r.grandTotal))])}
                        footer={[t('Total'), tr(String(bookRows.length)), tr(String(bookRows.reduce((s, r) => s + r.lineCount, 0))), tr(formatRs(bookRows.reduce((s, r) => s + r.subTotal, 0))), tr(formatRs(bookRows.reduce((s, r) => s + r.vat, 0))), ts(formatRs(bookRows.reduce((s, r) => s + r.grandTotal, 0)))]}
                      />
                    </>
                  );
                }
                return (
                  <>
                    {total(`Invoices (${bookRows.length})`, bookRows.reduce((s, r) => s + r.grandTotal, 0))}
                    <DataTable
                      cols={[{ label: 'Invoice No' }, { label: 'Date' }, { label: 'Supplier' }, { label: 'Items', right: true }, { label: 'Subtotal', right: true }, { label: 'Discount', right: true }, { label: 'VAT', right: true }, { label: 'Total', right: true }]}
                      rows={bookRows.map((r) => [ts(r.invoiceNumber), t(dateSpan(r.invoiceDate)), ts(r.supplierName), tr(String(r.lineCount)), tr(formatRs(r.subTotal)), tr(formatRs(r.discount)), tr(formatRs(r.vat)), ts(formatRs(r.grandTotal))])}
                      footer={[t('Total'), t(''), t(''), tr(String(bookRows.reduce((s, r) => s + r.lineCount, 0))), tr(formatRs(bookRows.reduce((s, r) => s + r.subTotal, 0))), tr(formatRs(bookRows.reduce((s, r) => s + r.discount, 0))), tr(formatRs(bookRows.reduce((s, r) => s + r.vat, 0))), ts(formatRs(bookRows.reduce((s, r) => s + r.grandTotal, 0)))]}
                    />
                  </>
                );
              }
              if (f.breakdown === 'Supplierwise') {
                const suppliers = (() => {
                  const m = new Map<string, typeof invByNo>();
                  for (const inv of invByNo) {
                    const arr = m.get(inv.supplier);
                    if (arr) arr.push(inv);
                    else m.set(inv.supplier, [inv]);
                  }
                  return [...m.entries()].map(([name, invs]) => ({ name, qty: invs.reduce((s, r) => s + r.qty, 0), amount: invs.reduce((s, r) => s + r.amount, 0), invs })).sort((a, b) => b.amount - a.amount);
                })();
                return (
                  <>
                    {total(`Invoices (${invByNo.length}) · ${totalQty} qty`, invByNo.reduce((s, r) => s + r.amount, 0))}
                    {suppliers.map((s) => (
                      <div className="pl-section" key={s.name}>
                        <div className="pl-label">{s.name}<span className="tabular" style={{ float: 'right', fontWeight: 600 }}>{s.invs.length} invoices · {s.qty} qty · {formatRs(s.amount)}</span></div>
                        {s.invs.map((inv) => (
                          <div className="pl-section" key={inv.name}>
                            <div className="pl-label">Invoice {inv.name}<span className="tabular" style={{ float: 'right', fontWeight: 600 }}>{formatRs(inv.amount)}</span></div>
                            <div className="page-sub">{dateSpan(inv.date)} · {inv.ls.length} items</div>
                            <DataTable
                              cols={[{ label: 'Item' }, { label: 'Qty', right: true }, { label: 'Rate', right: true }, { label: 'Amount', right: true }]}
                              rows={inv.ls.map((l) => [ts(l.productName ?? 'Expense'), tr(String(l.quantity)), tr(formatRs(l.rate)), tr(formatRs(l.amount))])}
                              footer={[t('Invoice Total'), tr(String(inv.qty)), t(''), ts(formatRs(inv.amount))]}
                            />
                          </div>
                        ))}
                      </div>
                    ))}
                  </>
                );
              }
              const byDate = (() => {
                const m = new Map<string, typeof invByNo>();
                for (const inv of invByNo) {
                  const arr = m.get(dateSpan(inv.date));
                  if (arr) arr.push(inv);
                  else m.set(dateSpan(inv.date), [inv]);
                }
                return [...m.entries()].map(([date, invs]) => ({
                  date,
                  qty: invs.reduce((s, r) => s + r.qty, 0),
                  amount: invs.reduce((s, r) => s + r.amount, 0),
                  invs,
                })).sort((a, b) => (a.date < b.date ? -1 : 1));
              })();
              return (
                <>
                  {total(`Invoices (${invByNo.length}) · ${totalQty} qty`, invByNo.reduce((s, r) => s + r.amount, 0))}
                  {byDate.map((d) => (
                    <div className="pl-section" key={d.date}>
                      <div className="pl-label">{d.date}<span className="tabular" style={{ float: 'right', fontWeight: 600 }}>{d.invs.length} invoices · {d.qty} qty · {formatRs(d.amount)}</span></div>
                      {d.invs.map((inv) => (
                        <div className="pl-section" key={inv.name}>
                          <div className="pl-label">Invoice {inv.name}<span className="tabular" style={{ float: 'right', fontWeight: 600 }}>{formatRs(inv.amount)}</span></div>
                          <div className="page-sub">{dateSpan(inv.date)} · {inv.ls.length} items{inv.supplier ? ` · ${inv.supplier}` : ''}</div>
                          <DataTable
                            cols={[{ label: 'Item' }, { label: 'Qty', right: true }, { label: 'Rate', right: true }, { label: 'Amount', right: true }]}
                            rows={inv.ls.map((l) => [ts(l.productName ?? 'Expense'), tr(String(l.quantity)), tr(formatRs(l.rate)), tr(formatRs(l.amount))])}
                            footer={[t('Invoice Total'), tr(String(inv.qty)), t(''), ts(formatRs(inv.amount))]}
                          />
                        </div>
                      ))}
                    </div>
                  ))}
                </>
              );
            })()}

          {ranId === activeId && activeSource === 'purchase-itemwise' && !loading && (() => {
              const lines = (purchaseItemwiseQuery.data?.lines ?? []).filter((l) => !f.supplier || l.supplierName === f.supplier);
              const totalQty = lines.reduce((s, l) => s + l.quantity, 0);
              const totalAmount = lines.reduce((s, l) => s + l.amount, 0);
              const total = (name: string, qty: number) => <div className="pl-row net" style={{ borderTop: 'none' }}><span>{name}</span><span className="tabular">{qty}</span></div>;
              const groupBy = (key: (l: PurchaseItemwiseLineDto) => string) => {
                const m = new Map<string, PurchaseItemwiseLineDto[]>();
                for (const l of lines) {
                  const k = key(l);
                  const arr = m.get(k);
                  if (arr) arr.push(l);
                  else m.set(k, [l]);
                }
                return [...m.entries()].map(([name, ls]) => ({
                  name,
                  qty: ls.reduce((s, l) => s + l.quantity, 0),
                  amount: ls.reduce((s, l) => s + l.amount, 0),
                  bills: new Set(ls.map((l) => l.invoiceNumber)).size,
                  ls,
                })).sort((a, b) => b.amount - a.amount);
              };
              if (lines.length === 0) {
                return <div className="empty-state"><span className="muted">No purchases in this range.</span></div>;
              }
              const invoicesByDate = (() => {
                const m = new Map<string, { name: string; qty: number; amount: number; ls: PurchaseItemwiseLineDto[] }[]>();
                for (const b of groupBy((l) => l.invoiceNumber)) {
                  const d = dateSpan(b.ls[0].invoiceDate);
                  const arr = m.get(d);
                  if (arr) arr.push(b);
                  else m.set(d, [b]);
                }
                return [...m.entries()]
                  .map(([date, invoices]) => ({
                    date,
                    qty: invoices.reduce((s, b) => s + b.qty, 0),
                    amount: invoices.reduce((s, b) => s + b.amount, 0),
                    invoices: invoices.sort((a, b) => (a.ls[0].invoiceDate < b.ls[0].invoiceDate ? -1 : 1)),
                  }))
                  .sort((a, b) => (a.date < b.date ? -1 : 1));
              })();
              const billwiseView = () => (
                <>
                  {total(`Items bought (${lines.length}) · ${totalQty} qty`, totalAmount)}
                  {invoicesByDate.map((d) => (
                    <div className="pl-section" key={d.date}>
                      <div className="pl-label">{d.date}<span className="tabular" style={{ float: 'right', fontWeight: 600 }}>{d.invoices.length} invoices · {d.qty} qty · {formatRs(d.amount)}</span></div>
                      {d.invoices.map((r) => (
                        <div className="pl-section" key={r.name}>
                          <div className="pl-label">Invoice {r.name}<span className="tabular" style={{ float: 'right', fontWeight: 600 }}>{formatRs(r.amount)}</span></div>
                          <div className="page-sub">{r.ls.length} items{r.ls[0].supplierName ? ` · ${r.ls[0].supplierName}` : ''}</div>
                          <DataTable
                            cols={[{ label: 'Item' }, { label: 'Qty', right: true }, { label: 'Rate', right: true }, { label: 'Amount', right: true }]}
                            rows={r.ls.map((l) => [ts(l.productName ?? 'Expense'), tr(String(l.quantity)), tr(formatRs(l.rate)), tr(formatRs(l.amount))])}
                            footer={[t('Invoice Total'), tr(String(r.qty)), t(''), ts(formatRs(r.amount))]}
                          />
                        </div>
                      ))}
                    </div>
                  ))}
                </>
              );
              if (f.granularity === 'Summary') {
                if (f.breakdown === 'Billwise') {
                  return billwiseView();
                }
                if (f.breakdown === 'Category') {
                  const rows = groupBy((l) => l.categoryName ?? 'Uncategorized');
                  return (
                    <>
                      {total(`Items bought (${lines.length}) · ${totalQty} qty`, totalAmount)}
                      <DataTable
                        cols={[{ label: 'Category' }, { label: 'Lines', right: true }, { label: 'Qty', right: true }, { label: 'Amount', right: true }]}
                        rows={rows.map((r) => [ts(r.name), tr(String(r.ls.length)), tr(String(r.qty)), tr(formatRs(r.amount))])}
                        footer={[t('Total'), tr(String(lines.length)), tr(String(totalQty)), ts(formatRs(totalAmount))]}
                      />
                    </>
                  );
                }
                if (f.breakdown === 'Supplierwise') {
                  const rows = groupBy((l) => l.supplierName);
                  return (
                    <>
                      {total(`Items bought (${lines.length}) · ${totalQty} qty`, totalAmount)}
                      <DataTable
                        cols={[{ label: 'Supplier' }, { label: 'Bills', right: true }, { label: 'Lines', right: true }, { label: 'Qty', right: true }, { label: 'Amount', right: true }]}
                        rows={rows.map((r) => [ts(r.name), tr(String(r.bills)), tr(String(r.ls.length)), tr(String(r.qty)), tr(formatRs(r.amount))])}
                        footer={[t('Total'), t(''), tr(String(lines.length)), tr(String(totalQty)), ts(formatRs(totalAmount))]}
                      />
                    </>
                  );
                }
                const rows = groupBy((l) => l.productName ?? 'Expense');
                return (
                  <>
                    {total(`Items bought (${lines.length}) · ${totalQty} qty`, totalAmount)}
                    <DataTable
                      cols={[{ label: 'Item' }, { label: 'Qty', right: true }, { label: 'Amount', right: true }]}
                      rows={rows.map((r) => [ts(r.name), tr(String(r.qty)), tr(formatRs(r.amount))])}
                      footer={[t('Total'), tr(String(totalQty)), ts(formatRs(totalAmount))]}
                    />
                  </>
                );
              }
              if (f.breakdown === 'Billwise') {
                return billwiseView();
              }
              return (
                <>
                  {total(`Items bought (${lines.length}) · ${totalQty} qty`, totalAmount)}
                  <DataTable
                    cols={[{ label: 'Date' }, { label: 'Invoice No' }, { label: 'Item' }, { label: 'Supplier' }, { label: 'Qty', right: true }, { label: 'Rate', right: true }, { label: 'Amount', right: true }]}
                    rows={lines.map((l) => [t(dateSpan(l.invoiceDate)), t(l.invoiceNumber), ts(l.productName ?? 'Expense'), ts(l.supplierName), tr(String(l.quantity)), tr(formatRs(l.rate)), tr(formatRs(l.amount))])}
                    footer={[t('Total'), t(''), t(''), t(''), tr(String(totalQty)), t(''), ts(formatRs(totalAmount))]}
                  />
                </>
              );
            })()}

          {ranId === activeId && activeSource === 'purchase-return' && !loading && (() => {
              const sup = f.supplier ?? '';
              const retRows = (purchaseReturnQuery.data?.rows ?? []).filter((r) => !sup || r.supplierName === sup);
              const sumTotal = retRows.reduce((s, r) => s + r.grandTotal, 0);
              const lineRefs = retRows.flatMap((r) => r.lines.map((l) => ({ ...l, returnNumber: r.returnNumber, supplierName: r.supplierName, returnDate: r.returnDate, originalInvoiceNumber: r.originalInvoiceNumber })));
              const totalQty = lineRefs.reduce((s, l) => s + l.quantity, 0);
              const tot = (name: string, amt: number) => <div className="pl-row net" style={{ borderTop: 'none' }}><span>{name}</span><span className="tabular">{formatRs(amt)}</span></div>;
              const itemize = (rows: typeof lineRefs, col: 'returnNumber' | 'supplierName' | 'productName') => {
                const m = new Map<string, typeof lineRefs>();
                for (const l of rows) {
                  const k = String(l[col] ?? '');
                  const arr = m.get(k);
                  if (arr) arr.push(l);
                  else m.set(k, [l]);
                }
                return [...m.entries()].map(([name, ls]) => ({
                  name,
                  qty: ls.reduce((s, l) => s + l.quantity, 0),
                  amount: ls.reduce((s, l) => s + l.amount, 0),
                  ls,
                })).sort((a, b) => b.amount - a.amount);
              };
              const returnByDate = (() => {
                const m = new Map<string, typeof retRows>();
                for (const r of retRows) {
                  const d = dateSpan(r.returnDate);
                  const arr = m.get(d);
                  if (arr) arr.push(r);
                  else m.set(d, [r]);
                }
                return [...m.entries()].map(([date, rets]) => ({ date, qty: rets.reduce((s, r) => s + r.lines.reduce((x, l) => x + l.quantity, 0), 0), amount: rets.reduce((s, r) => s + r.grandTotal, 0), rets })).sort((a, b) => (a.date < b.date ? -1 : 1));
              })();
              const returnView = (rets: typeof retRows) => (
                rets.map((r) => (
                  <div className="pl-section" key={r.returnId}>
                    <div className="pl-label">Return {r.returnNumber}<span className="tabular" style={{ float: 'right', fontWeight: 600 }}>{formatRs(r.grandTotal)}</span></div>
                    <div className="page-sub">{dateSpan(r.returnDate)}{r.supplierName ? ` · ${r.supplierName}` : ''}{r.originalInvoiceNumber ? ` · Ref bill: ${r.originalInvoiceNumber}` : ''}{r.lines.length ? ` · ${r.lines.length} items` : ''}</div>
                    <DataTable
                      cols={[{ label: 'Item' }, { label: 'Qty', right: true }, { label: 'Rate', right: true }, { label: 'Amount', right: true }]}
                      rows={r.lines.map((l) => [ts(l.productName ?? 'Expense'), tr(String(l.quantity)), tr(formatRs(l.rate)), tr(formatRs(l.amount))])}
                      footer={[t('Return Total'), tr(String(r.lines.reduce((s, l) => s + l.quantity, 0))), t(''), ts(formatRs(r.grandTotal))]}
                    />
                  </div>
                ))
              );
              if (f.granularity === 'Summary') {
                if (f.breakdown === 'Supplierwise') {
                  const rows = itemize(lineRefs, 'supplierName');
                  return (
                    <>
                      {tot(`Returns (${retRows.length})`, sumTotal)}
                      <DataTable
                        cols={[{ label: 'Supplier' }, { label: 'Returns', right: true }, { label: 'Lines', right: true }, { label: 'Qty', right: true }, { label: 'Amount', right: true }]}
                        rows={rows.map((r) => [ts(r.name), tr(String(new Set(r.ls.map((l) => l.returnNumber)).size)), tr(String(r.ls.length)), tr(String(r.qty)), tr(formatRs(r.amount))])}
                        footer={[t('Total'), tr(String(retRows.length)), tr(String(lineRefs.length)), tr(String(totalQty)), ts(formatRs(sumTotal))]}
                      />
                    </>
                  );
                }
                if (f.breakdown === 'Itemwise') {
                  const rows = itemize(lineRefs, 'productName');
                  return (
                    <>
                      {tot(`Returns (${retRows.length})`, sumTotal)}
                      <DataTable
                        cols={[{ label: 'Item' }, { label: 'Returns', right: true }, { label: 'Qty', right: true }, { label: 'Amount', right: true }]}
                        rows={rows.map((r) => [ts(r.name), tr(String(new Set(r.ls.map((l) => l.returnNumber)).size)), tr(String(r.qty)), tr(formatRs(r.amount))])}
                        footer={[t('Total'), tr(String(retRows.length)), tr(String(totalQty)), ts(formatRs(sumTotal))]}
                      />
                    </>
                  );
                }
                return (
                  <>
                    {tot(`Returns (${retRows.length})`, sumTotal)}
                    <DataTable
                      cols={[{ label: 'Return No' }, { label: 'Date' }, { label: 'Supplier' }, { label: 'Ref Bill' }, { label: 'Items', right: true }, { label: 'Total', right: true }]}
                      rows={retRows.map((r) => [ts(r.returnNumber), t(dateSpan(r.returnDate)), ts(r.supplierName), t(r.originalInvoiceNumber ?? '—'), tr(String(r.lines.length)), tr(formatRs(r.grandTotal))])}
                      footer={[t('Total'), t(''), t(''), t(''), tr(String(retRows.reduce((s, r) => s + r.lines.length, 0))), ts(formatRs(sumTotal))]}
                    />
                  </>
                );
              }
              if (f.breakdown === 'Supplierwise') {
                const suppliers = (() => {
                  const m = new Map<string, typeof retRows>();
                  for (const r of retRows) {
                    const arr = m.get(r.supplierName);
                    if (arr) arr.push(r);
                    else m.set(r.supplierName, [r]);
                  }
                  return [...m.entries()].map(([name, rets]) => ({ name, amount: rets.reduce((s, r) => s + r.grandTotal, 0), rets })).sort((a, b) => b.amount - a.amount);
                })();
                return (
                  <>
                    {tot(`Returns (${retRows.length}) · ${totalQty} qty`, sumTotal)}
                    {suppliers.map((s) => (
                      <div className="pl-section" key={s.name}>
                        <div className="pl-label">{s.name}<span className="tabular" style={{ float: 'right', fontWeight: 600 }}>{s.rets.length} returns · {formatRs(s.amount)}</span></div>
                        {returnView(s.rets)}
                      </div>
                    ))}
                  </>
                );
              }
              if (f.breakdown === 'Itemwise') {
                const groups = itemize(lineRefs, 'productName');
                return (
                  <>
                    {tot(`Returned items (${lineRefs.length}) · ${totalQty} qty`, sumTotal)}
                    {groups.map((g) => (
                      <div className="pl-section" key={g.name}>
                        <div className="pl-label">{g.name}<span className="tabular" style={{ float: 'right', fontWeight: 600 }}>{g.ls.length} returns · {g.qty} qty · {formatRs(g.amount)}</span></div>
                        <DataTable
                          cols={[{ label: 'Return No' }, { label: 'Date' }, { label: 'Supplier' }, { label: 'Ref Bill' }, { label: 'Qty', right: true }, { label: 'Rate', right: true }, { label: 'Amount', right: true }]}
                          rows={g.ls.map((l) => [ts(l.returnNumber), t(dateSpan(l.returnDate)), ts(l.supplierName), t(l.originalInvoiceNumber ?? '—'), tr(String(l.quantity)), tr(formatRs(l.rate)), tr(formatRs(l.amount))])}
                          footer={[t('Total'), t(''), t(''), t(''), tr(String(g.qty)), t(''), ts(formatRs(g.amount))]}
                        />
                      </div>
                    ))}
                  </>
                );
              }
              return (
                <>
                  {tot(`Returns (${retRows.length}) · ${totalQty} qty`, sumTotal)}
                  {returnByDate.map((d) => (
                    <div className="pl-section" key={d.date}>
                      <div className="pl-label">{d.date}<span className="tabular" style={{ float: 'right', fontWeight: 600 }}>{d.rets.length} returns · {d.qty} qty · {formatRs(d.amount)}</span></div>
                      {returnView(d.rets)}
                    </div>
                  ))}
                </>
              );
            })()}

          {ranId === activeId && activeSource === 'vat-purchase' && !loading && (() => {
              const sup = (f.supplier ?? '').trim().toLowerCase();
              const rows = (vatPurchaseQuery.data?.rows ?? []).filter((r) => {
                if (!sup) return true;
                return (r.supplierName?.toLowerCase() ?? '').includes(sup)
                  || (r.supplierPan?.toLowerCase() ?? '').includes(sup)
                  || (r.invoiceNo?.toLowerCase() ?? '').includes(sup);
              });
              const sum = (fn: (r: VatPurchaseRegisterRowDto) => number) => rows.reduce((s, r) => s + fn(r), 0);
              return (
                <>
                  <div className="pl-row net" style={{ borderTop: 'none' }}>
                    <span>VAT Purchase Register — item rows ({rows.length})</span>
                    <span className="tabular">{formatRs(sum((r) => r.totalValue))}</span>
                  </div>
                  <DataTable
                    stickyHead
                    groupCols={[
                      { label: 'INVOICE', span: 7 },
                      { label: 'TOTAL PURCHASE / IMPORT', span: 1 },
                      { label: 'NON TAXABLE PURCHASE', span: 1 },
                      { label: 'TAXABLE PURCHASE', span: 2 },
                      { label: 'IMPORT PURCHASE', span: 4 },
                    ]}
                    cols={[
                      { label: 'MITI' }, { label: 'INVOICE NO' }, { label: 'SUPPLIER NAME' }, { label: 'SUPPLIER PAN' },
                      { label: 'ITEM NAME' }, { label: 'QTY', right: true }, { label: 'UNIT' },
                      { label: 'VALUE', right: true }, { label: 'VALUE', right: true },
                      { label: 'VALUE', right: true }, { label: 'VAT', right: true },
                      { label: 'VALUE', right: true }, { label: 'COUNTRY' }, { label: 'EXPORT PP NO' }, { label: 'EXPORT PP DATE' },
                    ]}
                    rows={rows.map((r) => [
                      t(r.miti || '—'), ts(r.invoiceNo || '—'), t(r.supplierName), t(r.supplierPan),
                      ts(r.itemName), tr(String(r.qty)), t(r.unit || ''),
                      tr(formatRs(r.totalValue)), tr(formatRs(r.nonTaxableValue)), tr(formatRs(r.taxableValue)), tr(formatRs(r.vat)),
                      tr(formatRs(r.exportValue)), t(r.country || ''), t(r.exportPpNo || ''), t(r.exportPpDate || ''),
                    ])}
                    footer={[
                      ts('TOTAL >>'), t(''), t(''), t(''), t(''), t(''), t(''),
                      tr(formatRs(sum((r) => r.totalValue))), tr(formatRs(sum((r) => r.nonTaxableValue))),
                      tr(formatRs(sum((r) => r.taxableValue))), tr(formatRs(sum((r) => r.vat))),
                      tr(formatRs(sum((r) => r.exportValue))), t(''), t(''), t(''),
                    ]}
                  />
                </>
              );
            })()}

          {ranId === activeId && activeSource === 'sales-return' && !loading && (() => {
              const q = (f.customer ?? '').trim().toLowerCase();
              const rows = (salesReturnQuery.data?.rows ?? []).filter((r) => {
                if (!q) return true;
                return (r.customerName?.toLowerCase() ?? '').includes(q)
                  || (r.customerPan?.toLowerCase() ?? '').includes(q)
                  || (r.creditNoteNumber?.toLowerCase() ?? '').includes(q)
                  || (r.originalBillNo?.toLowerCase() ?? '').includes(q);
              });
              const sum = (fn: (r: SalesReturnReportDto['rows'][number]) => number) => rows.reduce((s, r) => s + fn(r), 0);
              const billCols = [
                { label: 'Credit Note No' }, { label: 'Date' }, { label: 'Original Bill No' }, { label: 'Bill Type' },
                { label: 'Customer Name' }, { label: 'Customer PAN' }, { label: 'Amount', right: true },
                { label: 'Discount', right: true }, { label: 'Taxable', right: true }, { label: 'VAT', right: true },
                { label: 'Total', right: true }, { label: 'Reason' },
              ];
              const billRow = (r: SalesReturnReportDto['rows'][number]) => [
                ts(r.creditNoteNumber || '—'), t(r.returnDateBs || (r.returnDate ? isoToBsStr(r.returnDate) : '—')), t(r.originalBillNo || '—'), t(r.billType || '—'),
                t(r.customerName), t(r.customerPan), tr(formatRs(r.amount)), tr(formatRs(r.discount)),
                tr(formatRs(r.taxableAmount)), tr(formatRs(r.taxAmount)), ts(formatRs(r.totalAmount)), t(r.reason || '—'),
              ];
              const billFooter = [
                ts('Total'), t(''), t(''), t(''), t(''), t(''),
                tr(formatRs(sum((r) => r.amount))), tr(formatRs(sum((r) => r.discount))), tr(formatRs(sum((r) => r.taxableAmount))),
                tr(formatRs(sum((r) => r.taxAmount))), ts(formatRs(sum((r) => r.totalAmount))), t(''),
              ];
              return (
                <>
                  {f.granularity === 'Summary' ? (
                    <>
                      <div className="pl-row net" style={{ borderTop: 'none' }}>
                        <span>Credit Notes ({rows.length})</span>
                        <span className="tabular">{formatRs(sum((r) => r.totalAmount))}</span>
                      </div>
                      <DataTable
                        stickyHead
                        cols={billCols}
                        rows={rows.map(billRow)}
                        footer={billFooter}
                      />
                    </>
                  ) : (
                    <>
                      <div className="pl-row net" style={{ borderTop: 'none' }}>
                        <span>Credit Notes ({rows.length})</span>
                        <span className="tabular">{formatRs(sum((r) => r.totalAmount))}</span>
                      </div>
                      {rows.map((r) => (
                        <div className="pl-section" key={r.returnId}>
                          <div className="pl-label">
                            {r.creditNoteNumber}
                            <span className="tabular" style={{ float: 'right', fontWeight: 600 }}>{formatRs(r.totalAmount)}</span>
                          </div>
                          <div className="page-sub">
                            {r.returnDateBs || (r.returnDate ? isoToBsStr(r.returnDate) : '—')}
                            {r.originalBillNo ? ` · Bill ${r.originalBillNo} (${r.billType})` : ''}
                            {r.customerName ? ` · ${r.customerName}${r.customerPan ? ` (${r.customerPan})` : ''}` : ''}
                            {r.reason ? ` · ${r.reason}` : ''}
                          </div>
                          <DataTable
                            cols={[{ label: 'Item' }, { label: 'Qty', right: true }, { label: 'Rate', right: true }, { label: 'Amount', right: true }]}
                            rows={r.lines.map((l) => [ts(l.productName), tr(String(l.quantity)), tr(formatRs(l.rate)), tr(formatRs(l.amount))])}
                            footer={[t('Credit Note Total'), tr(String(r.lines.reduce((s, l) => s + l.quantity, 0))), t(''), ts(formatRs(r.totalAmount))]}
                          />
                        </div>
                      ))}
                    </>
                  )}
                </>
              );
            })()}

          {ranId === activeId && activeSource === 'vat-sales-register' && !loading && (() => {
              const q = (f.customer ?? '').trim().toLowerCase();
              const rows = (vatSalesRegisterQuery.data?.rows ?? []).filter((r) => {
                if (!q) return true;
                return (r.buyerName?.toLowerCase() ?? '').includes(q)
                  || (r.buyerPan?.toLowerCase() ?? '').includes(q)
                  || (r.invoiceNo?.toLowerCase() ?? '').includes(q);
              });
              const sum = (fn: (r: VatSalesRegisterRowDto) => number) => rows.reduce((s, r) => s + fn(r), 0);
              return (
                <>
                  <div className="pl-row net" style={{ borderTop: 'none' }}>
                    <span>VAT Sales Register — item rows ({rows.length})</span>
                    <span className="tabular">{formatRs(sum((r) => r.totalValue))}</span>
                  </div>
                  <DataTable
                    stickyHead
                    groupCols={[
                      { label: 'INVOICE', span: 7 },
                      { label: 'TOTAL SALES / EXPORT', span: 1 },
                      { label: 'NON TAXABLE SALES', span: 1 },
                      { label: 'TAXABLE SALES', span: 2 },
                      { label: 'EXPORT SALES', span: 4 },
                    ]}
                    cols={[
                      { label: 'MITI' }, { label: 'INVOICE NO' }, { label: 'BUYER NAME' }, { label: 'BUYER PAN' },
                      { label: 'ITEM NAME' }, { label: 'QTY', right: true }, { label: 'UNIT' },
                      { label: 'VALUE', right: true }, { label: 'VALUE', right: true },
                      { label: 'VALUE', right: true }, { label: 'VAT', right: true },
                      { label: 'VALUE', right: true }, { label: 'COUNTRY' }, { label: 'EXPORT PP NO' }, { label: 'EXPORT PP DATE' },
                    ]}
                    rows={rows.map((r) => [
                      t(r.miti || '—'), ts(r.invoiceNo || '—'), t(r.buyerName), t(r.buyerPan),
                      ts(r.itemName), tr(String(r.qty)), t(r.unit || ''),
                      tr(formatRs(r.totalValue)), tr(formatRs(r.nonTaxableValue)), tr(formatRs(r.taxableValue)), tr(formatRs(r.vat)),
                      tr(formatRs(r.exportValue)), t(r.country || ''), t(r.exportPpNo || ''), t(r.exportPpDate || ''),
                    ])}
                    footer={[
                      ts('TOTAL >>'), t(''), t(''), t(''), t(''), t(''), t(''),
                      tr(formatRs(sum((r) => r.totalValue))), tr(formatRs(sum((r) => r.nonTaxableValue))),
                      tr(formatRs(sum((r) => r.taxableValue))), tr(formatRs(sum((r) => r.vat))),
                      tr(formatRs(sum((r) => r.exportValue))), t(''), t(''), t(''),
                    ]}
                  />
                </>
              );
            })()}

          {ranId === activeId && activeSource === 'vat-sales-return' && !loading && (() => {
              const q = (f.customer ?? '').trim().toLowerCase();
              const rows = (vatSalesReturnQuery.data?.rows ?? []).filter((r) => {
                if (!q) return true;
                return (r.buyerName?.toLowerCase() ?? '').includes(q)
                  || (r.buyerPan?.toLowerCase() ?? '').includes(q)
                  || (r.invoiceNo?.toLowerCase() ?? '').includes(q);
              });
              const sum = (fn: (r: VatSalesReturnRowDto) => number) => rows.reduce((s, r) => s + fn(r), 0);
              return (
                <>
                  <div className="pl-row net" style={{ borderTop: 'none' }}>
                    <span>Credit Note Register — item rows ({rows.length})</span>
                    <span className="tabular">{formatRs(sum((r) => r.totalValue))}</span>
                  </div>
                  <DataTable
                    stickyHead
                    groupCols={[
                      { label: 'INVOICE', span: 6 },
                      { label: 'TOTAL SALES / EXPORT', span: 1 },
                      { label: 'NON TAXABLE SALES', span: 1 },
                      { label: 'TAXABLE SALES', span: 2 },
                      { label: 'EXPORT SALES', span: 4 },
                    ]}
                    cols={[
                      { label: 'MITI' }, { label: 'INVOICE NO' }, { label: 'BUYER NAME' }, { label: 'BUYER PAN' },
                      { label: 'ITEM NAME' }, { label: 'QTY', right: true },
                      { label: 'VALUE', right: true }, { label: 'VALUE', right: true },
                      { label: 'VALUE', right: true }, { label: 'VAT', right: true },
                      { label: 'VALUE', right: true }, { label: 'COUNTRY' }, { label: 'EXPORT PP NO' }, { label: 'EXPORT PP DATE' },
                    ]}
                    rows={rows.map((r) => [
                      t(r.miti || '—'), ts(r.invoiceNo || '—'), t(r.buyerName), t(r.buyerPan),
                      ts(r.itemName), tr(String(r.qty)),
                      tr(formatRs(r.totalValue)), tr(formatRs(r.nonTaxableValue)), tr(formatRs(r.taxableValue)), tr(formatRs(r.vat)),
                      tr(formatRs(r.exportValue)), t(r.country || ''), t(r.exportPpNo || ''), t(r.exportPpDate || ''),
                    ])}
                    footer={[
                      ts('TOTAL >>'), t(''), t(''), t(''), t(''), t(''),
                      tr(formatRs(sum((r) => r.totalValue))), tr(formatRs(sum((r) => r.nonTaxableValue))),
                      tr(formatRs(sum((r) => r.taxableValue))), tr(formatRs(sum((r) => r.vat))),
                      tr(formatRs(sum((r) => r.exportValue))), t(''), t(''), t(''),
                    ]}
                  />
                </>
              );
            })()}

          {ranId === activeId && activeSource === 'vat-purchase-return' && !loading && (() => {
              const sup = (f.supplier ?? '').trim().toLowerCase();
              const rows = (vatPurchaseReturnQuery.data?.rows ?? []).filter((r) => {
                if (!sup) return true;
                return (r.supplierName?.toLowerCase() ?? '').includes(sup)
                  || (r.supplierPan?.toLowerCase() ?? '').includes(sup)
                  || (r.returnNo?.toLowerCase() ?? '').includes(sup);
              });
              const sum = (fn: (r: VatPurchaseReturnRowDto) => number) => rows.reduce((s, r) => s + fn(r), 0);
              return (
                <>
                  <div className="pl-row net" style={{ borderTop: 'none' }}>
                    <span>VAT Purchase Return Register — item rows ({rows.length})</span>
                    <span className="tabular">{formatRs(sum((r) => r.totalValue))}</span>
                  </div>
                  <DataTable
                    stickyHead
                    groupCols={[
                      { label: 'DEBIT NOTE', span: 7 },
                      { label: 'TOTAL PURCHASE RETURN', span: 1 },
                      { label: 'NON TAXABLE PURCHASE RETURN', span: 1 },
                      { label: 'TAXABLE PURCHASE RETURN', span: 2 },
                      { label: 'IMPORT PURCHASE', span: 4 },
                    ]}
                    cols={[
                      { label: 'MITI' }, { label: 'RETURN NO' }, { label: 'SUPPLIER NAME' }, { label: 'SUPPLIER PAN' },
                      { label: 'ITEM NAME' }, { label: 'QTY', right: true }, { label: 'UNIT' },
                      { label: 'VALUE', right: true }, { label: 'VALUE', right: true },
                      { label: 'VALUE', right: true }, { label: 'VAT', right: true },
                      { label: 'VALUE', right: true }, { label: 'COUNTRY' }, { label: 'EXPORT PP NO' }, { label: 'EXPORT PP DATE' },
                    ]}
                    rows={rows.map((r) => [
                      t(r.miti || '—'), ts(r.returnNo || '—'), t(r.supplierName), t(r.supplierPan),
                      ts(r.itemName), tr(String(r.qty)), t(r.unit || ''),
                      tr(formatRs(r.totalValue)), tr(formatRs(r.nonTaxableValue)), tr(formatRs(r.taxableValue)), tr(formatRs(r.vat)),
                      tr(formatRs(r.exportValue)), t(r.country || ''), t(r.exportPpNo || ''), t(r.exportPpDate || ''),
                    ])}
                    footer={[
                      ts('TOTAL >>'), t(''), t(''), t(''), t(''), t(''), t(''),
                      tr(formatRs(sum((r) => r.totalValue))), tr(formatRs(sum((r) => r.nonTaxableValue))),
                      tr(formatRs(sum((r) => r.taxableValue))), tr(formatRs(sum((r) => r.vat))),
                      tr(formatRs(sum((r) => r.exportValue))), t(''), t(''), t(''),
                    ]}
                  />
                </>
              );
            })()}

          {ranId === activeId && activeSource === 'kot-cancelled' && !loading && (
            <>
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>Cancelled ({cancelledKotQuery.data?.rowCount ?? 0})</span><span className="tabular">{formatRs(cancelledKotQuery.data?.totalAmount)}</span></div>
              <DataTable
                cols={[{ label: 'Opened At' }, { label: 'Order' }, { label: 'Type' }, { label: 'Table' }, { label: 'User' }, { label: 'Total', right: true }, { label: 'Reason' }]}
                rows={(cancelledKotQuery.data?.rows ?? []).map((r) => [t(formatDateTime(r.openedAtUtc)), ts(r.orderNumber), t(r.orderType), t(r.tableName ?? '—'), t(r.cashierName ?? '—'), tr(formatRs(r.grandTotal)), t(r.reason ?? '—')])}
                footer={[t(`Total (${cancelledKotQuery.data?.rowCount ?? 0})`), t(''), t(''), t(''), t(''), ts(formatRs(cancelledKotQuery.data?.totalAmount ?? 0)), t('')]}
              />
            </>
          )}

          {ranId === activeId && activeSource === 'journal' && !loading && (
            <>
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>Entries ({journalQuery.data?.entryCount ?? 0})</span><span className="tabular">{formatRs(journalQuery.data?.totalDebit)} / {formatRs(journalQuery.data?.totalCredit)}</span></div>
              <DataTable
                cols={[{ label: 'Date (AD)' }, { label: 'Date (BS)' }, { label: 'Voucher' }, { label: 'Account' }, { label: 'Narration' }, { label: 'Debit', right: true }, { label: 'Credit', right: true }]}
                rows={(journalQuery.data?.rows ?? []).map((r) => [t(formatDate(r.entryDate)), t(formatBsDateShort(r.entryDate)), ts(r.journalNumber), ts(r.accountName), t(r.narration ?? '—'), tr(r.debit > 0 ? formatRs(r.debit) : '—'), tr(r.credit > 0 ? formatRs(r.credit) : '—')])}
                footer={[t('Total'), t(''), t(''), t(''), t(''), tsr(formatRs(journalQuery.data?.totalDebit ?? 0)), tsr(formatRs(journalQuery.data?.totalCredit ?? 0))]}
              />
            </>
          )}

          {ranId === activeId && activeSource === 'day-book' && !loading && (
            <>
              <div className="pl-row net" style={{ borderTop: 'none' }}>
                <span>Vouchers ({dayBookQuery.data?.entryCount ?? 0}{dayBookType ? ` · ${dayBookType}` : ' · all types'})</span>
                <span className="tabular">{formatRs(dayBookQuery.data?.totalDebit ?? 0)}</span>
              </div>
              <label className="field" style={{ maxWidth: 260, marginBottom: 12 }}>
                <span className="flabel">Voucher type</span>
                <select className="input" value={dayBookType} onChange={(e) => setDayBookType(e.target.value)}>
                  <option value="">All types</option>
                  {['Sales', 'Purchase', 'Payment', 'Receipt', 'Journal', 'Contra', 'CreditNote', 'DebitNote', 'Payroll', 'Payout', 'Advance', 'Cheque', 'Reversal'].map((v) => (
                    <option key={v} value={v}>{v.replace(/([a-z])([A-Z])/g, '$1 $2')}</option>
                  ))}
                </select>
              </label>
              <DataTable
                cols={[
                  { label: 'Date (AD)' }, { label: 'Date (BS)' }, { label: 'Voucher' }, { label: 'Type' },
                  { label: 'Ledgers' }, { label: 'Source' }, { label: 'Narration' }, { label: 'Amount', right: true },
                ]}
                rows={(dayBookQuery.data?.rows ?? []).map((r) => [
                  t(formatDate(r.entryDate)), t(formatBsDateShort(r.entryDate)), ts(r.journalNumber),
                  t(r.voucherType ? r.voucherType.replace(/([a-z])([A-Z])/g, '$1 $2') : '—'),
                  t(r.accounts), ts(r.sourceDocumentNumber ?? '—'), t(r.narration ?? '—'), tr(formatRs(r.debit)),
                ])}
                footer={[t('Total'), t(''), t(''), t(''), t(''), t(''), t(''), tr(formatRs(dayBookQuery.data?.totalDebit ?? 0))]}
              />
            </>
          )}

          {ranId === activeId && activeSource === 'cash-book' && !loading && (
            <>
<div className="pl-row net" style={{ borderTop: 'none' }}><span>Opening Balance</span><span className="tabular">{bal(cashBookQuery.data?.openingBalance ?? 0)}</span></div>
              <div className="pl-row"><span>Deposits</span><span className="tabular">{formatRs(cashBookQuery.data?.totalDebit)}</span></div>
              <div className="pl-row"><span>Withdrawals</span><span className="tabular">– {formatRs(cashBookQuery.data?.totalCredit)}</span></div>
              <div className="pl-row net"><span>Closing Balance</span><span className="tabular">{bal(cashBookQuery.data?.closingBalance ?? 0)}</span></div>
              <DataTable
                cols={[{ label: 'Date' }, { label: 'Voucher' }, { label: 'Account' }, { label: 'Narration' }, { label: 'Debit', right: true }, { label: 'Credit', right: true }]}
                rows={(cashBookQuery.data?.rows ?? []).map((r) => [t(formatDate(r.entryDate)), ts(r.journalNumber), ts(r.accountName), t(r.narration ?? '—'), tr(r.debit > 0 ? formatRs(r.debit) : '—'), tr(r.credit > 0 ? formatRs(r.credit) : '—')])}
                footer={[t('Total'), t(''), t(''), t(''), tr(formatRs(cashBookQuery.data?.totalDebit ?? 0)), ts(formatRs(cashBookQuery.data?.totalCredit ?? 0))]}
              />
            </>
          )}

          {ranId === activeId && activeSource === 'bank-book' && !loading && (
            <>
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>Opening Balance</span><span className="tabular">{bal(bankBookQuery.data?.openingBalance ?? 0)}</span></div>
              <div className="pl-row"><span>Deposits</span><span className="tabular">{formatRs(bankBookQuery.data?.totalDebit)}</span></div>
              <div className="pl-row"><span>Withdrawals</span><span className="tabular">– {formatRs(bankBookQuery.data?.totalCredit)}</span></div>
              <div className="pl-row net"><span>Closing Balance</span><span className="tabular">{bal(bankBookQuery.data?.closingBalance ?? 0)}</span></div>
              <DataTable
                cols={[{ label: 'Date' }, { label: 'Voucher' }, { label: 'Account' }, { label: 'Narration' }, { label: 'Debit', right: true }, { label: 'Credit', right: true }]}
                rows={(bankBookQuery.data?.rows ?? []).map((r) => [t(formatDate(r.entryDate)), ts(r.journalNumber), ts(r.accountName), t(r.narration ?? '—'), tr(r.debit > 0 ? formatRs(r.debit) : '—'), tr(r.credit > 0 ? formatRs(r.credit) : '—')])}
                footer={[t('Total'), t(''), t(''), t(''), tr(formatRs(bankBookQuery.data?.totalDebit ?? 0)), ts(formatRs(bankBookQuery.data?.totalCredit ?? 0))]}
              />
            </>
          )}

          {ranId === activeId && activeSource === 'account-ledger' && !loading && (
            <>
              <div className="pl-row"><span>{accountLedgerQuery.data?.accountId ? 'Account' : 'All Accounts'}</span><span className="tabular">{accountLedgerQuery.data?.accountId ? accountLedgerQuery.data.accountName : `Ledger Report · ${(accountLedgerQuery.data?.sections ?? []).length} accounts`}</span></div>
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>Total Opening Balance</span><span className="tabular">{bal(accountLedgerQuery.data?.openingBalance ?? 0)}</span></div>
              <div className="pl-row"><span>Total Debit (In)</span><span className="tabular">{formatRs(accountLedgerQuery.data?.totalDebit)}</span></div>
              <div className="pl-row"><span>Total Credit (Out)</span><span className="tabular">– {formatRs(accountLedgerQuery.data?.totalCredit)}</span></div>
              <div className="pl-row net"><span>Total Closing Balance</span><span className="tabular">{bal(accountLedgerQuery.data?.closingBalance ?? 0)}</span></div>
                {f.granularity === 'Summary' ? (
                  (accountLedgerQuery.data?.sections ?? []).length === 0 ? (
                    <div className="muted" style={{ padding: 10, textAlign: 'center' }}>No accounts to show.</div>
                  ) : (
                    <DataTable
                      cols={[{ label: 'Account' }, { label: 'Opening Balance', right: true }, { label: 'Debit (In)', right: true }, { label: 'Credit (Out)', right: true }, { label: 'Closing Balance', right: true }]}
                      rows={(accountLedgerQuery.data?.sections ?? []).map((s) => [t(s.accountName), tr(bal(s.openingBalance)), tr(formatRs(s.totalDebit)), tr(formatRs(s.totalCredit)), tr(bal(s.closingBalance))])}
                      footer={[t('Total'), tr(bal(accountLedgerQuery.data?.openingBalance ?? 0)), tr(formatRs(accountLedgerQuery.data?.totalDebit)), tr(formatRs(accountLedgerQuery.data?.totalCredit)), tr(bal(accountLedgerQuery.data?.closingBalance ?? 0))]}
                      stickyLast
                    />
                  )
                ) : (
                  (accountLedgerQuery.data?.sections ?? []).map((s) => (
                    <div key={s.accountId} className="pl-section" style={{ marginTop: 12 }}>
                      <div className="pl-row sub"><span>{s.accountName}</span><span className="tabular">Open {bal(s.openingBalance)} · In {formatRs(s.totalDebit)} · Out {formatRs(s.totalCredit)} · Close {bal(s.closingBalance)}</span></div>
                      {s.rows.length === 0 ? (
                        <div className="muted" style={{ padding: 10, textAlign: 'center' }}>No movements in this period.</div>
                      ) : (
                        <DataTable
                          cols={[{ label: 'Date' }, { label: 'Voucher' }, { label: 'Type' }, { label: 'Sub Ledger' }, { label: 'Narration' }, { label: 'Debit', right: true }, { label: 'Credit', right: true }, { label: 'Balance', right: true }]}
                          rows={s.rows.map((r) => [t(formatDate(r.entryDate)), ts(r.journalNumber), t(voucherTypeLabel(r.voucherType)), t(r.subLedgerName ?? '—'), t(r.narration ?? '—'), tr(r.debit > 0 ? formatRs(r.debit) : '—'), tr(r.credit > 0 ? formatRs(r.credit) : '—'), tr(bal(r.balance))])}
                          footer={[t('Total'), t(''), t(''), t(''), t(''), tr(formatRs(s.totalDebit)), tr(formatRs(s.totalCredit)), ts(bal(s.closingBalance))]}
                          stickyLast
                        />
                      )}
                    </div>
                  ))
                )}
            </>
          )}

          {ranId === activeId && activeSource === 'party-ledger' && !loading && (
            <>
              <div className="pl-row"><span>{partyLedgerQuery.data?.partyId ? 'Party' : 'All Parties'}</span><span className="tabular">{partyLedgerQuery.data?.partyId ? `${partyLedgerQuery.data.partyName} (${partyLedgerQuery.data.partyType})` : `Party Ledger · ${(partyLedgerQuery.data?.sections ?? []).length} parties`}</span></div>
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>Total Opening Balance</span><span className="tabular">{bal(partyLedgerQuery.data?.openingBalance ?? 0)}</span></div>
              <div className="pl-row net"><span>Total Closing Balance</span><span className="tabular">{bal(partyLedgerQuery.data?.closingBalance ?? 0)}</span></div>
              {(partyLedgerQuery.data?.sections ?? []).map((s) => (
                <div key={s.partyId} className="pl-section" style={{ marginTop: 12 }}>
                  <div className="pl-row sub"><span>{s.partyName} <span className="muted">({s.partyType})</span></span><span className="tabular">Open {bal(s.openingBalance)} · Close {bal(s.closingBalance)}</span></div>
                  {s.rows.length === 0 ? (
                    <div className="muted" style={{ padding: 10, textAlign: 'center' }}>No movements in this period.</div>
                  ) : (
                    <DataTable
                      cols={[{ label: 'Date' }, { label: 'Reference' }, { label: 'Narration' }, { label: 'Debit', right: true }, { label: 'Credit', right: true }, { label: 'Balance', right: true }]}
                      rows={s.rows.map((r) => [t(formatDate(r.date)), ts(r.reference), t(r.narration ?? '—'), tr(r.debit > 0 ? formatRs(r.debit) : '—'), tr(r.credit > 0 ? formatRs(r.credit) : '—'), tr(bal(r.balance))])}
                      footer={[t(`Total (${s.rows.length} entries)`), t(''), t(''), tr(formatRs(s.rows.reduce((a, r) => a + r.debit, 0))), tr(formatRs(s.rows.reduce((a, r) => a + r.credit, 0))), ts(bal(s.closingBalance))]}
                      stickyLast
                    />
                  )}
                </div>
              ))}
            </>
          )}

          {ranId === activeId && activeSource === 'debtors-creditors' && !loading && (() => {
            const raw = debtorsCreditorsQuery.data?.rows ?? [];
            const dcRows = f.dcType === 'debtors' ? raw.filter((r) => r.receivable > 0)
              : f.dcType === 'creditors' ? raw.filter((r) => r.payable > 0)
              : raw;
            const recv = dcRows.reduce((s, r) => s + r.receivable, 0);
            const pay = dcRows.reduce((s, r) => s + r.payable, 0);
            return (
            <>
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>Total Receivable</span><span className="tabular">{formatRs(recv)}</span></div>
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>Total Payable</span><span className="tabular">{formatRs(pay)}</span></div>
              {f.breakdown === 'Group' ? (
                ['Supplier', 'Customer', 'Both'].map((g) => {
                  const groupRows = dcRows.filter((r) => r.partyType === g);
                  if (!groupRows.length) return null;
                  return (
                    <div key={g} className="pl-section" style={{ marginTop: 12 }}>
                      <div className="pl-row sub"><span>{g}s</span><span className="tabular">Recv {formatRs(groupRows.reduce((s, r) => s + r.receivable, 0))} · Pay {formatRs(groupRows.reduce((s, r) => s + r.payable, 0))}</span></div>
                      <DataTable
                        cols={[{ label: 'Party' }, { label: 'Type' }, { label: 'Receivable', right: true }, { label: 'Payable', right: true }, { label: 'Age (days)', right: true }]}
                        rows={groupRows.map((r) => [ts(r.partyName, () => drillToParty(r.partyId)), t(r.partyType), tr(r.receivable > 0 ? formatRs(r.receivable) : '—'), tr(r.payable > 0 ? formatRs(r.payable) : '—'), tr(r.ageDays != null ? String(r.ageDays) : '—')])}
                        footer={[t(`Total (${groupRows.length})`), t(''), tr(formatRs(groupRows.reduce((s, r) => s + r.receivable, 0))), tr(formatRs(groupRows.reduce((s, r) => s + r.payable, 0))), t('')]}
                      />
                    </div>
                  );
                })
              ) : (
                <DataTable
                  cols={[{ label: 'Party' }, { label: 'Type' }, { label: 'Receivable', right: true }, { label: 'Payable', right: true }, { label: 'Age (days)', right: true }]}
                  rows={dcRows.map((r) => [ts(r.partyName, () => drillToParty(r.partyId)), t(r.partyType), tr(r.receivable > 0 ? formatRs(r.receivable) : '—'), tr(r.payable > 0 ? formatRs(r.payable) : '—'), tr(r.ageDays != null ? String(r.ageDays) : '—')])}
                  footer={[t(`Total (${dcRows.length})`), t(''), tr(formatRs(recv)), tr(formatRs(pay)), t('')]}
                />
              )}
            </>
            );
          })()}

          {ranId === activeId && activeSource === 'payroll-sheet' && !loading && (
            <>
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>Employees ({payrollSheetQuery.data?.rowCount ?? 0})</span><span className="tabular">{formatRs(payrollSheetQuery.data?.totalNetPay)}</span></div>
              <DataTable
                cols={[{ label: 'Employee' }, { label: 'Branch' }, { label: 'Period' }, { label: 'Basic', right: true }, { label: 'LOP', right: true }, { label: 'Late', right: true }, { label: 'Allowances', right: true }, { label: 'Overtime', right: true }, { label: 'Deductions', right: true }, { label: 'Advances', right: true }, { label: 'PF', right: true }, { label: 'SSF', right: true }, { label: 'TDS', right: true }, { label: 'Net Pay', right: true }]}
                rows={(payrollSheetQuery.data?.rows ?? []).map((r) => [
                  ts(r.employeeName),
                  t(r.branchName),
                  tr(`${r.periodYear}/${String(r.periodMonth).padStart(2, '0')}`),
                  tr(formatRs(r.basic)), tr(formatRs(r.lossOfPay)), tr(formatRs(r.lateDeduction)), tr(formatRs(r.allowances)), tr(formatRs(r.overtime)), tr(formatRs(r.deductions)), tr(formatRs(r.advanceDeduction)), tr(formatRs(r.pfEmployee)), tr(formatRs(r.ssfEmployee)), tr(formatRs(r.tds)),
                  ts(formatRs(r.netPay)),
                ])}
                footer={[ts(`Total (${payrollSheetQuery.data?.rowCount ?? 0})`), t(''), t(''), tr(formatRs(payrollSheetQuery.data?.totalBasic ?? 0)), tr(formatRs(payrollSheetQuery.data?.totalLossOfPay ?? 0)), tr(formatRs(payrollSheetQuery.data?.totalLateDeduction ?? 0)), tr(formatRs(payrollSheetQuery.data?.totalAllowances ?? 0)), tr(formatRs(payrollSheetQuery.data?.totalOvertime ?? 0)), tr(formatRs(payrollSheetQuery.data?.totalDeductions ?? 0)), tr(formatRs(payrollSheetQuery.data?.totalAdvanceDeduction ?? 0)), tr(formatRs((payrollSheetQuery.data?.rows ?? []).reduce((s, r) => s + r.pfEmployee, 0))), tr(formatRs((payrollSheetQuery.data?.rows ?? []).reduce((s, r) => s + r.ssfEmployee, 0))), tr(formatRs(payrollSheetQuery.data?.totalTds ?? 0)), ts(formatRs(payrollSheetQuery.data?.totalNetPay ?? 0))]}
              />
            </>
          )}

          {ranId === activeId && activeSource === 'attendance' && !loading && (
            <>
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>Present {attendanceQuery.data?.presentCount ?? 0}</span><span className="tabular">Late {attendanceQuery.data?.lateCount ?? 0} · Absent {attendanceQuery.data?.absentCount ?? 0} · Leave {attendanceQuery.data?.leaveCount ?? 0}</span></div>
              {f.granularity === 'Detail' && (
                <DataTable
                  cols={[{ label: 'Date' }, { label: 'Employee' }, { label: 'Branch' }, { label: 'Status' }, { label: 'In' }, { label: 'Out' }, { label: 'OT hrs', right: true }]}
                  rows={(attendanceQuery.data?.rows ?? []).map((r) => [t(formatDate(r.attendanceDate)), ts(r.employeeName), t(r.branchName), t(r.status), t(r.checkIn ?? '—'), t(r.checkOut ?? '—'), tr(String(r.overtimeHours))])}
                  footer={[ts(`Total (${(attendanceQuery.data?.rows ?? []).length})`), t(''), t(''), t(''), t(''), t(''), tr(`${(attendanceQuery.data?.rows ?? []).reduce((s, r) => s + r.overtimeHours, 0)}`)]}
                />
              )}
            </>
          )}

          {ranId === activeId && activeSource === 'advances' && !loading && (
            <>
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>Advances ({advancesQuery.data?.rowCount ?? 0})</span><span className="tabular">{formatRs(advancesQuery.data?.totalAmount)}</span></div>
              <div className="pl-row"><span>Recovered</span><span className="tabular">{formatRs(advancesQuery.data?.totalRecovered)}</span></div>
              <div className="pl-row net"><span>Outstanding</span><span className="tabular">{formatRs(advancesQuery.data?.totalOutstanding)}</span></div>
              <DataTable
                cols={[{ label: 'Employee' }, { label: 'Date' }, { label: 'Amount', right: true }, { label: 'Recovered', right: true }, { label: 'Outstanding', right: true }, { label: 'Status' }, { label: 'Reason' }]}
                rows={(advancesQuery.data?.rows ?? []).map((r) => [ts(r.employeeName), t(formatDate(r.advanceDate)), tr(formatRs(r.amount)), tr(formatRs(r.recovered)), tr(formatRs(r.outstanding)), t(r.status), t(r.reason ?? '—')])}
                footer={[t(`Total (${advancesQuery.data?.rowCount ?? 0})`), t(''), tr(formatRs(advancesQuery.data?.totalAmount ?? 0)), tr(formatRs(advancesQuery.data?.totalRecovered ?? 0)), ts(formatRs(advancesQuery.data?.totalOutstanding ?? 0)), t(''), t('')]}
              />
            </>
          )}

          {ranId === activeId && activeSource === 'tds' && !loading && (
            <>
              <div className="pl-row net" style={{ borderTop: 'none' }}><span>TDS Deducted</span><span className="tabular">{formatRs(tdsQuery.data?.totalTds)}</span></div>
              <DataTable
                cols={[{ label: 'Employee' }, { label: 'Period' }, { label: 'Taxable Income', right: true }, { label: 'TDS', right: true }]}
                rows={(tdsQuery.data?.rows ?? []).map((r) => [ts(r.employeeName), tr(`${r.periodYear}/${String(r.periodMonth).padStart(2, '0')}`), tr(formatRs(r.taxableIncome)), ts(formatRs(r.tdsAmount))])}
                footer={[t('Total'), t(''), tr(formatRs(tdsQuery.data?.totalTaxableIncome ?? 0)), ts(formatRs(tdsQuery.data?.totalTds ?? 0))]}
              />
            </>
          )}

          {ranId === activeId && activeSource === 'audit-trail' && !loading && (() => {
              const entries = auditQuery.data ?? [];
              const userMap = new Map((usersQuery.data ?? []).map((u) => [u.id, u.fullName]));
              if (entries.length === 0) {
                return (
                  <>
                    <div className="pl-row net" style={{ borderTop: 'none' }}><span>Audit Trail</span><span className="tabular">{0}</span></div>
                    <div className="empty-state"><span className="muted">No logged activity in this range{f.entityType ? ` for ${f.entityType}` : ''}.</span></div>
                  </>
                );
              }
              return (
                <>
                  <div className="pl-row net" style={{ borderTop: 'none' }}><span>Audit Trail ({(f.entityType ?? 'All entities')})</span><span className="tabular">{entries.length}</span></div>
                  <DataTable
                    cols={[{ label: 'When' }, { label: 'Action' }, { label: 'Entity' }, { label: 'Description' }, { label: 'User' }]}
                    rows={entries.map((a) => {
                      const structured = auditChangesQuery.data?.find(
                        (c) => c.entityId === a.entityId && c.occurredAtUtc === a.occurredAtUtc
                      );
                      const described =
                        structured && structured.changes.length > 0
                          ? structured.changes.map((c) => `${c.property}: ${c.oldValue ?? '∅'} -> ${c.newValue ?? '∅'}`).join(' | ')
                          : a.description;
                      return [t(formatDateTime(a.occurredAtUtc)), ts(a.action), t(a.entityType), t(described), t(userMap.get(a.userId) ?? a.userId.slice(0, 8))];
                    })}
                    footer={[t(`Total (${entries.length})`), t(''), t(''), t(''), t('')]}
                  />
                </>
              );
            })()}
          </div>
        </div>
      </div>

      {voucherRef && (
        <div className="modal-backdrop" onClick={() => setVoucherRef(null)}>
          <div className="card modal-card" style={{ width: 'min(780px, calc(100vw - 48px))' }} onClick={(e) => e.stopPropagation()}>
            <div className="modal-head">
              <b>{voucherQuery.data ? `${voucherQuery.data.title} · ${voucherQuery.data.number}` : voucherQuery.isLoading ? 'Loading voucher…' : 'Voucher'}</b>
              <button className="btn-ghost" style={{ border: 'none', background: 'none' }} onClick={() => setVoucherRef(null)}>✕</button>
            </div>
            {voucherQuery.isLoading && <div className="muted" style={{ padding: 20, textAlign: 'center' }}>Loading voucher…</div>}
            {voucherQuery.isError && <div className="error-text" style={{ padding: 20 }}>{voucherQuery.error instanceof Error ? voucherQuery.error.message : 'Failed to load voucher.'}</div>}
            {voucherQuery.data && (() => {
              const v = voucherQuery.data;
              const unitOfV = (productId?: string, unitName?: string) => unitName ?? (productId ? (productsQuery.data ?? []).find((p) => p.id === productId)?.unitName ?? '' : '');
              return (
                <>
                  <div className="pl-row"><span>Voucher No.</span><span style={{ color: 'var(--text)' }}><b>{v.number}</b> <span className={`badge ${voucherStatusClass(v.status)}`}>{v.status}</span></span></div>
                  <div className="pl-row"><span>Date</span><span className="tabular">{formatDate(v.dateAd)}{v.dateBs ? `  ·  ${v.dateBs}` : ''}</span></div>
                  <div className="pl-row"><span>{v.partyLabel}</span><span style={{ color: 'var(--text)' }}>{v.partyValue}</span></div>
                  {v.meta.map((m) => (
                    <div className="pl-row" key={m.label}><span>{m.label}</span><span style={{ color: 'var(--text)' }}>{m.value}</span></div>
                  ))}
                  <div className="scroll-x" style={{ marginTop: 14 }}>
                    {v.type === 'Adjustment' ? (
                      <table>
                        <thead><tr><th>Item</th><th style={{ textAlign: 'right' }}>System</th><th style={{ textAlign: 'right' }}>Counted</th><th style={{ textAlign: 'right' }}>Variance</th></tr></thead>
                        <tbody>
                          {v.lines.map((l) => (
                            <tr key={l.productId ?? l.productName}>
                              <td style={{ color: 'var(--text)' }}>{l.productName}</td>
                              <td style={{ textAlign: 'right' }} className="tabular">{q(l.systemQty ?? 0)}</td>
                              <td style={{ textAlign: 'right' }} className="tabular">{q(l.countedQty ?? 0)}</td>
                              <td style={{ textAlign: 'right', color: (l.variance ?? 0) < 0 ? 'var(--danger-ink)' : (l.variance ?? 0) > 0 ? 'var(--success-ink)' : undefined }} className="tabular">{q(l.variance ?? 0)}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    ) : (
                      <table>
                        <thead><tr><th>Item</th><th>Unit</th><th style={{ textAlign: 'right' }}>Qty</th><th style={{ textAlign: 'right' }}>Rate</th><th style={{ textAlign: 'right' }}>Amount</th></tr></thead>
                        <tbody>
                          {v.lines.map((l) => (
                            <tr key={l.productId ?? l.productName}>
                              <td style={{ color: 'var(--text)' }}>{l.productName}</td>
                              <td>{unitOfV(l.productId, l.unitName ?? '') || '—'}</td>
                              <td style={{ textAlign: 'right' }} className="tabular">{q(l.quantity ?? 0)}</td>
                              <td style={{ textAlign: 'right' }} className="tabular">{l.rate != null ? formatRs(l.rate) : '—'}</td>
                              <td style={{ textAlign: 'right' }} className="tabular">{l.amount != null && l.amount > 0 ? formatRs(l.amount) : '—'}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    )}
                  </div>
                  <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 24, marginTop: 12, flexWrap: 'wrap' }}>
                    {v.totals.map((t2, i) => (
                      <span key={t2.label} style={{ fontSize: 13 }}>
                        <span className="muted" style={{ marginRight: 6 }}>{t2.label}</span>
                        <b className={i === v.totals.length - 1 ? '' : 'tabular'} style={i === v.totals.length - 1 ? { color: 'var(--gold-bright-text)' } : {}}>{t2.value}</b>
                      </span>
                    ))}
                  </div>
                  {v.note && <div className="pl-row" style={{ marginTop: 8 }}><span>Narration</span><span style={{ color: 'var(--text)' }}>{v.note}</span></div>}
                </>
              );
            })()}
          </div>
        </div>
      )}
    </AppShell>
  );
}
