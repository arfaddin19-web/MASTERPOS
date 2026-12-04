import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { openSession } from '../api/posSessions';
import { listTerminals } from '../api/terminals';
import { apiErrorMessage } from '../api/client';
/**
 * Open Session — the dedicated "start your shift" surface. Every register must
 * have a session open (with the drawer counted) before it can bill. Counting
 * the petty cash / opening cash into the drawer becomes the base for expected
 * cash at close, so this screen asks for the counted float up-front and opens
 * the session in one step. It is deliberately separate from Session End — the
 * close/declared-cash flow — so starting a shift never shows the end-of-day
 * page. One session per cashier across the whole branch is enforced server-side.
 */
export function OpenSessionModal({ terminalName, onTerminalChosen, onClose }: {
  terminalName?: string;
  onTerminalChosen?: (terminal: string) => void;
  onClose: () => void;
}) {
  const qc = useQueryClient();
  const [terminal, setTerminal] = useState(() =>
    terminalName?.trim() || (() => { try { return localStorage.getItem('pos.terminalName')?.trim() || 'Default'; } catch { return 'Default'; } })());
  const [float, setFloat] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [needsPick, setNeedsPick] = useState(() => terminalName === undefined || terminalName.trim() === '');
  const [pick, setPick] = useState('');

  const terminalsQuery = useQuery({
    queryKey: ['terminals', { active: true }],
    queryFn: () => listTerminals({ activeOnly: true }),
    enabled: needsPick,
    staleTime: 30_000,
  });

  const openMutation = useMutation({
    mutationFn: () => openSession({ terminalName: terminal, float: Number(float) }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['pos-sessions'] }); onClose(); },
    onError: (e) => setError(apiErrorMessage(e)),
  });

  return (
    <div className="modal-backdrop" onClick={onClose}>
      <div className="card modal-card" style={{ maxWidth: 430 }} onClick={(e) => e.stopPropagation()}>
        <div className="modal-head">
          <b>Open session — {needsPick ? (pick || 'pick your register') : terminal}</b>
          <button className="btn-ghost" style={{ border: 'none', background: 'none' }} onClick={onClose}>✕</button>
        </div>

        {needsPick ? (
          <div style={{ padding: '14px 18px', display: 'flex', flexDirection: 'column', gap: 12 }}>
            <div>
              This browser isn't assigned to a register yet. Choose which register (PC) this is — it'll be remembered
              on this PC from now on, and only this terminal's session can be opened here.
            </div>
            <select className="input" style={{ maxWidth: 320 }} value={pick} onChange={(e) => { setPick(e.target.value); setError(null); }}>
              <option value="">Select terminal…</option>
              {(terminalsQuery.data ?? []).map((t) => (
                <option key={t.id} value={t.name}>{t.name}</option>
              ))}
            </select>
            {!terminalsQuery.isLoading && !terminalsQuery.error && (terminalsQuery.data ?? []).length === 0 && (
              <div className="muted" style={{ fontSize: 12 }}>
                No active terminals on this branch yet — add one under Settings → Terminals first.
              </div>
            )}
            {terminalsQuery.isError && <div style={{ color: 'var(--danger, #c62828)', fontSize: 12.5 }}>{apiErrorMessage(terminalsQuery.error)}</div>}
            {pick && (
              <div className="muted" style={{ fontSize: 12 }}>
                You'll be opening the session on <b>{pick}</b>. Sessions are one-per-cashier across the whole branch —
                if you already have a session open on another register, this will be blocked until you end it there.
              </div>
            )}
            {error && <div style={{ color: 'var(--danger, #c62828)', fontSize: 12.5 }}>{error}</div>}
            <button
              className="btn btn-primary"
              style={{ alignSelf: 'flex-start' }}
              disabled={!pick}
              onClick={() => { setTerminal(pick); setNeedsPick(false); onTerminalChosen?.(pick); }}
            >
              Continue
            </button>
          </div>
        ) : (
          <div style={{ padding: '14px 18px', display: 'flex', flexDirection: 'column', gap: 12 }}>
            <div>
              No session is open on <b>{terminal}</b>. Start it now — count the petty cash / opening cash into the
              drawer; it becomes the base for expected cash at close.
            </div>
            <div style={{ display: 'flex', flexDirection: 'column', gap: 4, maxWidth: 280 }}>
              <span className="muted" style={{ fontSize: 12 }}>Opening cash / petty cash (counted) — Rs.</span>
              <input className="input" type="number" min={0} step="0.01" placeholder="e.g. 5000" value={float} onChange={(e) => { setFloat(e.target.value); setError(null); }} />
            </div>
            {error && <div style={{ color: 'var(--danger, #c62828)', fontSize: 12.5 }}>{error}</div>}
            <button
              className="btn btn-primary"
              style={{ alignSelf: 'flex-start' }}
              disabled={float === '' || openMutation.isPending}
              onClick={() => openMutation.mutate()}
            >
              {openMutation.isPending ? <span className="spinner" /> : 'Open session'}
            </button>
            <div className="muted" style={{ fontSize: 11.5, lineHeight: 1.6 }}>
              One session per cashier across the whole branch — if you already have a session open elsewhere, this will
              be blocked until you end that one first (Session End on that register).
            </div>
          </div>
        )}
      </div>
    </div>
  );
}

export default OpenSessionModal;
