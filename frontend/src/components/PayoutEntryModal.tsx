import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { createPayout, listPayouts, voidPayout } from '../api/payouts';
import { listAccounts } from '../api/accounting';
import { apiErrorMessage } from '../api/client';
import type { PayoutDto } from '../api/types';

function todayLocal(): string {
  const d = new Date();
  return `${d.getFullYear()}-${`${d.getMonth() + 1}`.padStart(2, '0')}-${`${d.getDate()}`.padStart(2, '0')}`;
}

function fmtTime(iso: string): string {
  return new Date(iso).toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit' });
}

function fmtRs(n: number): string {
  return n.toLocaleString('en-IN', { minimumFractionDigits: 0, maximumFractionDigits: 2 });
}

/**
 * Payout Entry — money taken out of the till during the day. Each payout auto-
 * posts a journal (Debit the chosen cash-out account, Credit Cash). The form
 * stays open for the next payout and the day's register is shown underneath.
 */
export function PayoutEntryModal({ onClose }: { onClose: () => void }) {
  const qc = useQueryClient();
  const [amount, setAmount] = useState('');
  const [reason, setReason] = useState('');
  const [receivedBy, setReceivedBy] = useState('');
  const [accountId, setAccountId] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState<string | null>(null);

  const terminalName = (() => { try { return localStorage.getItem('pos.terminalName')?.trim() || 'Default'; } catch { return 'Default'; } })();
  const today = todayLocal();

  const accountsQuery = useQuery({ queryKey: ['accounts'], queryFn: listAccounts, staleTime: 30_000 });
  const registerQuery = useQuery({ queryKey: ['payouts', today], queryFn: () => listPayouts(today, today), staleTime: 0 });

  const pickable = (accountsQuery.data ?? []).filter(
    (a) => !a.isGroup && a.accountType === 'Expense',
  );

  const invalidate = () => qc.invalidateQueries({ queryKey: ['payouts'] });

  const createMutation = useMutation({
    mutationFn: () => createPayout({
      amount: Number(amount),
      reason: reason.trim(),
      receivedByName: receivedBy.trim() || null,
      terminalName,
      accountId: accountId || null,
    }),
    onSuccess: (p) => {
      setAmount('');
      setReason('');
      setReceivedBy('');
      setAccountId('');
      setError(null);
      setSaved(`Payout ${p.payoutNumber} of Rs. ${fmtRs(p.amount)} saved — journal posted.`);
      invalidate();
    },
    onError: (e) => { setError(apiErrorMessage(e)); setSaved(null); },
  });

  const voidMutation = useMutation({
    mutationFn: (id: string) => voidPayout(id),
    onSuccess: () => { invalidate(); setSaved('Payout voided — the mirror journal was posted.'); },
    onError: (e) => setError(apiErrorMessage(e)),
  });

  const canSave = Number(amount) > 0 && reason.trim().length > 0 && !createMutation.isPending;
  const register = registerQuery.data ?? [];
  const dayTotal = register.filter((p) => !p.voidedAtUtc).reduce((s, p) => s + p.amount, 0);

  return (
    <div className="modal-backdrop" onClick={onClose}>
      <div className="card modal-card" style={{ width: 880, maxWidth: '95vw', maxHeight: '90vh', display: 'flex', flexDirection: 'column' }} onClick={(e) => e.stopPropagation()}>
        <div className="modal-head">
          <b>Payout Entry</b>
          <button className="btn-ghost" style={{ border: 'none', background: 'none' }} onClick={onClose}>✕</button>
        </div>

        <div style={{ display: 'flex', gap: 18, padding: '14px 18px', flexWrap: 'wrap' }}>
          <div style={{ flex: '1 1 320px', display: 'flex', flexDirection: 'column', gap: 12 }}>
            <div style={{ display: 'flex', gap: 12, alignItems: 'flex-end' }}>
              <div style={{ display: 'flex', flexDirection: 'column', gap: 4, flex: 2 }}>
                <span className="muted" style={{ fontSize: 12 }}>Amount (Rs.)</span>
                <input className="input" type="number" min={0} step="0.01" placeholder="0.00" value={amount} onChange={(e) => { setAmount(e.target.value); setSaved(null); }} />
              </div>
              <div style={{ display: 'flex', flexDirection: 'column', gap: 4, flex: 1 }}>
                <span className="muted" style={{ fontSize: 12 }}>Reason / purpose <span style={{ color: 'var(--danger, #c62828)' }}>*</span></span>
                <input className="input" placeholder="e.g. vegetables for the day, petty cash" value={reason} onChange={(e) => { setReason(e.target.value); setSaved(null); }} />
              </div>
            </div>

            <div style={{ display: 'flex', gap: 12, alignItems: 'flex-end' }}>
              <div style={{ display: 'flex', flexDirection: 'column', gap: 4, flex: 1 }}>
                <span className="muted" style={{ fontSize: 12 }}>Received by (drawn by)</span>
                <input className="input" placeholder="Who took the money" value={receivedBy} onChange={(e) => setReceivedBy(e.target.value)} />
              </div>
              <div style={{ display: 'flex', flexDirection: 'column', gap: 4, flex: 1 }}>
                <span className="muted" style={{ fontSize: 12 }}>Cash-out account (Debit)</span>
                <select className="input" value={accountId} onChange={(e) => setAccountId(e.target.value)}>
                  <option value="">Cash Out (auto-create if missing)</option>
                  {pickable.map((a) => (
                    <option key={a.id} value={a.id}>{a.name}</option>
                  ))}
                </select>
              </div>
            </div>

            <div style={{ display: 'flex', gap: 10, alignItems: 'center' }}>
              <button className="btn btn-primary" disabled={!canSave} onClick={() => createMutation.mutate()}>
                {createMutation.isPending ? <span className="spinner" /> : `Payout — Cash Out Rs. ${fmtRs(Number(amount) || 0)}`}
              </button>
              {terminalName && <span className="muted" style={{ fontSize: 12 }}>Terminal: {terminalName}</span>}
            </div>

            {error && <div style={{ color: 'var(--danger, #c62828)', fontSize: 12.5, lineHeight: 1.45 }}>{error}</div>}
            {saved && <div style={{ color: 'var(--success, #1b7f3b)', fontSize: 12.5 }}>{saved}</div>}
          </div>

          <div style={{ flex: '1 1 360px', minWidth: 320, display: 'flex', flexDirection: 'column', gap: 8 }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
              <span className="sp-title" style={{ margin: 0 }}>Today's payouts — {today}</span>
              <span className="muted" style={{ fontSize: 12 }}>Total: <b>Rs. {fmtRs(dayTotal)}</b></span>
            </div>
            <div style={{ border: '1px solid var(--border)', borderRadius: 6, maxHeight: 340, overflowY: 'auto' }}>
              {registerQuery.isLoading ? (
                <div className="empty-state"><span className="spinner" /></div>
              ) : register.length === 0 ? (
                <div className="empty-state"><span className="muted">No payouts recorded on this date.</span></div>
              ) : (
                register.map((p: PayoutDto) => (
                  <div key={p.id} style={{ padding: '9px 12px', borderBottom: '1px solid color-mix(in srgb, var(--border) 55%, transparent)', opacity: p.voidedAtUtc ? 0.55 : 1 }}>
                    <div style={{ display: 'flex', justifyContent: 'space-between', gap: 10, alignItems: 'center' }}>
                      <div>
                        <div style={{ fontWeight: 600, fontSize: 13.5 }}>
                          {p.payoutNumber}{p.voidedAtUtc && <span style={{ color: 'var(--danger, #c62828)', marginLeft: 8, fontSize: 11 }}>VOIDED</span>}
                          <span className="muted" style={{ fontWeight: 400, marginLeft: 8, fontSize: 11.5 }}>{fmtTime(p.payoutDateUtc)}</span>
                        </div>
                        <div style={{ fontSize: 12.5 }}>{p.reason}</div>
                        <div className="muted" style={{ fontSize: 11 }}>
                          {p.accountName}{p.receivedByName ? ` · to ${p.receivedByName}` : ''}{p.cashierName ? ` · ${p.cashierName}` : ''}{p.terminalName ? ` · ${p.terminalName}` : ''}
                        </div>
                      </div>
                      <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
                        <span className="tabular" style={{ fontWeight: 700 }}>Rs. {fmtRs(p.amount)}</span>
                        {!p.voidedAtUtc && (
                          <button
                            className="btn btn-ghost"
                            style={{ padding: '4px 8px', fontSize: 11, color: 'var(--danger, #c62828)' }}
                            disabled={voidMutation.isPending}
                            onClick={() => { if (window.confirm(`Void payout ${p.payoutNumber} of Rs. ${fmtRs(p.amount)}? The mirror journal (Debit Cash) will be posted.`)) voidMutation.mutate(p.id); }}
                          >
                            Void
                          </button>
                        )}
                      </div>
                    </div>
                  </div>
                ))
              )}
            </div>
          </div>
        </div>

        <div className="muted" style={{ padding: '0 18px 14px', fontSize: 11.5, lineHeight: 1.5 }}>
          Every payout posts an auto journal — {accountId ? <b>Debit the selected account · Credit Cash</b> : <b>Debit "Cash Out" · Credit Cash</b>}. Voiding a payout posts the mirror journal so the drawer audit nets back to zero.
        </div>
      </div>
    </div>
  );
}