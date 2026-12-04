import { useQuery } from '@tanstack/react-query';
import { getSessionSummary } from '../api/posSessions';
import type { PosSessionSummaryDto } from '../api/types';

export type SessionGateState = 'ok' | 'no-session' | 'other-cashier';

/**
 * Live view of the session open on this browser's terminal ('' → 'Default'),
 * refetched while a bill screen is mounted so opening/closing a session flips
 * the billing gate without a reload.
 */
export function useBillingSession(terminalName: string) {
  const terminal = terminalName.trim() || 'Default';
  const query = useQuery({
    queryKey: ['pos-sessions', 'summary', terminal],
    queryFn: () => getSessionSummary(terminal),
    staleTime: 0,
    refetchInterval: 20_000,
  });
  const summary = query.data && query.data.terminalName === terminal ? query.data : null;
  return { terminal, summary, loading: query.isLoading };
}

/** Matches the backend gate: billing needs an open session started by THIS user.
 *  GUIDs compare case-insensitively (the API serializes them lowercase). */
export function sessionGateState(summary: PosSessionSummaryDto | null, currentUserId?: string | null): SessionGateState {
  if (!summary) return 'no-session';
  if (currentUserId && summary.openedByUserId && summary.openedByUserId.toLowerCase() !== currentUserId.toLowerCase())
    return 'other-cashier';
  return 'ok';
}

/** The lock screen shown on billing surfaces until the cashier's session is open. */
export function SessionGateCard({ state, terminal, openedBy, onOpenSession, onDayEnd }: {
  state: SessionGateState;
  terminal: string;
  openedBy?: string | null;
  onOpenSession: () => void;
  /** When provided, the locked gate also offers Day End — so after Session End
   *  the cashier can either open a fresh session (cash entry) for the next shift
   *  or go straight to Day End without opening a billing session first. */
  onDayEnd?: () => void;
}) {
  return (
    <div
      className="card"
      style={{
        width: '100%',
        maxWidth: 560,
        padding: '20px 22px',
        border: '1px solid var(--gold-soft, #e6c78a)',
        background: 'var(--gold-soft, #fffbed)',
      }}
    >
      {state === 'no-session' ? (
        <>
          <div style={{ fontWeight: 600, fontSize: 14.5 }}>Billing is locked — no session open on {terminal}</div>
          <div className="muted" style={{ fontSize: 12.5, margin: '6px 0 14px', lineHeight: 1.6 }}>
            Every register must have a session open (with the drawer counted) before it can bill or close a bill. Open
            it once per shift — session end tallies your drawer automatically. If the shift is over and no more cash
            will be taken, close the business day instead.
          </div>
          <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap' }}>
            <button className="btn btn-primary" onClick={onOpenSession}>Open session on {terminal}</button>
            {onDayEnd && (
              <button className="btn" onClick={onDayEnd} style={{ border: '1px solid var(--gold-soft, #e6c78a)' }}>
                Day End
              </button>
            )}
          </div>
        </>
      ) : (
        <>
          <div style={{ fontWeight: 600, fontSize: 14.5 }}>Billing locked — session open under another cashier</div>
          <div className="muted" style={{ fontSize: 12.5, margin: '6px 0 0', lineHeight: 1.6 }}>
            The session on <b>{terminal}</b> is open under <b>{openedBy || 'another cashier'}</b>. Only that cashier may
            bill and close it — have them end the session (Session End) when their shift is over, then open your own.
          </div>
        </>
      )}
    </div>
  );
}