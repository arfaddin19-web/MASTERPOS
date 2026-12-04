import { useNavigate } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { AppShell } from '../components/AppShell';
import { listTables } from '../api/masters';
import { listOpenOrders } from '../api/sales';
import { getSalesSummary } from '../api/reports';
import { minsAgo, todayIso } from '../lib/format';
import type { DiningTableDto, OrderDto } from '../api/types';

function formatRs(n: number) {
  return `Rs. ${n.toLocaleString('en-IN', { maximumFractionDigits: 0 })}`;
}

/** The floor console: a live snapshot of the dining room — table status,
 *  open tickets by channel, and today's service pulse. Orders are tapped
 *  open straight into the POS so the floor team never leaves service. */
export function KitchenPage() {
  const navigate = useNavigate();
  const today = todayIso();

  const tablesQuery = useQuery({ queryKey: ['tables'], queryFn: () => listTables() });
  const ordersQuery = useQuery({ queryKey: ['open-orders'], queryFn: listOpenOrders });
  const salesQuery = useQuery({ queryKey: ['sales-summary', today], queryFn: () => getSalesSummary(today, today) });

  const tables: DiningTableDto[] = tablesQuery.data ?? [];
  const orders: OrderDto[] = ordersQuery.data ?? [];

  const occupied = tables.filter((t) => t.status !== 'Vacant');
  const dineIn = orders.filter((o) => o.orderType === 'DineIn');
  const elsewhere = orders.filter((o) => o.orderType !== 'DineIn');
  const openTotal = orders.reduce((s, o) => s + o.amountRemaining, 0);

  function openTable(order?: OrderDto, tableId?: string) {
    navigate('/pos', { state: { tableId, orderId: order?.id } });
  }

  return (
    <AppShell
      title="Kitchen & Floor"
      subtitle="Live table and order status"
      topbarExtra={<div className="chip">{new Date().toLocaleDateString('en-GB', { day: '2-digit', month: 'short' })}</div>}
    >
      <div className="kpi-strip">
        <div className="card">
          <div className="kpi-label">Open Orders</div>
          <div className="kpi-num tabular">{ordersQuery.isLoading ? <span className="spinner" /> : orders.length}</div>
        </div>
        <div className="card">
          <div className="kpi-label">Occupied Tables</div>
          <div className="kpi-num tabular">{tablesQuery.isLoading ? <span className="spinner" /> : `${occupied.length}/${tables.length}`}</div>
        </div>
        <div className="card">
          <div className="kpi-label">Outstanding</div>
          <div className="kpi-num tabular">{ordersQuery.isLoading ? <span className="spinner" /> : formatRs(openTotal)}</div>
        </div>
        <div className="card">
          <div className="kpi-label">Sales Today</div>
          <div className="kpi-num tabular">{salesQuery.isLoading ? <span className="spinner" /> : formatRs(salesQuery.data?.grandTotal ?? 0)}</div>
        </div>
      </div>

      <div className="card">
        <div className="card-head">
          <div className="card-title">Dining Floor</div>
          <div className="service-legend">
            <div className="legend-item"><span className="legend-swatch" style={{ background: 'var(--success)' }} />Vacant</div>
            <div className="legend-item"><span className="legend-swatch" style={{ background: 'var(--gold)' }} />Seated</div>
            <div className="legend-item"><span className="legend-swatch" style={{ background: 'var(--danger)' }} />Due</div>
          </div>
        </div>
        {tablesQuery.isLoading ? (
          <div className="empty-state"><span className="spinner" /></div>
        ) : tables.length === 0 ? (
          <div className="empty-state">No tables set up yet — add them under Menu &amp; Masters.</div>
        ) : (
          <div className="table-grid">
            {tables.map((t) => {
              const seatStatus = t.status;
              const kind = seatStatus === 'Vacant' ? 'free' : seatStatus === 'PartiallyPaid' ? 'unpaid' : 'occupied';
              const order = orders.find((o) => o.tableId === t.id);
              return (
                <button key={t.id} className={`table-card ${kind}`} onClick={() => openTable(order, t.id)}>
                  <span className={`tbl-status ${kind === 'free' ? 'free' : kind === 'unpaid' ? 'unpaid' : 'occupied'}`} />
                  <div className="table-name">
                    {t.tableNumber}
                    <span className="table-svc">{t.seats} seats</span>
                  </div>
                  <div className="table-meta">
                    {seatStatus === 'Vacant' ? 'Free' : order ? `${order.lines.length} items · ${minsAgo(order.openedAtUtc)}` : seatStatus}
                  </div>
                  {order && <div className="table-total">{formatRs(order.amountRemaining)}</div>}
                </button>
              );
            })}
          </div>
        )}
      </div>

      <div className="clickable-card-row" style={{ display: 'grid', gridTemplateColumns: '1.4fr 1fr', gap: 18, alignItems: 'start' }}>
        <div className="card" style={{ overflow: 'visible' }}>
          <div className="card-head">
            <div className="card-title">Open Tickets</div>
            <button className="btn btn-primary" onClick={() => navigate('/pos')}>+ New Order</button>
          </div>
          {orders.length === 0 ? (
            <div className="empty-state">No open orders right now.</div>
          ) : (
            <div className="ticket-list">
              {orders.map((o) => (
                <div key={o.id} className="ticket" onClick={() => openTable(o)}>
                  <div className="ticket-head">
                    <span className="ticket-table">#{o.orderNumber} · {o.tableNumber ?? o.orderType}</span>
                    <span className="ticket-ago">{minsAgo(o.openedAtUtc)}</span>
                  </div>
                  <div className="ticket-body">
                    {o.lines.slice(0, 5).map((l) => (
                      <div className="ticket-item" key={l.id}>
                        <span><span className="q">{l.quantity}×</span> {l.productName}</span>
                      </div>
                    ))}
                    {o.lines.length > 5 && <span className="muted">+{o.lines.length - 5} more</span>}
                  </div>
                  <div className="ticket-foot">
                    <span className="muted">{o.orderType} · {o.status}</span>
                    <span className="total">{formatRs(o.amountRemaining)}</span>
                  </div>
                </div>
              ))}
            </div>
          )}
        </div>

        <div className="stack">
          <div className="card">
            <div className="card-title" style={{ marginBottom: 10 }}>Dine-in</div>
            {dineIn.length === 0 ? (
              <div className="empty-state" style={{ padding: '22px 12px' }}>No seated tables.</div>
            ) : (
              dineIn.map((o) => (
                <div className="alert-row" key={o.id}>
                  <span>{o.tableNumber ?? 'Floor'} · {o.guestCount ?? '—'} guests</span>
                  <span className="tabular">{formatRs(o.grandTotalAmount)}</span>
                </div>
              ))
            )}
          </div>
          <div className="card">
            <div className="card-title" style={{ marginBottom: 10 }}>Takeaway / Delivery</div>
            {elsewhere.length === 0 ? (
              <div className="empty-state" style={{ padding: '22px 12px' }}>Nothing waiting.</div>
            ) : (
              elsewhere.map((o) => (
                <div className="alert-row" key={o.id}>
                  <span>{o.orderType} · {o.customerName ?? o.orderNumber}</span>
                  <span className="tabular">{formatRs(o.grandTotalAmount)}</span>
                </div>
              ))
            )}
          </div>
        </div>
      </div>
    </AppShell>
  );
}
