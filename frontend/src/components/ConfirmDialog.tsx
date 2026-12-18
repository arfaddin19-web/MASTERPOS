import { useState, type ReactNode } from 'react';
import { Modal } from './Shared';

/**
 * In-app confirmation replacing the native `window.confirm` (QA UI-003):
 * branded, styled, dismissable with Esc/✕ — the same shape the Cancel Order
 * modal already uses. Use the `useConfirmDialog` hook; `ConfirmDialog` is the
 * presentational piece it renders.
 */
export function ConfirmDialog({
  message,
  confirmLabel = 'Delete',
  danger = true,
  onConfirm,
  onCancel,
}: {
  message: string;
  confirmLabel?: string;
  danger?: boolean;
  onConfirm: () => void;
  onCancel: () => void;
}) {
  return (
    <Modal title="Please confirm" onClose={onCancel} width={430}>
      <p style={{ margin: '4px 0 18px', fontSize: 14, lineHeight: 1.6, color: 'var(--text)' }}>{message}</p>
      <div style={{ display: 'flex', gap: 10, justifyContent: 'flex-end' }}>
        <button className="btn btn-ghost" onClick={onCancel}>Cancel</button>
        <button className={danger ? 'btn btn-danger' : 'btn btn-primary'} onClick={onConfirm}>
          {confirmLabel}
        </button>
      </div>
    </Modal>
  );
}

interface ConfirmState {
  msg: string;
  label?: string;
  run: () => void;
}

/** State + dialog in one: `const c = useConfirmDialog()`, then
 *  `c.ask('Delete "X"?', () => mutation.mutate(id))` in the handler and
 *  `{c.dialog}` anywhere in the JSX (it renders a portal-free Modal, so it
 *  can sit at the root of any component). */
export function useConfirmDialog() {
  const [state, setState] = useState<ConfirmState | null>(null);
  const dialog: ReactNode = state ? (
    <ConfirmDialog
      message={state.msg}
      confirmLabel={state.label}
      onCancel={() => setState(null)}
      onConfirm={() => {
        const run = state.run;
        setState(null);
        run();
      }}
    />
  ) : null;
  return {
    ask: (msg: string, run: () => void, label?: string) => setState({ msg, run, label }),
    dialog,
  };
}
