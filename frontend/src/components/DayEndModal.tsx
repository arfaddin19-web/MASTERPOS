import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { endBusinessDay, getBusinessDaySummary, reopenBusinessDay } from '../api/businessDays';
import { apiErrorMessage } from '../api/client';
import { usePrintContext } from '../lib/printFormat';
import { printDayEndSlip } from '../lib/printShiftSlip';

function todayLocal(): string {
  const d = new Date();
  return `${d.getUTCFullYear()}-${`${d.getUTCMonth() + 1}`.padStart(2, '0')}-${`${d.getUTCDate()}`.padStart(2, '0')}`;
}

function fmtRs(n: number): string {
  return n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}

function fmtDT(iso: string): string {
  return new Date(iso).toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit' });
}

/**
 * Day End — closes the whole business day at branch level. The ledger totals
 * (sales by mode, refunds, payouts) plus every terminal's closed session make
 * up the Z-style recap; the day can only end once every terminal that touched
 * cash has a closed session. Ending blocks new billing for that date until the
 * day is reopened (audit-logged).
 */
export function DayEndModal({ onClose }: { onClose: () => void }) {
  const qc = useQueryClient();
  const printCtx = usePrintContext();
  const [businessDate, setBusinessDate] = useState(todayLocal());
  const [declared, setDeclared] = useState('');
  const [note, setNote] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState<{ declared: number; variance: number } | null>(null);

  const summary = useQuery({
    queryKey: ['business-days', businessDate],
    queryFn: () => getBusinessDaySummary(businessDate),
    staleTime: 0,
  });

  const invalidate = () => {
    qc.invalidateQueries({ queryKey: ['business-days'] });
    qc.invalidateQueries({ queryKey: ['pos-sessions'] });
  };

  const endMutation = useMutation({
    mutationFn: () => endBusinessDay({ businessDate, declaredCashTotal: Number(declared), notes: note.trim() || null }),
    onSuccess: (s) => {
      const variance = Math.round((Number(declared) - s.expectedCashTotal) * 100) / 100;
      setDone({ declared: Number(declared), variance });
      setError(null);
      invalidate();
      printDayEndSlip(s, Number(declared), variance, { company: printCtx.company, config: printCtx.configFor('Kot') });
    },
    onError: (e) => setError(apiErrorMessage(e)),
  });

  const reopenMutation = useMutation({
    mutationFn: () => reopenBusinessDay(businessDate),
    onSuccess: () => { setDone(null); setError(null); invalidate(); },
    onError: (e) => setError(apiErrorMessage(e)),
  });

  const day = summary.data;
  const anyOpen = day ? day.sessions.length === 0 && businessDate === todayLocal() : false;
  // QA UI-012 (re-test round): "Expected cash" sums only CLOSED sessions while
  // "Cash sales" is the whole day's tally — whenever they diverge, say why
  // instead of letting the two headline numbers read as a calculation bug.
  // The uncovered amount is exactly the cash moved outside any closed session
  // (a session still open after a reopen, or none closed at all).
  const closedCash = day ? day.sessions.reduce((s, x) => s + x.cashCollected, 0) : 0;
  const uncoveredCash = day ? Math.max(0, Math.round((day.cashCollected - closedCash) * 100) / 100) : 0;

  return (
    <div className="modal-backdrop" onClick={onClose}>
      <div className="card modal-card" style={{ width: 860, maxWidth: '95vw', maxHeight: '90vh', display: 'flex', flexDirection: 'column' }} onClick={(e) => e.stopPropagation()}>
        <div className="modal-head">
          <b>Day End</b>
          <button className="btn-ghost" style={{ border: 'none', background: 'none' }} onClick={onClose}>✕</button>
        </div>

        <div style={{ padding: '14px 18px', display: 'flex', flexDirection: 'column', gap: 12 }}>
          <div style={{ display: 'flex', gap: 10, alignItems: 'flex-end', flexWrap: 'wrap' }}>
            <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
              <span className="muted" style={{ fontSize: 12 }}>Business date</span>
              <input className="input" type="date" value={businessDate} onChange={(e) => { setBusinessDate(e.target.value); setDone(null); }} />
            </div>
            {day?.closedAtUtc && (
              <div style={{ color: 'var(--danger, #c62828)', fontSize: 12.5, paddingBottom: 8 }}>
                Day is CLOSED at {fmtDT(day.closedAtUtc)} — new sales are blocked.
              </div>
            )}
          </div>

          {done && (
            <div style={{ color: 'var(--success, #1b7f3b)', fontSize: 13 }}>
              <b>{businessDate}</b> is closed — expected Rs. {fmtRs(day?.expectedCashTotal ?? 0)}, declared Rs. {fmtRs(done.declared)}, variance {done.variance >= 0 ? '+' : ''}Rs. {fmtRs(done.variance)}.
            </div>
          )}

          {error && <div style={{ color: 'var(--danger, #c62828)', fontSize: 12.5 }}>{error}</div>}

          {day && (
            <>
              {day.unclosedTerminals.length > 0 && !day.closedAtUtc && (
                <div style={{ background: 'color-mix(in srgb, var(--danger, #c62828) 8%, transparent)', border: '1px solid color-mix(in srgb, var(--danger, #c62828) 45%, transparent)', borderRadius: 6, padding: '8px 12px', fontSize: 12.5, color: 'var(--danger, #c62828)' }}>
                  Day cannot end yet: no closed session covers <b>{day.unclosedTerminals.map((t) => `'${t}'`).join(', ')}</b>. Close those terminal sessions first (Session End).
                </div>
              )}

              {day.openTables.length > 0 && !day.closedAtUtc && (
                <div style={{ background: 'color-mix(in srgb, var(--danger, #c62828) 8%, transparent)', border: '1px solid color-mix(in srgb, var(--danger, #c62828) 45%, transparent)', borderRadius: 6, padding: '8px 12px', fontSize: 12.5, color: 'var(--danger, #c62828)' }}>
                  Day cannot end yet: these tables are still occupied — <b>{day.openTables.map((t) => `'${t}'`).join(', ')}</b>. Clear those tables first (close or cancel their bills).
                </div>
              )}

              <div className="card" style={{ padding: 12, display: 'flex', flexDirection: 'column', gap: 4 }}>
                <div className="kvline"><span className="muted">Cash sales</span><span className="tabular">Rs. {fmtRs(day.cashCollected)}</span></div>
                <div className="kvline"><span className="muted">Card sales</span><span className="tabular">Rs. {fmtRs(day.cardCollected)}</span></div>
                <div className="kvline"><span className="muted">Other (eSewa etc.)</span><span className="tabular">Rs. {fmtRs(day.otherCollected)}</span></div>
                <div className="kvline"><span className="muted">Cash refunds</span><span className="tabular">(Rs. {fmtRs(day.refundCash)})</span></div>
                <div className="kvline"><span className="muted">Till payouts</span><span className="tabular">(Rs. {fmtRs(day.payoutTotal)})</span></div>
                <div className="kvline" style={{ borderTop: '1px solid var(--border)', marginTop: 6, paddingTop: 6 }}>
                  <b>Expected cash (total)</b><b>Rs. {fmtRs(day.expectedCashTotal)}</b>
                </div>
                {/* QA UI-012 (re-test round): expected cash is NOT the day's
                    cash sales — it is closed sessions only (float + cash −
                    refunds − payouts). State the formula always, and name the
                    exact uncovered amount whenever sales happened outside a
                    closed session (reopened/never-closed drawer): that state
                    is what read as a calculation bug (2,200 vs 1,400). */}
                <div className="muted" style={{ fontSize: 11.5, marginTop: 2 }}>
                  Closed sessions only — drawer float + cash − refunds − payouts; not the day's sales total.
                </div>
                {uncoveredCash > 0 && (
                  <div className="muted" style={{ fontSize: 11.5, marginTop: 2 }}>
                    {day.sessions.length === 0
                      ? 'Pending — no terminal session is closed yet, so this is an estimate. Close each terminal (Session End) to finalise it.'
                      : `Rs. ${fmtRs(uncoveredCash)} of today's cash sales came from a session that is still open and is not in this total. Close it (Session End) for the figures to tie out.`}
                  </div>
                )}
              </div>

              <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
                <span className="sp-title" style={{ margin: 0 }}>Closed terminal sessions ({day.sessions.length})</span>
                {day.sessions.length === 0 ? (
                  <div className="muted" style={{ fontSize: 12 }}>
                    {anyOpen ? 'Nothing closed yet — end your session on each terminal first.' : 'No closed sessions on this date.'}
                  </div>
                ) : (
                  <div style={{ border: '1px solid var(--border)', borderRadius: 6, maxHeight: 180, overflowY: 'auto' }}>
                    {day.sessions.map((s) => (
                      <div key={s.id} style={{ padding: '7px 12px', borderBottom: '1px solid color-mix(in srgb, var(--border) 55%, transparent)', fontSize: 12.5, display: 'flex', gap: 12, justifyContent: 'space-between' }}>
                        <div>
                          <b>{s.terminalName}</b>{s.cashierName ? <span className="muted"> · {s.cashierName}</span> : ''}
                          <span className="muted" style={{ fontSize: 11, marginLeft: 8 }}>closed {fmtDT(s.closedAtUtc)}</span>
                        </div>
                        <div className="tabular">
                          exp {fmtRs(s.expectedCash)} · dec {fmtRs(s.declaredCash)} · var <span style={{ color: s.variance >= 0 ? 'var(--success, #1b7f3b)' : 'var(--danger, #c62828)' }}>{s.variance >= 0 ? '+' : ''}{fmtRs(s.variance)}</span>
                        </div>
                      </div>
                    ))}
                  </div>
                )}
              </div>

              {!day.closedAtUtc ? (
                <div style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
                  <div style={{ display: 'flex', gap: 12 }}>
                    <div style={{ display: 'flex', flexDirection: 'column', gap: 4, flex: 1 }}>
                      <span className="muted" style={{ fontSize: 12 }}>Declared cash (counted, all terminals) — Rs.</span>
                      <input className="input" type="number" min={0} step="0.01" placeholder={String(day.expectedCashTotal || 0)} value={declared} onChange={(e) => setDeclared(e.target.value)} />
                    </div>
                    <div style={{ display: 'flex', flexDirection: 'column', gap: 4, flex: 1 }}>
                      <span className="muted" style={{ fontSize: 12 }}>Note (optional)</span>
                      <input className="input" placeholder="e.g. Rs. 25 short at Counter 1" value={note} onChange={(e) => setNote(e.target.value)} />
                    </div>
                  </div>
                  <div>
                    <button
                      className="btn btn-primary"
                      disabled={declared === '' || endMutation.isPending || day.unclosedTerminals.length > 0 || day.openTables.length > 0}
                      onClick={() => {
                        const expected = day.expectedCashTotal;
                        const v = Number(declared) - expected;
                        if (window.confirm(`End the business day ${businessDate}?\nExpected cash: Rs. ${fmtRs(expected)}\nDeclared: Rs. ${fmtRs(Number(declared))}\nVariance: ${v >= 0 ? '+' : ''}Rs. ${fmtRs(v)}\n\nNew bills/returns/payouts for this date will be blocked until the day is reopened.`)) endMutation.mutate();
                      }}
                    >
                      {endMutation.isPending ? <span className="spinner" /> : 'End Day — close this business date'}
                    </button>
                    {day.sessions.length === 0 && (
                      <span className="muted" style={{ fontSize: 11.5, marginLeft: 10 }}>No sessions yet — you can close an empty day.</span>
                    )}
                  </div>
                </div>
              ) : (
                <div>
                  <button
                    className="btn btn-ghost"
                    style={{ color: 'var(--danger, #c62828)' }}
                    disabled={reopenMutation.isPending}
                    onClick={() => { if (window.confirm(`Reopen the business day ${businessDate}? Billing for this date will resume.`)) reopenMutation.mutate(); }}
                  >
                    Reopen day
                  </button>
                  <button className="btn" style={{ marginLeft: 10 }} onClick={() => day && printDayEndSlip(day, done?.declared ?? Number(declared), done?.variance ?? 0, { company: printCtx.company, config: printCtx.configFor('Kot') })}>
                    Print Z summary
                  </button>
                </div>
              )}
            </>
          )}
        </div>
      </div>
    </div>
  );
}