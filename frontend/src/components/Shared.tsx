import { useCallback, useRef, useState, type ReactNode } from 'react';
import { apiErrorMessage } from '../api/client';

/** The gold/red tab strip used throughout Masters/Inventory/Transactions/
 * Reports/Workforce/Settings — one shape (mtabs/wtabs/ttabs/wftabs/stabs in
 * the mockups), one component. */
export function Tabs<T extends string>({ tabs, active, onChange }: { tabs: T[]; active: T; onChange: (t: T) => void }) {
  return (
    <div className="tabstrip">
      {tabs.map((t) => (
        <button key={t} className={`tabstrip-btn${t === active ? ' on' : ''}`} onClick={() => onChange(t)}>
          {t}
        </button>
      ))}
    </div>
  );
}

export function Switch({ on, onToggle, disabled, title }: { on: boolean; onToggle: () => void; disabled?: boolean; title?: string }) {
  return <button type="button" className={`switch${on ? '' : ' off'}`} onClick={onToggle} disabled={disabled} aria-pressed={on} title={title} />;
}

/** The one header used by every Transactions sub-page (Purchase, Return,
 *  Transfer, Adjustment, Settlement, Opening Stock): title on the left,
 *  Print/New/View actions on the right, always in the same place. */
export function PageActionBar({ title, children }: { title: string; children?: ReactNode }) {
  return (
    <div className="page-action-bar">
      <span className="page-action-title">{title}</span>
      {children}
    </div>
  );
}

export function Modal({ title, onClose, children, width }: { title: string; onClose: () => void; children: ReactNode; width?: number }) {
  return (
    <div className="modal-backdrop" onClick={onClose}>
      <div className="modal" style={width ? { width } : undefined} onClick={(e) => e.stopPropagation()}>
        <div className="modal-title">{title}</div>
        {children}
      </div>
    </div>
  );
}

export type BannerState = { kind: 'error' | 'success'; text: string } | null;

/** Every new module page needs the same "show an error/success strip, let
 * mutations report into it" plumbing the POS page established — this is
 * that plumbing factored out so six pages don't reimplement it six times. */
export function useBanner() {
  const [banner, setBanner] = useState<BannerState>(null);
  const timer = useRef<number | undefined>(undefined);
  // Success feedback self-dismisses after 3s (11/24/2026) — a save
  // confirmation should flash and clear. ERRORS never auto-dismiss: the QA
  // report (12/18) showed a backup failure and a money-path stock-out
  // vanishing in 3-6 seconds, which reads as "the UI showed nothing".
  // A failure must stay on screen until the operator dismisses it (✕).
  const show = useCallback((next: NonNullable<BannerState>) => {
    clearTimeout(timer.current);
    setBanner(next);
    if (next.kind === 'success') {
      timer.current = window.setTimeout(() => setBanner(null), 3000);
    }
  }, []);
  const fail = useCallback((err: unknown) => show({ kind: 'error', text: apiErrorMessage(err) }), [show]);
  const succeed = useCallback((text: string) => show({ kind: 'success', text }), [show]);
  const clear = useCallback(() => {
    clearTimeout(timer.current);
    setBanner(null);
  }, []);
  return { banner, fail, succeed, clear };
}

/** Floating feedback toast: FIXED over the page (never pushes content
 *  down), compact one-liner, auto-dismissing via useBanner. It can render
 *  anywhere in a page tree — position is viewport-relative, so every
 *  existing call site keeps working untouched. */
export function Banner({ banner, onClear }: { banner: BannerState; onClear: () => void }) {
  if (!banner) return null;
  const isError = banner.kind === 'error';
  const tone = isError ? 'var(--danger)' : 'var(--success)';
  return (
    <div
      role="status"
      aria-live="polite"
      style={{
        position: 'fixed',
        top: 12,
        left: '50%',
        transform: 'translateX(-50%)',
        width: 'min(640px, calc(100vw - 24px))',
        zIndex: 2000,
        padding: '7px 14px',
        borderRadius: 10,
        border: `1px solid ${tone}`,
        background: 'var(--surface)',
        color: tone,
        boxShadow: '0 6px 20px rgba(0, 0, 0, 0.18)',
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'space-between',
        gap: 12,
        fontSize: 13,
        lineHeight: 1.35,
      }}
    >
      <span style={{ minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis' }}>{banner.text}</span>
      <button
        aria-label="Dismiss"
        style={{ border: 'none', background: 'none', color: 'inherit', cursor: 'pointer', flex: 'none', fontSize: 14, lineHeight: 1 }}
        onClick={onClear}
      >
        ✕
      </button>
    </div>
  );
}

/** Small inline balance hint shown next to a party/account select. */
export function BalanceHint({ balance }: { balance?: { balanceType: 'Dr' | 'Cr'; amount: number } | null }) {
  if (!balance) return null;
  if (Math.round(balance.amount * 100) === 0) return <span className="balance-hint">Bal: 0.00</span>;
  const dr = balance.balanceType === 'Dr';
  return (
    <span className={`balance-hint${dr ? ' dr' : ' cr'}`}>
      Bal: {dr ? 'Dr' : 'Cr'} {balance.amount.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}
    </span>
  );
}
