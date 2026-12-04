import { useState } from 'react';
import type { TerminalDto } from '../api/types';

interface Props {
  /** All order-level buttons stay usable only once a bill is open. */
  hasOrder?: boolean;
  orderOnHold?: boolean;
  /** Tagged customer on the open bill — opens the customer dialog. */
  customerName?: string;
  onCustomer?: () => void;
  /** Optional handlers; without one, the button shows the "coming soon" notice. */
  onSessionEnd?: () => void;
  onDayEnd?: () => void;
  onPayout?: () => void;
  onSalesReturn?: () => void;
  onBills?: () => void;
  onHold?: () => void;
  onRecall?: () => void;
  /** Which register this PC is — shown as a compact picker when supplied. */
  terminals?: TerminalDto[];
  terminalName?: string;
  onTerminalChange?: (name: string) => void;
  /** Disable the terminal picker mid-shift: the open session is bound to one
   *  register, so swapping it while a session is live would misattribute
   *  sales/tallies. End the session first, then pick another register.
   *  Also set by the callers when this device is registered (device lock) —
   *  see lockLabel for the reason shown. */
  terminalLocked?: boolean;
  /** Why the picker is locked; defaults to the session reason. */
  lockLabel?: string;
  /** `panel` (POS edition) is the vertical card with the "Actions" heading.
   *  `row` (canteen build) is a single horizontal bar that sits directly above
   *  the product search: terminal picker first, then the buttons, no heading —
   *  the lock reason rides in a tooltip instead of a label line. */
  variant?: 'panel' | 'row';
}

/**
 * Screen-level billing utilities that exist outside any single table: session
 * end, payout, sales return are global day-end duties; hold/recall/cancel act
 * on whichever bill is currently open. Only "Customer" entry stays with the
 * table's bill — see PosPage billing head.
 */
export function BillingActionsPanel({
  hasOrder = false,
  orderOnHold = false,
  customerName,
  onCustomer,
  onSessionEnd,
  onDayEnd,
  onPayout,
  onSalesReturn,
  onBills,
  onHold,
  onRecall,
  terminals,
  terminalName,
  onTerminalChange,
  terminalLocked = false,
  lockLabel,
  variant = 'panel',
}: Props) {
  const [notice, setNotice] = useState<string | null>(null);
  const soon = (label: string) => () => setNotice(`${label} is part of the backend build — coming soon.`);
  const row = variant === 'row';
  return (
    <div className={row ? 'actions-row' : 'actions-panel'}>
      {!row && <div className="sp-title">Actions</div>}
      {terminals && terminalName !== undefined && onTerminalChange && (
        row ? (
          <select
            className="input"
            style={{ width: 150 }}
            value={terminalName}
            disabled={terminalLocked}
            title={terminalLocked ? (lockLabel ?? 'Locked — session open') : 'Which register is this?'}
            aria-label="Terminal"
            onChange={(e) => onTerminalChange(e.target.value)}
          >
            {terminalName === '' && <option value="" disabled>Select terminal…</option>}
            {terminals.map((t) => (
              <option key={t.id} value={t.name}>{t.name}</option>
            ))}
          </select>
        ) : (
          <div className="util-row" style={{ borderTop: 'none', paddingTop: 0, alignItems: 'center' }}>
            <div>
              <div className="util-name" style={{ fontSize: 12 }}>Terminal</div>
              <div className="util-sub">{terminalLocked ? (lockLabel ?? 'Locked — session open') : 'Which register is this?'}</div>
            </div>
            <select
              className="input"
              style={{ width: 165 }}
              value={terminalName}
              disabled={terminalLocked}
              onChange={(e) => onTerminalChange(e.target.value)}
            >
              {terminalName === '' && <option value="" disabled>Select terminal…</option>}
              {terminals.map((t) => (
                <option key={t.id} value={t.name}>{t.name}</option>
              ))}
            </select>
          </div>
        )
      )}
      <button
        className="btn btn-ghost"
        disabled={!onCustomer}
        onClick={onCustomer}
        title={row ? 'Tag a customer onto the open bill' : undefined}
      >
        Customer{customerName ? <span className="chip-dot" /> : ''}
      </button>
      <button className="btn btn-ghost" onClick={onSessionEnd ?? soon('Session End')}>
        Session End
      </button>
      <button className="btn btn-ghost" onClick={onDayEnd ?? soon('Day End')}>
        Day End
      </button>
      <button className="btn btn-ghost" onClick={onPayout ?? soon('Payout Entry')}>
        Payout Entry
      </button>
      <button className="btn btn-ghost" onClick={onSalesReturn ?? soon('Sales Return')}>
        Sales Return
      </button>
      <button className="btn btn-ghost" onClick={onBills ?? soon('Bills')}>
        Bills
      </button>
      <button
        className="btn btn-ghost"
        disabled={!hasOrder}
        onClick={onHold}
        title={row ? 'Park the open bill and free the register' : undefined}
      >
        Hold Bill
      </button>
      <button className="btn btn-ghost" disabled={!hasOrder || !orderOnHold} onClick={onRecall}>
        Recall Hold Bill
      </button>
      {notice && (
        row
          ? <span className="muted" style={{ fontSize: 11 }}>{notice}</span>
          : <div className="muted" style={{ fontSize: 11, lineHeight: 1.45 }}>{notice}</div>
      )}
    </div>
  );
}
