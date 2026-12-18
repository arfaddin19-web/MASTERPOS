import { useEffect, useMemo, useState } from 'react';
import type { ReactNode } from 'react';
import { useQuery } from '@tanstack/react-query';
import { listTables } from '../../api/masters';
import { cancelOrder, listOpenOrders } from '../../api/sales';
import { apiErrorMessage } from '../../api/client';
import { useAuth } from '../../auth/AuthContext';
import { minsAgo } from '../../lib/format';
import type { OrderDto } from '../../api/types';

// Shared floor overview: every table as a card colour-coded by its live
// status (vacant = green, occupied = red, partially paid = yellow), with a
// floor-wise filter. Clicking a card calls `onPick(tableId)`. Used by both
// the Order page (→ product picking) and the Billing page (→ payment).
// Held orders do NOT occupy their table — holding frees the table for new
// guests — so they surface in a "Held Bills" strip instead, recalled via
// the optional `onRecall(orderId)` callback.
export function FloorGrid({ onPick, onRecall, actions, onOpenTakeaway }: { onPick: (tableId: string) => void; onRecall?: (orderId: string) => void; actions?: ReactNode; onOpenTakeaway?: (orderId: string) => void }) {
  const [floor, setFloor] = useState<string>('All');
  // Re-render on an interval so occupied-elapsed labels tick while the page is open.
  const [, setTick] = useState(0);
  useEffect(() => {
    const id = window.setInterval(() => setTick((n) => n + 1), 30000);
    return () => window.clearInterval(id);
  }, []);
  // staleTime: 0 so every arrival at the floor refetches — a cancelled or
  // billed order can never keep showing its old elapsed time on a table card.
  const tablesQuery = useQuery({ queryKey: ['tables'], queryFn: () => listTables(), staleTime: 0 });
  const ordersQuery = useQuery({ queryKey: ['open-orders'], queryFn: listOpenOrders, staleTime: 0 });

  const { billing } = useAuth();
  const canRelease = !billing || billing.allowCancelSale !== false;
  const [releasingId, setReleasingId] = useState<string | null>(null);

  // One-tap release for bill-only ghosts: a table whose open order has no
  // items left (nothing to settle or return) is cancelled and freed straight
  // from the floor grid, instead of trapping the table until a cashier
  // opens the bill and cancels it in the POS. Only ever offered when the
  // order really is empty -- a legitimate bill is never touched.
  async function releaseEmpty(order: OrderDto, tableNumber: string) {
    if (!window.confirm(`Release ${tableNumber}? Its empty bill #${order.orderNumber} has no items and will be cancelled, freeing the table.`)) return;
    setReleasingId(order.id);
    try {
      await cancelOrder(order.id, 'Discarded empty bill from floor');
      void tablesQuery.refetch();
      void ordersQuery.refetch();
    } catch (err) {
      window.alert(apiErrorMessage(err));
    } finally {
      setReleasingId(null);
    }
  }

  const tables = tablesQuery.data ?? [];
  const openOrders = (ordersQuery.data ?? []).filter((o) => o.status === 'Open' || o.status === 'OnHold' || o.status === 'PartiallyPaid');
  // A held bill never occupies its table — the table was freed on hold. It is
  // recalled from the Held Bills strip below instead of the table card.
  const heldOrders = openOrders.filter((o) => o.status === 'OnHold');
  const takeawayOrders = openOrders.filter((o) => o.orderType !== 'DineIn');

  const floors = useMemo(() => {
    const set = new Set<string>();
    tables.forEach((t) => {
      if (t.floorLabel) set.add(t.floorLabel);
    });
    return ['All', ...Array.from(set).sort()];
  }, [tables]);

  const visible = floor === 'All' ? tables : tables.filter((t) => (t.floorLabel ?? '') === floor);

  function orderFor(tableId: string) {
    return openOrders.find((o) => o.tableId === tableId && o.status !== 'OnHold');
  }

  const counts: Record<string, number> = useMemo(() => {
    const result: Record<string, number> = { All: tables.length };
    tables.forEach((t) => {
      const key = t.floorLabel ?? 'Unassigned';
      result[key] = (result[key] ?? 0) + 1;
    });
    return result;
  }, [tables]);

  return (
    <div className={`card floor-card${actions ? ' with-actions' : ''}`}>
        <div className="service-head floor-head">
          <div>
            <div className="card-title">Floor Overview</div>
            <div className="page-sub">Tap a table to open it</div>
          </div>
          <button
            type="button"
            className="service-refresh"
            title="Refresh tables (refetches just the floor, not the whole page)"
            onClick={() => {
              void tablesQuery.refetch();
              void ordersQuery.refetch();
            }}
            style={{
              width: 28,
              height: 28,
              borderRadius: 9,
              border: '1px solid var(--border-soft)',
              background: 'var(--surface-2)',
              color: 'var(--text-2)',
              fontSize: 14,
              fontWeight: 700,
              cursor: 'pointer',
              display: 'inline-flex',
              alignItems: 'center',
              justifyContent: 'center',
            }}
          >
            ⟳
          </button>
          <div className="service-head-right">
            <div className="service-legend">
              <div className="legend-item"><span className="legend-swatch vacant" /> Vacant</div>
              <div className="legend-item"><span className="legend-swatch occupied" /> Occupied</div>
              <div className="legend-item"><span className="legend-swatch partially" /> Partially paid</div>
              <div className="legend-item"><span className="legend-swatch takeaway" /> Takeaway</div>
            </div>
            {actions && <div className="service-head-actions">{actions}</div>}
          </div>
        </div>

      <div className="floor-tabs">
        {floors.map((f) => (
          <button
            key={f}
            className={`floor-tab${floor === f ? ' on' : ''}`}
            onClick={() => setFloor(f)}
          >
            {f} <span className="floor-count">{counts[f] ?? 0}</span>
          </button>
        ))}
      </div>

      {tablesQuery.isLoading ? (
        <div className="empty-state"><span className="spinner" /></div>
      ) : visible.length === 0 ? (
        <div className="empty-state"><span className="muted">No tables on this floor.</span></div>
      ) : (
        <div className="table-grid" style={{ marginTop: 16 }}>
          {takeawayOrders.map((o) => {
            const cls = o.status === 'PartiallyPaid' ? 'partially' : o.status === 'OnHold' ? 'vacant' : 'occupied';
            return (
              <div key={o.id} className={`table-card is-takeaway ${o.status === 'PartiallyPaid' ? 'partially' : o.status === 'OnHold' ? 'vacant' : 'occupied'}`} onClick={() => onOpenTakeaway?.(o.id)}>
                <div className="table-name">Takeaway{o.customerName ? ` · ${o.customerName}` : ''}</div>
                <span className={`tbl-status ${cls}`} />
                <div className="table-meta">#{o.orderNumber}</div>
                <div className="table-meta">{o.status === 'PartiallyPaid' ? 'Partial' : o.status === 'OnHold' ? 'Hold' : 'Open'} · {minsAgo(o.openedAtUtc)}</div>
                <div className="table-total">Rs. {o.subTotalAmount.toLocaleString('en-IN', { minimumFractionDigits: 0, maximumFractionDigits: 2 })}</div>
              </div>
            );
          })}
          {visible.map((t) => {
            const order = orderFor(t.id);
            const cls = !order
              ? t.status === 'PartiallyPaid'
                ? 'partially'
                : t.status === 'Occupied'
                  ? 'occupied'
                  : 'vacant'
              : order.status === 'PartiallyPaid'
                ? 'partially'
                : 'occupied';
            const total = order?.subTotalAmount ?? 0;
            return (
              <div key={t.id} className={`table-card ${cls}`} onClick={() => onPick(t.id)}>
                <div className="table-name">{t.tableNumber}</div>
                <span className={`tbl-status ${cls}`} />
                {order ? (
                  <>
                    <div className="table-meta">#{order.orderNumber}</div>
                    <div className="table-meta">{order.status === 'PartiallyPaid' ? 'Partial' : order.status === 'OnHold' ? 'Hold' : 'Open'} · {minsAgo(order.openedAtUtc)}</div>
                    {canRelease && order.lines.length === 0 && (
                      <button
                        type="button"
                        className="table-release"
                        disabled={releasingId === order.id}
                        title="Empty bill - cancel it and free this table"
                        onClick={(e) => {
                          e.stopPropagation();
                          void releaseEmpty(order, t.tableNumber);
                        }}
                      >
                        {releasingId === order.id ? '...' : 'Release'}
                      </button>
                    )}
                    <div className="table-total">Rs. {total.toLocaleString('en-IN', { minimumFractionDigits: 0, maximumFractionDigits: 2 })}</div>
                  </>
                ) : (
                  <div className="table-meta">{t.floorLabel ?? ''}</div>
                )}
              </div>
            );
          })}
        </div>
      )}

      {onRecall && heldOrders.length > 0 && (
        <div style={{ marginTop: 18, borderTop: '1px solid var(--border-soft)', paddingTop: 14 }}>
          <div className="card-head" style={{ marginBottom: 10 }}>
            <div className="card-title">Held Bills</div>
            <div className="muted">free table · tap to recall &amp; take payment</div>
          </div>
          <div className="ticket-list">
            {heldOrders.map((o) => (
              <div key={o.id} className="ticket" style={{ cursor: 'pointer' }} onClick={() => onRecall(o.id)}>
                <div className="ticket-head">
                  <span className="ticket-table">#{o.orderNumber}{o.tableNumber ? ` · Table ${o.tableNumber}` : ''}</span>
                  <span className="ticket-ago">{minsAgo(o.openedAtUtc)}</span>
                </div>
                <div className="ticket-body">
                  {o.lines.slice(0, 3).map((l) => (
                    <div className="ticket-item" key={l.id}>
                      <span><span className="q">{l.quantity}×</span> {l.productName}</span>
                    </div>
                  ))}
                  {o.lines.length > 3 && <span className="muted">+{o.lines.length - 3} more</span>}
                </div>
                <div className="ticket-foot">
                  <span className="muted" style={{ color: 'var(--gold-bright-text)' }}>Held</span>
                  <span className="total">Rs. {o.subTotalAmount.toLocaleString('en-IN', { minimumFractionDigits: 0, maximumFractionDigits: 2 })}</span>
                </div>
              </div>
            ))}
          </div>
        </div>
      )}
    </div>
  );
}
