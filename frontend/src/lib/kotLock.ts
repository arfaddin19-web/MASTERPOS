/** A line the kitchen has released (Ready) or already served. Once it's out of
 *  the pass the POS must not change its quantity or cancel it — the server
 *  enforces the same rule in `OrderService.IsKitchenReleased`. `Sent` (punched,
 *  not yet released) is deliberately NOT locked: reducing those still works via
 *  the deferred pending-cancel flow that prints in the next KOT's CANCELLED
 *  block. Shared by the desktop cart and the mobile order panel. */
export function isKitchenReleased(line: { kotStatus: string }) {
  return line.kotStatus === 'Ready' || line.kotStatus === 'Served';
}