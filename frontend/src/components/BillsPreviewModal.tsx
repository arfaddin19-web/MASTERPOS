import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { getOrder, getSalesReturn, listSalesReturns } from '../api/sales';
import { getSalesBook } from '../api/reports';
import type { OrderDto, SalesBookRowDto, SalesReturnDto } from '../api/types';
import { formatBsDateShort } from '../lib/nepaliDate';
import { formatDate, formatDateTime } from '../lib/format';

function todayLocal(): string {
  const d = new Date();
  return `${d.getFullYear()}-${`${d.getMonth() + 1}`.padStart(2, '0')}-${`${d.getDate()}`.padStart(2, '0')}`;
}

function shiftDate(iso: string, days: number): string {
  const d = new Date(`${iso}T12:00:00`);
  d.setDate(d.getDate() + days);
  return `${d.getFullYear()}-${`${d.getMonth() + 1}`.padStart(2, '0')}-${`${d.getDate()}`.padStart(2, '0')}`;
}

function fmtRs(n: number): string {
  return n.toLocaleString('en-IN', { minimumFractionDigits: 0, maximumFractionDigits: 2 });
}

function adLabel(iso: string): string {
  const d = new Date(iso);
  return `${`${d.getMonth() + 1}`.padStart(2, '0')}-${`${d.getDate()}`.padStart(2, '0')}-${d.getFullYear()}`;
}

function modeLabel(mode: string): string {
  const labels: Record<string, string> = {
    Cash: 'Cash', Bank: 'Bank', BankTransfer: 'Bank Transfer', Cheque: 'Cheque', Pdc: 'PDC',
    Split: 'Split', Credit: 'Credit', StaffCredit: 'Staff Credit', SundryDebtors: 'Sundry Debtors',
    Mobile: 'Mobile', Upi: 'UPI', Fonepay: 'Fonepay',
  };
  return labels[mode] ?? mode.replace(/([a-z])([A-Z])/g, '$1 $2');
}

type BillKind = 'SI' | 'TI' | 'CN';

interface BillRow {
  key: string;
  kind: BillKind;
  docType: 'Vat' | 'Pan' | 'CN';
  docNo: string;
  ts: number;
  ad: string;
  bs: string;
  customer: string;
  detail: string;
  modes: string;
  amount: number;
  ref: { kind: 'bill'; orderId: string } | { kind: 'cn'; id: string };
}

const KINDS: Record<BillKind, { label: string; bg: string; fg: string }> = {
  SI: { label: 'SI', bg: '#e3f2fd', fg: '#0b5ea8' },
  TI: { label: 'TI', bg: '#fff3e0', fg: '#b45a08' },
  CN: { label: 'CN', bg: '#fce4ec', fg: '#ad1457' },
};

function billKind(billNo: string | null): BillKind {
  const p = (billNo ?? '').toUpperCase();
  if (p.startsWith('TI')) return 'TI';
  if (p.startsWith('CN')) return 'CN';
  return 'SI';
}

/** Day's bills register — all SI + TI sales invoices and CN credit notes for
 *  the selected date, one spot in the actions panel for quick lookups. Rows
 *  open a read-only (view) copy of the saved bill / credit note; sales rows
 *  also offer Reprint, which re-prints the settled invoice (first print has
 *  no stamp; each reprint is counted server-side and stamped "Copy of Invoice
 *  (N)" on the slip). */
export function BillsPreviewModal({ onClose, onReprint, onReprintCN }: { onClose: () => void; onReprint: (orderId: string) => void; onReprintCN?: (retId: string) => void }) {
  const [date, setDate] = useState(todayLocal());
  const [filter, setFilter] = useState('');
  const [selected, setSelected] = useState<BillRow['ref'] | null>(null);

  const screenQ = useQuery({
    queryKey: ['bills-preview', 'data', date],
    queryFn: () => Promise.all([getSalesBook(date, date), listSalesReturns(date, date)]),
    staleTime: 0,
  });

  const bills: BillRow[] = (() => {
    const data = screenQ.data;
    if (!data) return [];
    const [book, returns] = data;

    const sales: BillRow[] = book.rows.map((o: SalesBookRowDto) => ({
      key: `s-${o.orderId}`,
      kind: billKind(o.billNo),
      docType: o.billType === 'Pan' ? 'Pan' : 'Vat',
      docNo: o.billNo ?? o.orderNumber,
      ts: new Date(o.closedAtUtc).getTime(),
      ad: adLabel(o.closedAtUtc),
      bs: formatBsDateShort(o.closedAtUtc),
      customer: o.customerName ?? '—',
      detail: `${o.lineCount} item(s) · ${o.terminalName ?? 'pos'}`,
      modes: o.paymentModes ?? '—',
      amount: o.grandTotal,
      ref: { kind: 'bill', orderId: o.orderId },
    }));

    const cn: BillRow[] = returns.map((r: SalesReturnDto) => ({
      key: `c-${r.id}`,
      kind: 'CN',
      docType: 'CN',
      docNo: r.creditNoteNumber,
      ts: new Date(r.returnedAtUtc).getTime(),
      ad: adLabel(r.returnDate),
      bs: formatBsDateShort(r.returnDate),
      customer: r.customerName ?? '—',
      detail: `vs ${r.originalBillNo}`,
      modes: '—',
      amount: r.grandTotalAmount,
      ref: { kind: 'cn', id: r.id },
    }));

    return [...sales, ...cn].sort((a, b) => a.ts - b.ts || a.docNo.localeCompare(b.docNo));
  })();

  const selectedRow = bills.find((r) => r.ref === selected) ?? null;

  const detailQ = useQuery<OrderDto | SalesReturnDto>({
    queryKey: ['bills-preview', 'detail', selected?.kind ?? 'none', selected?.kind === 'bill' ? selected.orderId : selected?.kind === 'cn' ? selected.id : 'none'],
    queryFn: async () => {
      const sel = selected;
      if (!sel) return Promise.reject(new Error('nothing selected'));
      return sel.kind === 'bill' ? getOrder(sel.orderId) : getSalesReturn(sel.id);
    },
    enabled: !!selected,
    staleTime: Infinity,
  });

  const filtered = bills.filter((r) => {
    const q = filter.trim().toLowerCase();
    if (!q) return true;
    return r.docNo.toLowerCase().includes(q) || r.customer.toLowerCase().includes(q) || r.detail.toLowerCase().includes(q);
  });

  const salesTotal = bills.filter((r) => r.kind !== 'CN').reduce((s, r) => s + r.amount, 0);
  const cnTotal = bills.filter((r) => r.kind === 'CN').reduce((s, r) => s + r.amount, 0);
  const salesCount = bills.filter((r) => r.kind !== 'CN').length;
  const cnCount = bills.filter((r) => r.kind === 'CN').length;

  return (
    <div className="modal-backdrop" onClick={onClose}>
      <div className="card modal-card" style={{ width: 900, maxWidth: '96vw', maxHeight: '90vh', display: 'flex', flexDirection: 'column' }} onClick={(e) => e.stopPropagation()}>
        <div className="modal-head">
          {selected ? (
            <>
              <button className="btn-ghost" style={{ border: 'none', background: 'none', fontWeight: 500 }} onClick={() => setSelected(null)}>‹ All bills</button>
              <b style={{ marginLeft: 8 }}>{selectedRow?.docNo} — view</b>
            </>
          ) : (
            <b>Bills — {date}</b>
          )}
          <button className="btn-ghost" style={{ border: 'none', background: 'none' }} onClick={onClose}>✕</button>
        </div>

        {!selected ? (
          <>
            <div style={{ padding: '14px 18px 0', display: 'flex', gap: 12, alignItems: 'flex-end', flexWrap: 'wrap' }}>
              <div style={{ display: 'flex', gap: 6, alignItems: 'flex-end' }}>
                <button className="btn btn-ghost" style={{ padding: '8px 10px' }} onClick={() => setDate((d) => shiftDate(d, -1))}>‹</button>
                <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
                  <span className="muted" style={{ fontSize: 12 }}>Bill date</span>
                  <input className="input" type="date" value={date} onChange={(e) => setDate(e.target.value || todayLocal())} />
                </div>
                <button className="btn btn-ghost" style={{ padding: '8px 10px' }} onClick={() => setDate((d) => shiftDate(d, 1))}>›</button>
              </div>
              <div style={{ display: 'flex', flexDirection: 'column', gap: 4, minWidth: 220, flex: 1 }}>
                <span className="muted" style={{ fontSize: 12 }}>Find</span>
                <input className="input" placeholder="Invoice no., customer or order" value={filter} onChange={(e) => setFilter(e.target.value)} />
              </div>
            </div>

            <div style={{ margin: '12px 18px 0', maxHeight: '52vh', overflowY: 'auto', border: '1px solid var(--border)', borderRadius: 6 }}>
              <table className="bill-table" style={{ width: '100%', borderCollapse: 'collapse' }}>
                <thead>
                  <tr style={{ fontSize: 11, textAlign: 'left', borderBottom: '1px solid var(--border)' }}>
                    <th style={{ padding: '8px 10px', color: 'var(--text-faint)' }}>Type</th>
                    <th style={{ padding: '8px 10px', color: 'var(--text-faint)' }}>Invoice No.</th>
                    <th style={{ padding: '8px 10px', color: 'var(--text-faint)' }}>AD</th>
                    <th style={{ padding: '8px 10px', color: 'var(--text-faint)' }}>BS</th>
                    <th style={{ padding: '8px 10px', color: 'var(--text-faint)' }}>Customer / detail</th>
                    <th style={{ padding: '8px 10px', color: 'var(--text-faint)' }}>Payment modes</th>
                    <th style={{ padding: '8px 10px', color: 'var(--text-faint)', textAlign: 'right' }}>Amount</th>
                    <th style={{ padding: '8px 10px', color: 'var(--text-faint)' }}></th>
                  </tr>
                </thead>
                <tbody>
                  {screenQ.isLoading ? (
                    <tr><td colSpan={8}><div className="empty-state"><span className="spinner" /></div></td></tr>
                  ) : filtered.length === 0 ? (
                    <tr><td colSpan={8}><div className="empty-state"><span className="muted">No bills on this date.</span></div></td></tr>
                  ) : (
                    filtered.map((r) => {
                      const k = KINDS[r.kind];
                      return (
                        <tr key={r.key} style={{ borderBottom: '1px solid color-mix(in srgb, var(--border) 55%, transparent)', cursor: 'pointer' }} onClick={() => setSelected(r.ref)}>
                          <td style={{ padding: '8px 10px' }}>
                            <span style={{ display: 'inline-block', minWidth: 30, textAlign: 'center', padding: '2px 6px', borderRadius: 4, background: k.bg, color: k.fg, fontSize: 11, fontWeight: 600 }}>
                              {k.label}
                            </span>
                            {r.kind !== 'CN' && <span className="muted" style={{ fontSize: 10.5, marginLeft: 6 }}>{r.docType === 'Pan' ? 'PAN' : 'VAT'}</span>}
                          </td>
                          <td style={{ padding: '8px 10px', fontWeight: 600, whiteSpace: 'nowrap' }}>{r.docNo}</td>
                          <td className="tabular" style={{ padding: '8px 10px', whiteSpace: 'nowrap' }}>{r.ad}</td>
                          <td className="tabular" style={{ padding: '8px 10px', whiteSpace: 'nowrap' }}>{r.bs}</td>
                          <td style={{ padding: '8px 10px' }}>
                            <div>{r.customer}</div>
                            <div className="muted" style={{ fontSize: 10.5 }}>{r.detail}</div>
                          </td>
                          <td className="muted" style={{ padding: '8px 10px', whiteSpace: 'nowrap' }}>{r.modes}</td>
                          <td className="tabular" style={{ padding: '8px 10px', textAlign: 'right', whiteSpace: 'nowrap' }}>
                            <span style={{ color: r.kind === 'CN' ? 'var(--danger, #c62828)' : 'inherit' }}>Rs. {fmtRs(r.amount)}</span>
                          </td>
                          <td style={{ padding: '8px 10px', whiteSpace: 'nowrap' }}>
                            {r.kind !== 'CN' ? (
                              <button
                                className="btn btn-ghost"
                                style={{ padding: '5px 10px', fontSize: 11.5 }}
                                onClick={(e) => { e.stopPropagation(); onReprint(r.ref.kind === 'bill' ? r.ref.orderId : ''); }}
                              >
                                Reprint
                              </button>
                            ) : (
                              <button
                                className="btn btn-ghost"
                                style={{ padding: '5px 10px', fontSize: 11.5, color: 'var(--danger, #c0392b)' }}
                                onClick={(e) => { e.stopPropagation(); onReprintCN?.(r.ref.kind === 'cn' ? r.ref.id : ''); }}
                              >
                                Reprint CN
                              </button>
                            )}
                          </td>
                        </tr>
                      );
                    })
                  )}
                </tbody>
              </table>
            </div>

            <div className="muted" style={{ padding: '10px 18px 6', fontSize: 12, display: 'flex', gap: 18, flexWrap: 'wrap' }}>
              <span>Sales: <b>{salesCount}</b> bill(s) · <b>Rs. {fmtRs(salesTotal)}</b></span>
              <span>Credit notes: <b>{cnCount}</b> · <b style={{ color: 'var(--danger, #c62828)' }}>Rs. {fmtRs(cnTotal)}</b></span>
              <span>Net: <b>Rs. {fmtRs(salesTotal - cnTotal)}</b></span>
            </div>
          </>
        ) : (
          <BillDetailView data={detailQ.data} refKind={selected!.kind} loading={detailQ.isLoading} error={detailQ.error ? 'Could not load the bill.' : null} onReprint={selected!.kind === 'bill' ? () => onReprint(selected!.ref.kind === 'bill' ? selected!.ref.orderId : '') : undefined} onReprintCN={selected!.kind === 'cn' ? () => onReprintCN?.(selected!.id) : undefined} />
        )}
      </div>
    </div>
  );
}

function DocChip({ kind }: { kind: 'SI' | 'TI' | 'CN' | string }) {
  const k = KINDS[(kind as BillKind) in KINDS ? (kind as BillKind) : billKind(kind)];
  return (
    <span style={{ display: 'inline-block', minWidth: 30, textAlign: 'center', padding: '2px 6px', borderRadius: 4, background: k.bg, color: k.fg, fontSize: 11, fontWeight: 600 }}>
      {k.label}
    </span>
  );
}

function BillDetailView({ data, refKind, loading, error, onReprint, onReprintCN }: { data: OrderDto | SalesReturnDto | undefined; refKind: 'bill' | 'cn'; loading: boolean; error: string | null; onReprint?: () => void; onReprintCN?: () => void }) {
  if (loading) return <div className="empty-state" style={{ flex: 1, minHeight: 300 }}><span className="spinner" /></div>;
  if (error) return <div className="empty-state"><span className="muted">{error}</span></div>;
  if (!data) return null;

  const isBill = refKind === 'bill' && 'orderNumber' in data;
  const order = isBill ? (data as OrderDto) : null;
  const ret = !isBill ? (data as SalesReturnDto) : null;

  const docNo = order ? order.billNo ?? order.orderNumber : ret!.creditNoteNumber;
  const kindChip = order ? billKind(order.billNo) : 'CN';
  const adIso = order ? (order.closedAtUtc ?? '') : ret!.returnDate;
  const customer = order ? order.customerName : ret!.customerName;
  const lines = order ? order.lines : ret!.lines;

  const totals: [string, number, boolean][] = order
    ? [
        ['Sub-total', order.subTotalAmount, false],
        ...(order.discountAmount !== 0 ? [['Discount', order.discountAmount, true] as [string, number, boolean]] : []),
        ['VAT', order.vatAmount, false],
        ...(order.roundOffAmount !== 0 ? [['Round-off', order.roundOffAmount, false] as [string, number, boolean]] : []),
      ]
    : [
        ['Sub-total', ret!.subTotalAmount, false],
        ...(ret!.discountAmount !== 0 ? [['Discount', ret!.discountAmount, true] as [string, number, boolean]] : []),
        ['VAT', ret!.vatAmount, false],
        ...(ret!.roundOffAmount !== 0 ? [['Round-off', ret!.roundOffAmount, false] as [string, number, boolean]] : []),
      ];
  const grand = order ? order.grandTotalAmount : ret!.grandTotalAmount;

  return (
    <div style={{ padding: '14px 18px 18px', overflowY: 'auto', flex: 1 }}>
      <div style={{ display: 'flex', gap: 10, alignItems: 'center', flexWrap: 'wrap' }}>
        <DocChip kind={kindChip} />
        <b style={{ fontSize: 17 }}>{docNo}</b>
        {order && (
          <span className="muted" style={{ fontSize: 12 }}>
            {order.billType === 'Pan' ? 'PAN' : 'VAT'} · {order.orderType} · {order.orderNumber}
          </span>
        )}
        {ret && (
          <span className="muted" style={{ fontSize: 12 }}>
            {ret.billType === 'Pan' ? 'PAN' : 'VAT'} · vs {ret.originalBillNo}
          </span>
        )}
        {order && onReprint && (
          <button className="btn btn-ghost" style={{ marginLeft: 'auto', padding: '6px 14px' }} onClick={onReprint}>
            Reprint
          </button>
        )}
        {ret && onReprintCN && (
          <button className="btn btn-ghost" style={{ marginLeft: 'auto', padding: '6px 14px', color: 'var(--danger, #c0392b)' }} onClick={onReprintCN}>
            Reprint CN
          </button>
        )}
      </div>

      <div style={{ display: 'flex', gap: 6, margin: '12px 0', flexWrap: 'wrap' }}>
        {[
          ['AD date', adIso ? formatDate(adIso) : '—'],
          ['BS date', adIso ? formatBsDateShort(adIso) : '—'],
          ['Customer', customer ?? '—'],
          order ? ['Table', order.tableNumber ?? 'Counter'] : null,
          order ? ['Terminal', order.terminalName ?? 'pos'] : null,
        ].filter(Boolean).map((kv) => (
          <div key={kv![0]} style={{ padding: '6px 10px', border: '1px solid var(--border)', borderRadius: 6, background: 'var(--surface, #fff)' }}>
            <div className="muted" style={{ fontSize: 10.5, textTransform: 'uppercase', letterSpacing: 0.4 }}>{kv![0]}</div>
            <div style={{ fontSize: 13, fontWeight: 600 }}>{kv![1]}</div>
          </div>
        ))}
      </div>

      <div style={{ border: '1px solid var(--border)', borderRadius: 6, overflow: 'hidden' }}>
        <table className="bill-table" style={{ width: '100%', borderCollapse: 'collapse' }}>
          <thead>
            <tr style={{ fontSize: 11, textAlign: 'left', borderBottom: '1px solid var(--border)', color: 'var(--text-faint)' }}>
              <th style={{ padding: '8px 10px' }}>#</th>
              <th style={{ padding: '8px 10px' }}>Item</th>
              <th style={{ padding: '8px 10px', textAlign: 'right' }}>Qty</th>
              <th style={{ padding: '8px 10px', textAlign: 'right' }}>Unit</th>
              <th style={{ padding: '8px 10px', textAlign: 'right' }}>Amount</th>
            </tr>
          </thead>
          <tbody>
            {lines.map((l, i) => (
              <tr key={l.id ?? i} style={{ borderBottom: '1px solid color-mix(in srgb, var(--border) 55%, transparent)' }}>
                <td className="muted" style={{ padding: '8px 10px' }}>{i + 1}</td>
                <td style={{ padding: '8px 10px' }}>
                  {l.productName}
                  {'note' in l && l.note ? <div className="muted" style={{ fontSize: 10.5 }}>{(l as OrderDto['lines'][number]).note}</div> : null}
                </td>
                <td className="tabular" style={{ padding: '8px 10px', textAlign: 'right' }}>{l.quantity}</td>
                <td className="tabular" style={{ padding: '8px 10px', textAlign: 'right' }}>{fmtRs(l.unitPrice)}</td>
                <td className="tabular" style={{ padding: '8px 10px', textAlign: 'right' }}>{fmtRs(l.lineTotalAmount)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      {order && order.payments.length > 0 && (
        <div style={{ display: 'flex', gap: 8, marginTop: 12, flexWrap: 'wrap' }}>
          {order.payments.map((p) => (
            <div key={p.id} style={{ padding: '6px 10px', border: '1px solid var(--border)', borderRadius: 6, fontSize: 12.5 }}>
              <b>{modeLabel(p.paymentMode)}</b> <span className="tabular">Rs. {fmtRs(p.amount)}</span>
              {p.paidByLabel && <span className="muted"> · {p.paidByLabel}</span>}
              {p.chequeNumber && <span className="muted"> · {p.chequeNumber}</span>}
            </div>
          ))}
        </div>
      )}

      {ret && ret.reason && (
        <div style={{ marginTop: 12, padding: '8px 10px', border: '1px dashed var(--border)', borderRadius: 6, fontSize: 12.5 }}>
          <span className="muted">Reason: </span>{ret.reason}
        </div>
      )}

      <div style={{ display: 'flex', justifyContent: 'flex-end', marginTop: 12 }}>
        <div style={{ width: 260 }}>
          {totals.map(([label, value, isNeg]) => (
            <div key={label} style={{ display: 'flex', justifyContent: 'space-between', fontSize: 12.5, padding: '3px 0' }}>
              <span className="muted">{label}</span>
              <span className="tabular">{isNeg ? '− ' : ''}{fmtRs(value)}</span>
            </div>
          ))}
          <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: 14.5, fontWeight: 700, borderTop: '1px solid var(--border)', padding: '6px 0 0', marginTop: 4 }}>
            <span style={{ color: ret ? 'var(--danger, #c62828)' : undefined }}>{ret ? 'Credit note total' : 'Grand total'}</span>
            <span className="tabular">Rs. {fmtRs(grand)}</span>
          </div>
        </div>
      </div>

      <div className="muted" style={{ fontSize: 11, marginTop: 14, textAlign: 'right' }}>
        {order ? `Closed ${order.closedAtUtc ? formatDateTime(order.closedAtUtc) : ''}` : `Returned ${ret!.returnedAtUtc ? formatDateTime(ret!.returnedAtUtc) : ''}`}
      </div>
    </div>
  );
}