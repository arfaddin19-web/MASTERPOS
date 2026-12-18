import { useState } from 'react';
import { AppShell } from '../components/AppShell';
import { formatDate, todayIso } from '../lib/format';

// Filters every report shares: granularity (summary/detail), a break-down
// dimension (itemwise / supplier / customer), and an AD + BS dual date range.
// The generator itself is built feature-by-feature; until then the popup shows
// first with a "Run" control that flags the report as pending build-out.

type Granularity = 'Summary' | 'Detail';
type Breakdown = 'Itemwise' | 'Supplierwise' | 'Customerwise';

interface ReportFilters {
  granularity: Granularity;
  breakdown: Breakdown;
  from: string;
  to: string;
  bsFrom: string;
  bsTo: string;
}

function firstOfMonth() {
  const d = new Date();
  return new Date(d.getFullYear(), d.getMonth(), 1).toISOString().slice(0, 10);
}

function ReportShell({ name, breakdowns = ['Itemwise'] as Breakdown[], pendingNote }: { name: string; breakdowns?: Breakdown[]; pendingNote: string }) {
  const [f, setF] = useState<ReportFilters>({ granularity: 'Summary', breakdown: breakdowns[0], from: firstOfMonth(), to: todayIso(), bsFrom: '', bsTo: '' });
  const [ran, setRan] = useState(false);
  return (
    <div className="card" style={{ maxWidth: 760 }}>
      <div className="card-title">{name}</div>
      <p className="page-sub">Set your filters, then run the report.</p>

      <div className="report-filter-grid" style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 14, marginTop: 16 }}>
        <label className="field">
          <span className="flabel">Granularity</span>
          <select className="input" value={f.granularity} onChange={(e) => setF({ ...f, granularity: e.target.value as Granularity })}>
            <option>Summary</option>
            <option>Detail</option>
          </select>
        </label>
        <label className="field">
          <span className="flabel">Break down by</span>
          <select className="input" value={f.breakdown} onChange={(e) => setF({ ...f, breakdown: e.target.value as Breakdown })}>
            {breakdowns.map((b) => <option key={b}>{b}</option>)}
          </select>
        </label>
        <label className="field">
          <span className="flabel">From (AD)</span>
          <input className="input" type="date" value={f.from} onChange={(e) => setF({ ...f, from: e.target.value })} />
        </label>
        <label className="field">
          <span className="flabel">To (AD)</span>
          <input className="input" type="date" value={f.to} onChange={(e) => setF({ ...f, to: e.target.value })} />
        </label>
        <label className="field">
          <span className="flabel">From (BS)</span>
          <input className="input" type="text" placeholder="e.g. 2083/03/01" value={f.bsFrom} onChange={(e) => setF({ ...f, bsFrom: e.target.value })} />
        </label>
        <label className="field">
          <span className="flabel">To (BS)</span>
          <input className="input" type="text" placeholder="e.g. 2083/05/16" value={f.bsTo} onChange={(e) => setF({ ...f, bsTo: e.target.value })} />
        </label>
      </div>

      <div style={{ display: 'flex', alignItems: 'center', gap: 12, marginTop: 18, flexWrap: 'wrap' }}>
        <button className="btn btn-gold" onClick={() => setRan(true)}>Run Report</button>
        {ran && (
          <span className="chip" style={{ color: 'var(--gold-bright-text)' }}>
            Range {formatDate(f.from)} → {formatDate(f.to)}
          </span>
        )}
      </div>

      {ran && (
        <div className="empty-state" style={{ marginTop: 20 }}>
          <span className="muted">{pendingNote}</span>
        </div>
      )}
    </div>
  );
}

function ReportPage({ name, breakdowns, note }: { name: string; breakdowns?: Breakdown[]; note: string }) {
  return (
    <AppShell title={name} subtitle="Filter first, then run to generate">
      <ReportShell name={name} breakdowns={breakdowns ?? ['Itemwise']} pendingNote={note} />
    </AppShell>
  );
}

export const ReportsSalesPage = () => <ReportPage name="Sales Report" note="Sales report generator is queued for build-out." />;
export const ReportsSalesReturnPage = () => <ReportPage name="Sales Return Report" note="Sales-return report generator is queued for build-out." />;
export const ReportsPurchasePage = () => <ReportPage name="Purchase Report" note="Purchase report generator is queued for build-out." />;
export const ReportsPurchaseReturnPage = () => <ReportPage name="Purchase Return Report" note="Purchase-return report generator is queued for build-out." />;
export const ReportsKotPage = () => <ReportPage name="KOT Report" note="KOT report is queued for build-out." />;
export const ReportsVatSalesPage = () => <ReportPage name="VAT Sales" note="VAT sales report is queued for build-out." />;
export const ReportsVatPurchasePage = () => <ReportPage name="VAT Purchase" note="VAT purchase report is queued for build-out." />;
export const ReportsStockPage = () => <ReportPage name="Stock Report" note="Stock report is queued for build-out." />;
export const ReportsStockValuationPage = () => <ReportPage name="Stock Valuation" note="Stock valuation is queued for build-out." />;
export const ReportsStockLedgerPage = () => <ReportPage name="Stock Ledger" note="Stock ledger is queued for build-out." />;
export const ReportsBomPage = () => <ReportPage name="BOM Report" note="BOM report is queued for build-out." />;
export const ReportsLedgerPage = () => <ReportPage name="Ledger Report" note="Ledger report is queued for build-out." />;
export const ReportsPartyPage = () => <ReportPage name="Party Report" note="Party report is queued for build-out." />;
export const ReportsDebtorsCreditorsPage = () => <ReportPage name="Debtors & Creditors" note="Debtors & creditors report is queued for build-out." />;
export const ReportsTrialBalancePage = () => <ReportPage name="Trial Balance" note="Trial balance is queued for build-out." />;
export const ReportsProfitLossPage = () => <ReportPage name="Profit & Loss" note="Profit & loss is queued for build-out." />;
export const ReportsBalanceSheetPage = () => <ReportPage name="Balance Sheet" note="Balance sheet is queued for build-out." />;
