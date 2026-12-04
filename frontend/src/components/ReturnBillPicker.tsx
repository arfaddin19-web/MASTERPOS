import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { getNextCreditNoteNumber, listBillableSales } from '../api/sales';
import type { BillableSaleDto } from '../api/types';

function todayLocal(): string {
  const d = new Date();
  return `${d.getFullYear()}-${`${d.getMonth() + 1}`.padStart(2, '0')}-${`${d.getDate()}`.padStart(2, '0')}`;
}

function fmtTime(iso: string | null): string {
  if (!iso) return '';
  return new Date(iso).toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit' });
}

function fmtRs(n: number): string {
  return n.toLocaleString('en-IN', { minimumFractionDigits: 0, maximumFractionDigits: 2 });
}

/**
 * Sales Return — pick the day's paid bill to return. Tapping a bill jumps to
 * the billing-style return entry screen (`/pos/returns/:orderId`) where the
 * operator picks a partial or full-bill return. Nothing is posted here.
 */
export function ReturnBillPicker({
  onPick,
  onClose,
}: {
  onPick: (bill: BillableSaleDto) => void;
  onClose: () => void;
}) {
  const [date, setDate] = useState(todayLocal());
  const [filter, setFilter] = useState('');

  const billableQuery = useQuery({
    queryKey: ['sales-returns', 'billable', date],
    queryFn: () => listBillableSales(date),
    staleTime: 0,
  });
  const nextQuery = useQuery({
    queryKey: ['sales-returns', 'next-number'],
    queryFn: getNextCreditNoteNumber,
    staleTime: 60_000,
  });

  const bills = (billableQuery.data ?? []).filter((b) => {
    const q = filter.trim().toLowerCase();
    if (!q) return true;
    return b.billNo.toLowerCase().includes(q) || b.orderNumber.toLowerCase().includes(q);
  });

  return (
    <div className="modal-backdrop" onClick={onClose}>
      <div className="card modal-card" style={{ width: 680, maxWidth: '94vw', maxHeight: '88vh', display: 'flex', flexDirection: 'column' }} onClick={(e) => e.stopPropagation()}>
        <div className="modal-head">
          <b>Sales Return — pick the bill</b>
          <button className="btn-ghost" style={{ border: 'none', background: 'none' }} onClick={onClose}>✕</button>
        </div>

        <div style={{ padding: '14px 18px 0', display: 'flex', flexDirection: 'column', gap: 12 }}>
          <div style={{ display: 'flex', gap: 12, alignItems: 'flex-end', flexWrap: 'wrap' }}>
            <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
              <span className="muted" style={{ fontSize: 12 }}>Bill date</span>
              <input className="input" type="date" value={date} onChange={(e) => setDate(e.target.value || todayLocal())} />
            </div>
            <div style={{ display: 'flex', flexDirection: 'column', gap: 4, minWidth: 200 }}>
              <span className="muted" style={{ fontSize: 12 }}>Find by Bill No.</span>
              <input className="input" placeholder="e.g. TI-4-83/84 or order #" value={filter} onChange={(e) => setFilter(e.target.value)} />
            </div>
            <div className="muted" style={{ fontSize: 12.5, paddingBottom: 8 }}>
              {billableQuery.isLoading ? 'Loading…' : `${bills.length} of ${billableQuery.data?.length ?? 0} paid bills on ${date}`} · next CN: {nextQuery.data?.creditNoteNumber ?? '…'}
            </div>
          </div>
        </div>

        <div className="ticket-list" style={{ margin: '14px 18px 0', maxHeight: 320, overflowY: 'auto', minHeight: 80 }}>
          {billableQuery.isLoading ? (
            <div className="empty-state"><span className="spinner" /></div>
          ) : bills.length === 0 ? (
            <div className="empty-state"><span className="muted">No returnable paid bills on this date.</span></div>
          ) : (
            bills.map((b) => (
              <div
                key={b.orderId}
                className="ticket"
                style={{ cursor: 'pointer' }}
                onClick={() => onPick(b)}
              >
                <div className="ticket-head">
                  <span className="ticket-table">{b.billNo} · <span className="muted">{b.billType === 'Pan' ? 'PAN' : 'VAT'}</span></span>
                  <span className="ticket-ago">{fmtTime(b.closedAtUtc)}</span>
                </div>
                <div className="ticket-body">
                  {b.customerName ? <span className="muted">{b.customerName}</span> : <span className="muted"># {b.orderNumber} · {b.terminalName ?? ''}</span>}
                </div>
                <div className="ticket-foot">
                  <span className="muted">{b.lineCount} item(s)</span>
                  <span className="total">Rs. {fmtRs(b.grandTotalAmount)}</span>
                </div>
              </div>
            ))
          )}
        </div>

        <div className="muted" style={{ padding: '12px 18px 18px', fontSize: 12, lineHeight: 1.5 }}>
          The selected bill opens in the billing screen — adjust quantities for a partial return, or take everything for a full-bill return, then enter the reason and post the credit note.
        </div>
      </div>
    </div>
  );
}