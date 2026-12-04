import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { AppShell } from '../components/AppShell';
import { listSalesReturns, registerCreditNotePrint } from '../api/sales';
import { printCreditNoteSlip } from '../lib/printCreditNote';
import { usePrintContext } from '../lib/printFormat';
import { IS_CANTEEN } from '../lib/edition';
import { useAuth } from '../auth/AuthContext';

function todayLocal(): string {
  const d = new Date();
  return `${d.getFullYear()}-${`${d.getMonth() + 1}`.padStart(2, '0')}-${`${d.getDate()}`.padStart(2, '0')}`;
}

function fmtRs(n: number): string {
  return n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}

function fmtDate(value: string): string {
  return new Date(value).toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' });
}

/** Credit-note register — the "bill page" the POS lands on after a return.
 *  Lists the day's (or any dates') credit notes with the bill they reversed,
 *  the reason, the refund and a reprint action. */
export function SalesReturnsPage() {
  const navigate = useNavigate();
  const printCtx = usePrintContext();
  const { session } = useAuth();
  const [fromDate, setFromDate] = useState(todayLocal());
  const [toDate, setToDate] = useState(todayLocal());

  const returnsQuery = useQuery({
    queryKey: ['sales-returns', 'list', fromDate, toDate],
    queryFn: () => listSalesReturns(fromDate, toDate),
    staleTime: 0,
  });
  const rows = returnsQuery.data ?? [];
  const total = rows.reduce((s, r) => s + r.grandTotalAmount, 0);

  return (
    <AppShell
      title="Credit Notes"
      subtitle="All posted sales returns — print or reprint the slip"
      topbarCenter={
        <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
          <input className="input" type="date" value={fromDate} onChange={(e) => setFromDate(e.target.value || todayLocal())} />
          <span className="muted">to</span>
          <input className="input" type="date" value={toDate} onChange={(e) => setToDate(e.target.value || todayLocal())} />
        </div>
      }
      topbarExtra={
        <button className="btn btn-primary" onClick={() => navigate(IS_CANTEEN ? '/pos' : '/pos/billing')}>
          {IS_CANTEEN ? '← Back to POS' : '← Back to Billing'}
        </button>
      }
    >
      <div className="card">
        <div className="card-head">
          <div className="card-title">Posted credit notes</div>
          <div className="muted">{rows.length} note(s) · Rs. {fmtRs(total)} credited</div>
        </div>
        <div className="bill-list-wrap">
          {returnsQuery.isLoading ? (
            <div className="empty-state"><span className="spinner" /></div>
          ) : rows.length === 0 ? (
            <div className="empty-state"><span className="muted">No credit notes posted in this range.</span></div>
          ) : (
            <table className="bill-table">
              <thead>
                <tr>
                  <th>Credit note</th>
                  <th>Date</th>
                  <th>Bill</th>
                  <th>Customer</th>
                  <th>Items</th>
                  <th style={{ textAlign: 'right' }}>Refunded</th>
                  <th>Reason</th>
                  <th></th>
                </tr>
              </thead>
              <tbody>
                {rows.map((r) => (
                  <tr key={r.id}>
                    <td><span className="bill-number">{r.creditNoteNumber}</span></td>
                    <td>{fmtDate(r.returnedAtUtc)}</td>
                    <td>{r.originalBillNo} <span className="muted">({r.billType === 'Pan' ? 'PAN' : 'VAT'})</span></td>
                    <td className="muted">{r.customerName ?? '—'}</td>
                    <td className="muted">{r.lines.length}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">{fmtRs(r.grandTotalAmount)}</td>
                    <td className="muted" style={{ maxWidth: 220 }}>{r.reason}</td>
                    <td>
                      <button className="btn btn-ghost" onClick={async () => {
                        try {
                          const count = await registerCreditNotePrint(r.id);
                          const copyLabel = count <= 1 ? undefined : `Copy of Invoice (${count - 1})`;
                          await printCreditNoteSlip(r, { company: printCtx.company, config: printCtx.configFor('Kot'), cashier: session?.fullName, copyLabel });
                        } catch (err) {
                          window.alert(`CN reprint failed — ${err instanceof Error ? err.message : String(err)}`);
                        }
                      }}>
                        Print
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </div>
      </div>
    </AppShell>
  );
}