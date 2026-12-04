import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { closeSession, getSessionSummary, listOpenSessions, openSession as openPosSession, reopenSession } from '../api/posSessions';
import { listTerminals } from '../api/terminals';
import { apiErrorMessage } from '../api/client';
import { usePrintContext } from '../lib/printFormat';
import { printSessionCloseSlip } from '../lib/printShiftSlip';
import type { ClosedSessionDto } from '../api/types';

function fmtTime(iso: string): string {
  return new Date(iso).toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit' });
}

function fmtRs(n: number): string {
  return n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}

/**
 * Session End — a cashier closes their shift on one terminal. If no session is
 * open yet the form starts one with the opening cash/petty cash float;
 * otherwise it shows the live ledger recap (expected cash = float + cash
 * sales − refunds − payouts) and closes against the cashier's declared count.
 * The variance is the drawer audit; Day End is built purely on top of these
 * closings.
 *
 * `terminalName` (from the POS header): when empty the browser is unassigned —
 * the modal first asks which register this PC is, remembers it, and only then
 * allows opening a session. Omitted (PosEntryPages) → old localStorage
 * fallback behaviour.
 */
export function SessionEndModal({ onClose, terminalName, onTerminalSaved }: {
  onClose: () => void;
  terminalName?: string;
  onTerminalSaved?: (name: string) => void;
}) {
  const qc = useQueryClient();
  const printCtx = usePrintContext();
  const [float, setFloat] = useState('');
  const [declared, setDeclared] = useState('');
  const [note, setNote] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [closed, setClosed] = useState<ClosedSessionDto | null>(null);
  const [pick, setPick] = useState('');

  const [terminal, setTerminal] = useState(() => {
    if (terminalName !== undefined) return terminalName.trim();
    try { return localStorage.getItem('pos.terminalName')?.trim() || 'Default'; } catch { return 'Default'; }
  });
  const needsPick = terminal === '';

  const terminalsQuery = useQuery({
    queryKey: ['terminals', { active: true }],
    queryFn: () => listTerminals({ activeOnly: true }),
    enabled: needsPick,
    staleTime: 30_000,
  });

  const openList = useQuery({ queryKey: ['pos-sessions', 'open'], queryFn: listOpenSessions, staleTime: 10_000 });
  const summary = useQuery({
    queryKey: ['pos-sessions', 'summary', terminal],
    queryFn: () => getSessionSummary(terminal),
    staleTime: 0,
    refetchInterval: 15_000,
  });

  const currentSession = summary.data && summary.data.terminalName === terminal ? summary.data : null;
  const openStarts = !summary.data;
  const otherOpen = (openList.data ?? []).filter((s) => s.terminalName !== terminal);

  const invalidate = () => {
    qc.invalidateQueries({ queryKey: ['pos-sessions'] });
    qc.invalidateQueries({ queryKey: ['business-days'] });
  };

  const openMutation = useMutation({
    mutationFn: () => openPosSession({ terminalName: terminal, float: Number(float) }),
    onSuccess: () => { setError(null); setClosed(null); qc.invalidateQueries({ queryKey: ['pos-sessions'] }); onClose(); },
    onError: (e) => setError(apiErrorMessage(e)),
  });

  const closeMutation = useMutation({
    mutationFn: () => closeSession(currentSession!.id, { declaredCash: Number(declared), note: note.trim() || null }),
    onSuccess: (s) => { setClosed(s); setDeclared(''); setNote(''); setError(null); invalidate(); },
    onError: (e) => setError(apiErrorMessage(e)),
  });

  const reopenMutation = useMutation({
    mutationFn: () => reopenSession(closed!.id),
    onSuccess: () => { setClosed(null); invalidate(); },
    onError: (e) => setError(apiErrorMessage(e)),
  });

  const declaredPreview = declared ? Number(declared) : 0;
  const variancePreview = declared ? declaredPreview - currentSession!.expectedCash : 0;

  return (
    <div className="modal-backdrop" onClick={onClose}>
      <div className="card modal-card" style={{ width: 720, maxWidth: '95vw', maxHeight: '90vh', display: 'flex', flexDirection: 'column' }} onClick={(e) => e.stopPropagation()}>
        <div className="modal-head">
          <b>Session End — {terminal}</b>
          <button className="btn-ghost" style={{ border: 'none', background: 'none' }} onClick={onClose}>✕</button>
        </div>

        {needsPick ? (
          <div style={{ padding: '14px 18px', display: 'flex', flexDirection: 'column', gap: 12 }}>
            <div>
              This browser isn't assigned to a terminal yet. Choose which register (PC) this is — it'll be
              remembered on this PC from now on, and only this terminal's session can be opened here.
            </div>
            <select className="input" style={{ maxWidth: 320 }} value={pick} onChange={(e) => setPick(e.target.value)}>
              <option value="">Select terminal…</option>
              {(terminalsQuery.data ?? []).map((t) => (
                <option key={t.id} value={t.name}>{t.name}</option>
              ))}
            </select>
            {pick && (
              <div className="muted" style={{ fontSize: 12 }}>
                You'll be opening the session on <b>{pick}</b>. Sessions are single-per-terminal — if that register's
                session is already open, this will be blocked.
              </div>
            )}
            {error && <div style={{ color: 'var(--danger, #c62828)', fontSize: 12.5 }}>{error}</div>}
            <button
              className="btn btn-primary"
              style={{ alignSelf: 'flex-start' }}
              disabled={!pick}
              onClick={() => {
                setTerminal(pick);
                try { localStorage.setItem('pos.terminalName', pick); } catch { /* ignore */ }
                onTerminalSaved?.(pick);
                setPick('');
                setError(null);
              }}
            >
              Save &amp; continue
            </button>
          </div>
        ) : closed ? (
          <div style={{ padding: '14px 18px', display: 'flex', flexDirection: 'column', gap: 12 }}>
            <div style={{ color: 'var(--success, #1b7f3b)', fontSize: 13 }}>
              Session on <b>{closed.terminalName}</b> closed ({fmtTime(closed.closedAtUtc)}).
            </div>
            <div className="card" style={{ padding: 12, display: 'flex', flexDirection: 'column', gap: 4 }}>
              <div className="kvline"><span className="muted">Expected cash</span><b>Rs. {fmtRs(closed.expectedCash)}</b></div>
              <div className="kvline"><span className="muted">Declared cash</span><b>Rs. {fmtRs(closed.declaredCash)}</b></div>
              <div className="kvline"><span className="muted">Variance</span><b style={{ color: closed.variance >= 0 ? 'var(--success, #1b7f3b)' : 'var(--danger, #c62828)' }}>{closed.variance >= 0 ? '+' : ''}Rs. {fmtRs(closed.variance)}</b></div>
            </div>
            <div style={{ display: 'flex', gap: 10 }}>
              <button className="btn btn-primary" onClick={() => printSessionCloseSlip(closed, { company: printCtx.company, config: printCtx.configFor('Kot') })}>Print slip</button>
              <button className="btn" onClick={onClose}>Done</button>
              <button
                className="btn btn-ghost"
                style={{ marginLeft: 'auto', color: 'var(--danger, #c62828)' }}
                disabled={reopenMutation.isPending}
                onClick={() => { if (window.confirm('Reopen this closed session? Its declared cash will be cleared.')) reopenMutation.mutate(); }}
              >
                Reopen
              </button>
            </div>
          </div>
        ) : currentSession ? (
          <div style={{ padding: '14px 18px', display: 'flex', flexDirection: 'column', gap: 12 }}>
            <div className="muted" style={{ fontSize: 12 }}>
              Opened {fmtTime(currentSession.openedAtUtc)} · Cashier: {currentSession.cashierName ?? '—'} · Float: Rs. {fmtRs(currentSession.floatAmount)} — tally updates live from the books.
            </div>

            <div className="card" style={{ padding: 12, maxWidth: 480 }}>
              {[
                ['Float (opening)', currentSession.floatAmount],
                ['Cash sales', currentSession.cashCollected],
                ['Card sales', currentSession.cardCollected],
                ['Other (eSewa etc.)', currentSession.otherCollected],
                ['Cash refunds', -currentSession.refundCash],
                ['Till payouts', -currentSession.payoutTotal],
              ].map(([label, v]) => (
                <div className="kvline" key={String(label)}>
                  <span className="muted">{String(label)}</span>
                  <span className="tabular">Rs. {fmtRs(Number(v))}</span>
                </div>
              ))}
              <div className="kvline" style={{ borderTop: '1px solid var(--border)', marginTop: 6, paddingTop: 6 }}>
                <b>Expected cash</b><b>Rs. {fmtRs(currentSession.expectedCash)}</b>
              </div>
            </div>

            <div style={{ display: 'flex', gap: 12, alignItems: 'flex-end' }}>
              <div style={{ display: 'flex', flexDirection: 'column', gap: 4, flex: 1 }}>
                <span className="muted" style={{ fontSize: 12 }}>Declared cash (counted) — Rs.</span>
                <input className="input" type="number" min={0} step="0.01" placeholder={String(currentSession.expectedCash)} value={declared}
                  onChange={(e) => { setDeclared(e.target.value); setError(null); }} />
              </div>
              <div style={{ display: 'flex', flexDirection: 'column', gap: 4, flex: 1 }}>
                <span className="muted" style={{ fontSize: 12 }}>Variance preview</span>
                <div className="input" style={{ cursor: 'not-allowed', opacity: 0.9 }}>
                  <b style={{ color: variancePreview >= 0 ? 'var(--success, #1b7f3b)' : 'var(--danger, #c62828)' }}>
                    {declared ? `${variancePreview >= 0 ? '+' : ''}Rs. ${fmtRs(variancePreview)}` : '—'}
                  </b>
                </div>
              </div>
            </div>
            <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
              <span className="muted" style={{ fontSize: 12 }}>Note (optional)</span>
              <input className="input" placeholder="e.g. Rs. 50 short — asked Ramesh to recheck" value={note} onChange={(e) => setNote(e.target.value)} />
            </div>

            {error && <div style={{ color: 'var(--danger, #c62828)', fontSize: 12.5 }}>{error}</div>}

            <div style={{ display: 'flex', gap: 10, alignItems: 'center' }}>
              <button
                className="btn btn-primary"
                disabled={!declared || closeMutation.isPending}
                onClick={() => {
                  if (window.confirm(`Close the session on '${terminal}' with declared cash Rs. ${fmtRs(declaredPreview)}?\nExpected: Rs. ${fmtRs(currentSession.expectedCash)} · Variance: ${variancePreview >= 0 ? '+' : ''}Rs. ${fmtRs(variancePreview)}`)) closeMutation.mutate();
                }}
              >
                {closeMutation.isPending ? <span className="spinner" /> : `Close session — variance ${variancePreview >= 0 ? '+' : ''}Rs. ${fmtRs(variancePreview)}`}
              </button>
              <button className="btn" onClick={() => setError(null)} disabled={!error}>Clear error</button>
            </div>
          </div>
        ) : openStarts ? (
          <div style={{ padding: '14px 18px', display: 'flex', flexDirection: 'column', gap: 12 }}>
            <div>
              No session is open on <b>{terminal}</b>. Start one now — count the petty cash / opening cash into the
                drawer; it becomes the base for expected cash at close.
              </div>
            <div style={{ display: 'flex', flexDirection: 'column', gap: 4, maxWidth: 280 }}>
              <span className="muted" style={{ fontSize: 12 }}>Opening cash / petty cash (counted) — Rs.</span>
              <input className="input" type="number" min={0} step="0.01" placeholder="e.g. 5000" value={float} onChange={(e) => { setFloat(e.target.value); setError(null); }} />
            </div>
            {error && <div style={{ color: 'var(--danger, #c62828)', fontSize: 12.5 }}>{error}</div>}
            <button className="btn btn-primary" style={{ alignSelf: 'flex-start' }} disabled={float === '' || openMutation.isPending} onClick={() => openMutation.mutate()}>
              {openMutation.isPending ? <span className="spinner" /> : 'Open session'}
            </button>
          </div>
        ) : (
          <div className="empty-state" style={{ padding: 24 }}><span className="spinner" /></div>
        )}

        {otherOpen.length > 0 && !closed && (
          <div className="muted" style={{ padding: '0 18px 14px', fontSize: 11.5, lineHeight: 1.6 }}>
            Also open: {otherOpen.map((s) => `${s.terminalName}${s.cashierName ? ` (${s.cashierName})` : ''}`).join(', ')}.
            {currentSession && !closed && (
              <span style={{ display: 'block', marginTop: 4 }}>
                Repeat this flow on each terminal before the day can be closed.
              </span>
            )}
          </div>
        )}
      </div>
    </div>
  );
}