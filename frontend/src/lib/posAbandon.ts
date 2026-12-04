// POS "left without saving" hook. The POS screen (PosPage) registers its
// leave-handler here every render; a persistent route-exit watcher in App.tsx
// fires it the moment navigation leaves any /pos* route. The handler lives in
// this module (not inside the page component) so it keeps working even after
// PosPage has unmounted — e.g. Order → Billing picker → Dashboard still
// discards an abandoned, un-punched draft order.
type PosLeaveHandler = () => void;

let handler: PosLeaveHandler | null = null;

export const posAbandon = {
  /** Always pass the freshest closure so unmount-time calls see current state. */
  set(leave: PosLeaveHandler | null) {
    handler = leave;
  },
  /** Invoked when the user navigates away from the POS section entirely. */
  fire() {
    try {
      handler?.();
    } catch {
      // leave-without-saving is best-effort; never crash the navigation.
    }
  },
};