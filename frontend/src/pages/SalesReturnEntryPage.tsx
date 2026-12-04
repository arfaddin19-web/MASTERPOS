import { useEffect, useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate, useParams } from 'react-router-dom';
import { AppShell } from '../components/AppShell';
import { getReturnableBill, postSalesReturn, registerCreditNotePrint } from '../api/sales';
import { printCreditNoteSlip } from '../lib/printCreditNote';
import { usePrintContext } from '../lib/printFormat';
import { IS_CANTEEN } from '../lib/edition';
import { useAuth } from '../auth/AuthContext';
import { apiErrorMessage } from '../api/client';

function round2(n: number): number {
  return Math.round(n * 100) / 100;
}

function fmtRs(n: number): string {
  return n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}

function fmtQty(n: number): string {
  return Number.isInteger(n) ? String(n) : n.toLocaleString('en-IN', { maximumFractionDigits: 3 });
}

/**
 * Billing-style sales-return entry. The picked bill loads exactly like the
 * POS bill screen: every line with its quantity, steppers to return individual
 * items (partial), "Return All" for a full-bill return, live refund totals, a
 * compulsory reason, then Post — which stamps the credit note, reverses the
 * sale's accounting and stock, prints the slip and returns to the credit-note
 * page.
 */
export function SalesReturnEntryPage() {
  const { orderId = '' } = useParams();
  const navigate = useNavigate();
  const printCtx = usePrintContext();
  const { session } = useAuth();
  const queryClient = useQueryClient();
  const [qty, setQty] = useState<Record<string, number>>({});
  const [reason, setReason] = useState('');
  const [postError, setPostError] = useState<string | null>(null);

  const billQuery = useQuery({
    queryKey: ['sales-returns', 'billable', orderId],
    queryFn: () => getReturnableBill(orderId),
    staleTime: 0,
    retry: false,
  });
  const bill = billQuery.data;

  useEffect(() => {
    if (bill && Object.keys(qty).length === 0) {
      const init: Record<string, number> = {};
      for (const l of bill.lines) init[l.orderLineId] = l.quantity;
      setQty(init);
    }
  }, [bill]); // eslint-disable-line react-hooks/exhaustive-deps

  const totals = useMemo(() => {
    if (!bill) return null;
    const subTotal = round2(bill.lines.reduce((s, l) => s + l.unitPrice * (qty[l.orderLineId] ?? 0), 0));
    const isFull = Math.abs(bill.subTotalAmount - subTotal) < 0.005;
    const ratio = bill.subTotalAmount > 0 ? subTotal / bill.subTotalAmount : 1;
    const discount = isFull ? bill.discountAmount : round2(bill.discountAmount * ratio);
    const vatable = bill.lines.reduce((s, l) => s + (l.isVatApplicable ? l.unitPrice * (qty[l.orderLineId] ?? 0) : 0), 0);
    const vatableDiscount = bill.subTotalAmount > 0 ? round2((bill.discountAmount * vatable) / bill.subTotalAmount) : 0;
    const vat = round2(((vatable - vatableDiscount) * bill.vatRatePercent) / (100 + bill.vatRatePercent));
    const roundOff = isFull ? bill.roundOffAmount : 0;
    const grand = round2(subTotal - discount) + roundOff;
    const any = bill.lines.some((l) => (qty[l.orderLineId] ?? 0) > 0);
    const all = bill.lines.every((l) => (qty[l.orderLineId] ?? 0) === l.quantity);
    return { subTotal, discount, vat, roundOff, grand, isFull, any, all };
  }, [bill, qty]);

  const setLine = (lineId: string, value: number) =>
    setQty((prev) => ({ ...prev, [lineId]: Math.max(0, Math.min(value, (bill?.lines.find((l) => l.orderLineId === lineId)?.quantity ?? value)))}));

  const fillAll = () => {
    if (!bill) return;
    const init: Record<string, number> = {};
    for (const l of bill.lines) init[l.orderLineId] = l.quantity;
    setQty(init);
    setPostError(null);
  };
  const clearAll = () => {
    if (!bill) return;
    const init: Record<string, number> = {};
    for (const l of bill.lines) init[l.orderLineId] = 0;
    setQty(init);
  };

  const postMutation = useMutation({
    mutationFn: () =>
      postSalesReturn(
        orderId,
        reason.trim(),
        (bill?.lines ?? []).filter((l) => (qty[l.orderLineId] ?? 0) > 0).map((l) => ({ orderLineId: l.orderLineId, quantity: qty[l.orderLineId] })),
      ),
    onSuccess: (created) => {
      queryClient.invalidateQueries({ queryKey: ['sales-returns'] });
      queryClient.invalidateQueries({ queryKey: ['open-orders'] });
      // First print: register (count 1 → no copy stamp) so reprints derive
      // "Copy of Invoice (n)" from the server-side count, best-effort.
      registerCreditNotePrint(created.id)
        .then((count) => printCreditNoteSlip(created, { company: printCtx.company, config: printCtx.configFor('Kot'), cashier: session?.fullName, copyLabel: count <= 1 ? undefined : `Copy of Invoice (${count - 1})` }))
        .catch(() => printCreditNoteSlip(created, { company: printCtx.company, config: printCtx.configFor('Kot'), cashier: session?.fullName }));
      navigate('/pos/returns');
    },
    onError: (e) => setPostError(apiErrorMessage(e)),
  });

  return (
    <AppShell title="Sales Return" subtitle={bill ? `From bill ${bill.billNo} (${bill.billType === 'Pan' ? 'PAN' : 'VAT'}) — return full or partial` : 'Loading the picked bill…'}>
      {!bill ? (
        <div className="empty-state">
          {billQuery.isLoading ? <span className="spinner" /> : <span className="muted">{billQuery.error instanceof Error ? billQuery.error.message : 'Bill not found.'}</span>}
          {billQuery.isError && (
            <button className="btn btn-ghost" onClick={() => navigate(IS_CANTEEN ? '/pos' : '/pos/billing')}>{IS_CANTEEN ? 'Back to POS' : 'Back to Billing'}</button>
          )}
        </div>
      ) : (
        <div className="bill-body">
          <div className="bill-items">
            <div className="bill-items-head">
              <span>Items on bill {bill.billNo} — return the picked quantities</span>
              <div style={{ display: 'flex', gap: 8 }}>
                <button className="btn btn-ghost" onClick={fillAll}>Return All</button>
                <button className="btn btn-ghost" onClick={clearAll}>Clear</button>
              </div>
            </div>
            <div className="bill-items-list">
              <div className="bill-tiles">
                {bill.lines.map((l) => {
                  const v = qty[l.orderLineId] ?? 0;
                  const isActive = v > 0;
                  return (
                    <div key={l.orderLineId} className="bill-tile" style={isActive ? { borderColor: 'var(--gold)' } : { opacity: 0.55 }}>
                      <div className="bt-name">{l.productName}</div>
                      <div className="bt-qty">{v > 0 ? `RETURNING ${fmtQty(v)}` : 'Not returning'}</div>
                      <div className="bt-line">
                        <span className="bt-unit">@ {fmtRs(l.unitPrice)} · billed {fmtQty(l.quantity)}</span>
                        <span className="bt-total">{fmtRs(l.unitPrice * v)}</span>
                      </div>
                      <div style={{ display: 'flex', gap: 6, alignItems: 'center', marginTop: 8 }}>
                        <button className="btn btn-ghost" style={{ padding: '2px 10px', fontSize: 15 }} onClick={() => setLine(l.orderLineId, round2(v - 1))}>−</button>
                        <input
                          className="input"
                          style={{ width: 64, textAlign: 'center', padding: '4px 6px' }}
                          type="number"
                          min={0}
                          max={l.quantity}
                          step={Number.isInteger(l.quantity) ? 1 : 0.5}
                          value={v}
                          onChange={(e) => setLine(l.orderLineId, Number(e.target.value) || 0)}
                        />
                        <button className="btn btn-ghost" style={{ padding: '2px 10px', fontSize: 15 }} onClick={() => setLine(l.orderLineId, round2(v + 1))}>+</button>
                      </div>
                    </div>
                  );
                })}
              </div>
            </div>
          </div>

          <div className="bill-side">
            <div className="bill-sidepanel">
              <div className="sp-title">Refund summary</div>
              <div className="muted" style={{ fontSize: 12 }}>{bill.customerName ? `Customer: ${bill.customerName}` : `# ${bill.orderNumber}`} · {bill.terminalName ?? ''}</div>
              <div className="bill-summary" style={{ marginTop: 2 }}>
                <div className="srow"><span>Returned sub-total</span><span className="tabular">{fmtRs(totals!.subTotal)}</span></div>
                {totals!.discount !== 0 && <div className="srow"><span>Discount (prorated)</span><span className="tabular">({fmtRs(totals!.discount)})</span></div>}
                {totals!.vat !== 0 && <div className="srow"><span>VAT (incl.)</span><span className="tabular">{fmtRs(totals!.vat)}</span></div>}
                {totals!.roundOff !== 0 && <div className="srow"><span>Round off</span><span className="tabular">{fmtRs(totals!.roundOff)}</span></div>}
                <div className="srow total"><span>{totals!.isFull ? 'Full bill' : 'Partial return'}</span><span className="val tabular">{fmtRs(totals!.grand)}</span></div>
                <div className="muted" style={{ fontSize: 11.5, lineHeight: 1.5, marginTop: 4 }}>
                  {totals!.isFull ? 'Everything on the bill is being returned — the credit note equals the full bill.' : `Partial return — only the picked ${bill.lines.filter((l) => (qty[l.orderLineId] ?? 0) > 0).length} of ${bill.lines.length} items are refunded.`}
                </div>
              </div>
            </div>

            <div className="bill-sidepanel">
              <div className="sp-title">Return reason (compulsory)</div>
              <textarea
                className="input"
                rows={3}
                placeholder="e.g. Wrong item served, customer returned the goods…"
                value={reason}
                onChange={(e) => { setReason(e.target.value); setPostError(null); }}
              />
              {postError && (
                <div style={{ padding: '10px 14px', borderRadius: 10, border: '1px solid var(--danger)', background: 'color-mix(in srgb, var(--danger) 8%, transparent)', color: 'var(--danger)', fontSize: 12.5 }}>{postError}</div>
              )}
              {!totals!.any ? (
                <div className="muted" style={{ fontSize: 12 }}>Pick at least one item to return.</div>
              ) : (
                <button
                  className="btn btn-primary"
                  disabled={postMutation.isPending || reason.trim().length === 0}
                  onClick={() => postMutation.mutate()}
                >
                  {postMutation.isPending ? <span className="spinner" /> : `Post Credit Note — Rs. ${fmtRs(totals!.grand)}`}
                </button>
              )}
              <div className="muted" style={{ fontSize: 11.5, lineHeight: 1.5, marginTop: 2 }}>
                Posting stamps a CN-… credit note, reverses the bill's accounting (Cash / Sales / VAT) and moves the returned goods back into stock.
              </div>
            </div>

            <button className="btn btn-ghost" onClick={() => navigate(IS_CANTEEN ? '/pos' : '/pos/billing')}>{IS_CANTEEN ? '← Back to POS' : '← Back to Billing'}</button>
          </div>
        </div>
      )}
    </AppShell>
  );
}