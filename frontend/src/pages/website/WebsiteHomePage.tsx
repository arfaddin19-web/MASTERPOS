import { useState, type CSSProperties } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  createDeliveryZone,
  deleteDeliveryZone,
  listDeliveryZones,
  listWebOrders,
  refundWebOrder,
  updateDeliveryZone,
  updateWebOrderFulfilment,
} from '../../api/website';
import { listPaymentModes } from '../../api/utility';
import type { DeliveryZoneDto, WebOrderAdminDto } from '../../api/types';
import { formatRs } from '../../lib/format';

// The website's own admin panel — deliberately NOT a Settings tab: the client
// runs their online shop from here (orders as they arrive, and the delivery
// pricing the checkout charges), separate from the counter's configuration.

type Tab = 'orders' | 'areas' | 'payments';

const TABS: { key: Tab; label: string }[] = [
  { key: 'orders', label: 'Orders' },
  { key: 'areas', label: 'Delivery areas' },
  { key: 'payments', label: 'Payment options' },
];

// The board's columns - the fulfilment ladder, in the order the kitchen
// works it. Cancelled lives behind its own toggle, not in the flow.
const BOARD_COLUMNS: { key: WebOrderAdminDto['fulfilmentStatus']; label: string }[] = [
  { key: 'Received', label: 'Received' },
  { key: 'Preparing', label: 'Preparing' },
  { key: 'OutForDelivery', label: 'Out for delivery' },
  { key: 'Delivered', label: 'Delivered' },
];

const STATUS_COLOURS: Record<WebOrderAdminDto['fulfilmentStatus'], string> = {
  // Bright enough to read as a column rule on the SPA's dark surface.
  Received: '#d9a441',
  Preparing: '#58a6ff',
  OutForDelivery: '#bc8cff',
  Delivered: '#3fb950',
  Cancelled: '#f85149',
};

function pill(text: string, colour: string): CSSProperties {
  return {
    display: 'inline-block',
    padding: '2px 9px',
    borderRadius: 999,
    fontSize: 11,
    fontWeight: 700,
    letterSpacing: '.04em',
    textTransform: 'uppercase',
    color: '#fff',
    background: colour,
  };
}

/** Payment state colours come from the theme, not hexes, so the board keeps
 *  the SPA's own palette (dark surface, semantic tokens). */
function paymentColour(status: WebOrderAdminDto['paymentStatus']): string {
  if (status === 'Paid') return 'var(--success)';
  if (status === 'Failed') return 'var(--danger)';
  if (status === 'Refunded') return 'var(--text-faint)';
  return 'var(--warning)';
}

const blankZone = { name: '', area: '', fee: '', minOrder: '', isActive: true, sortOrder: 0 };

export function WebsiteHomePage() {
  const [tab, setTab] = useState<Tab>('orders');

  return (
    <div>
      <div className="page-actions" style={{ display: 'flex', gap: 8, marginBottom: 18 }}>
        {TABS.map((t) => (
          <button
            key={t.key}
            className={tab === t.key ? 'btn btn-primary' : 'btn'}
            onClick={() => setTab(t.key)}
          >
            {t.label}
          </button>
        ))}
      </div>

      {tab === 'orders' && <OrdersPanel />}
      {tab === 'areas' && <AreasPanel />}
      {tab === 'payments' && <PaymentsPanel />}
    </div>
  );
}

// ----------------------------------------------------------------- orders

/** One order as a board card: money and who it is for up top, notes under it,
 *  and the actions that move it - the step back, the step forward (a mis-tap
 *  must be fixable without leaving the board), cancel, refund, customer view. */
function OrderCard(props: {
  order: WebOrderAdminDto;
  busy: boolean;
  onMove: (status: string) => void;
  onCancel: () => void;
  onRefund: () => void;
}) {
  const { order, busy, onMove, onCancel, onRefund } = props;
  const index = BOARD_COLUMNS.findIndex((c) => c.key === order.fulfilmentStatus);
  const cancelled = order.fulfilmentStatus === 'Cancelled';
  const previous = index > 0 ? BOARD_COLUMNS[index - 1] : null;
  const next = index >= 0 && index < BOARD_COLUMNS.length - 1 ? BOARD_COLUMNS[index + 1] : null;

  return (
    <article className="card board-card">
      <div className="board-card__head">
        <strong>{order.orderNumber}</strong>
        <span className="board-card__total">{formatRs(order.grandTotal)}</span>
      </div>

      <div className="board-card__meta">
        <span>
          <b>{order.customerName}</b> &middot; {order.phone}
        </span>
        <span>{order.deliveryAddress ? `Deliver: ${order.deliveryAddress}` : 'Pickup'}</span>
        {order.deliveryFee > 0 && <span>Delivery {formatRs(order.deliveryFee)}</span>}
        <span>{new Date(order.placedAtUtc).toLocaleString()}</span>
        <span style={pill(order.paymentStatus, paymentColour(order.paymentStatus))}>
          {order.paymentStatus} &middot; {order.paymentMethod}
        </span>
      </div>

      {(order.customerNote || order.fulfilmentNote || order.lastPaymentDetail) && (
        <div className="board-card__notes">
          {order.customerNote && <div>Note: {order.customerNote}</div>}
          {order.fulfilmentNote && <div>Staff: {order.fulfilmentNote}</div>}
          {order.lastPaymentDetail && <div>Provider: {order.lastPaymentDetail}</div>}
        </div>
      )}

      {!cancelled && (
        <div className="board-card__actions">
          {previous && (
            <button className="btn" disabled={busy} onClick={() => onMove(previous.key)}>
              &larr; {previous.label}
            </button>
          )}
          {next && (
            <button className="btn btn-primary" disabled={busy} onClick={() => onMove(next.key)}>
              {next.label} &rarr;
            </button>
          )}
          <button className="btn" disabled={busy} onClick={onCancel} style={{ color: 'var(--danger)' }}>
            Cancel
          </button>
          {order.paymentStatus === 'Paid' && (
            <button className="btn" disabled={busy} onClick={onRefund} style={{ color: 'var(--danger)' }}>
              Refund
            </button>
          )}
          <a
            className="btn"
            href={`/site/track.html?code=${encodeURIComponent(order.trackingCode)}`}
            target="_blank"
            rel="noreferrer"
          >
            Customer view
          </a>
        </div>
      )}
    </article>
  );
}

function OrdersPanel() {
  const queryClient = useQueryClient();
  const orders = useQuery({ queryKey: ['web-orders'], queryFn: listWebOrders, refetchInterval: 15000 });
  const [showCancelled, setShowCancelled] = useState(false);

  const move = useMutation({
    mutationFn: ({ id, status, note }: { id: string; status: string; note?: string }) =>
      updateWebOrderFulfilment(id, status, note),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['web-orders'] }),
    onError: (error: Error) => window.alert(error.message),
  });

  const refund = useMutation({
    mutationFn: refundWebOrder,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['web-orders'] }),
    onError: (error: Error) => window.alert(error.message),
  });

  function cancel(order: WebOrderAdminDto) {
    // Cancelling also cancels the POS bill, so ask why — it lands on the bill
    // as its cancel reason.
    const note = window.prompt('Cancel this order? Reason (optional):', 'Customer cancelled');
    if (note === null) return;
    move.mutate({ id: order.id, status: 'Cancelled', note: note || undefined });
  }

  if (orders.isLoading) return <p>Loading website orders…</p>;
  if (orders.isError) return <p>Could not load website orders.</p>;

  const all = orders.data ?? [];
  const cancelled = all.filter((o) => o.fulfilmentStatus === 'Cancelled');

  return (
    <div>
      <p style={{ color: '#5b6b5f', marginTop: 0 }}>
        Orders placed on the website, newest first inside each column. Refreshes every 15 seconds.
        Cancelling here cancels the bill in the POS too.
      </p>

      <div style={{ display: 'flex', gap: 8, marginBottom: 14 }}>
        <button className="btn btn-primary" onClick={() => setShowCancelled(false)}>
          Board ({all.length - cancelled.length})
        </button>
        <button
          className={showCancelled ? 'btn btn-primary' : 'btn'}
          onClick={() => setShowCancelled(!showCancelled)}
        >
          Cancelled ({cancelled.length})
        </button>
      </div>

      {!showCancelled && (
        <div className="board">
          {BOARD_COLUMNS.map((column) => {
            const items = all.filter((o) => o.fulfilmentStatus === column.key);
            return (
              <section className="board-col" key={column.key}>
                <header
                  className="board-col__head"
                  style={{ borderColor: STATUS_COLOURS[column.key] }}
                >
                  <span>{column.label}</span>
                  <b>{items.length}</b>
                </header>
                {items.length === 0 && <p className="board-col__empty">Nothing here.</p>}
                {items.map((order) => (
                  <OrderCard
                    key={order.id}
                    order={order}
                    busy={move.isPending || refund.isPending}
                    onMove={(status) => move.mutate({ id: order.id, status })}
                    onCancel={() => cancel(order)}
                    onRefund={() => {
                      if (
                        window.confirm(
                          `Refund ${order.orderNumber} (${order.grandTotal})? ` +
                            'This takes the payment back off the POS bill.',
                        )
                      ) {
                        refund.mutate(order.id);
                      }
                    }}
                  />
                ))}
              </section>
            );
          })}
        </div>
      )}

      {showCancelled && (
        <div>
          {cancelled.length === 0 && <div className="card">No cancelled orders.</div>}
          {cancelled.map((order) => (
            <OrderCard
              key={order.id}
              order={order}
              busy={move.isPending || refund.isPending}
              onMove={() => undefined}
              onCancel={() => undefined}
              onRefund={() => undefined}
            />
          ))}
        </div>
      )}
    </div>
  );
}

// ------------------------------------------------------------ delivery areas

function AreasPanel() {
  const queryClient = useQueryClient();
  const zones = useQuery({ queryKey: ['delivery-zones'], queryFn: listDeliveryZones });
  const [form, setForm] = useState(blankZone);
  const [editingId, setEditingId] = useState<string | null>(null);

  const save = useMutation({
    mutationFn: () => {
      const input = {
        name: form.name.trim(),
        area: form.area.trim() || null,
        fee: Number(form.fee) || 0,
        minOrder: form.minOrder ? Number(form.minOrder) : null,
        isActive: form.isActive,
        sortOrder: Number(form.sortOrder) || 0,
      };
      return editingId
        ? updateDeliveryZone(editingId, input)
        : createDeliveryZone(input);
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['delivery-zones'] });
      setForm(blankZone);
      setEditingId(null);
    },
    onError: (error: Error) => window.alert(error.message),
  });

  const remove = useMutation({
    mutationFn: deleteDeliveryZone,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['delivery-zones'] }),
    onError: (error: Error) => window.alert(error.message),
  });

  function edit(zone: DeliveryZoneDto) {
    setEditingId(zone.id);
    setForm({
      name: zone.name,
      area: zone.area ?? '',
      fee: String(zone.fee),
      minOrder: zone.minOrder == null ? '' : String(zone.minOrder),
      isActive: true,
      sortOrder: zone.sortOrder,
    });
    window.scrollTo({ top: 0, behavior: 'smooth' });
  }

  const valid = form.name.trim().length > 0 && Number(form.fee) >= 0;

  return (
    <div>
      <p style={{ color: '#5b6b5f', marginTop: 0 }}>
        These are the areas the website's checkout offers. The charge the customer sees —
        and the one added to the bill — is exactly what is set here.
      </p>

      <div className="card" style={{ padding: 16, marginBottom: 18 }}>
        <h3 style={{ marginTop: 0 }}>{editingId ? 'Edit delivery area' : 'Add a delivery area'}</h3>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 12 }}>
          <div className="field" style={{ minWidth: 180, flex: 1 }}>
            <label>Area name *</label>
            <input
              className="input"
              value={form.name}
              placeholder="Lakeside"
              onChange={(e) => setForm({ ...form, name: e.target.value })}
            />
          </div>
          <div className="field" style={{ minWidth: 180, flex: 1 }}>
            <label>Areas covered</label>
            <input
              className="input"
              value={form.area}
              placeholder="Lakeside, Damside, Street 1–9"
              onChange={(e) => setForm({ ...form, area: e.target.value })}
            />
          </div>
          <div className="field" style={{ width: 130 }}>
            <label>Charge (Rs) *</label>
            <input
              className="input"
              type="number"
              min={0}
              value={form.fee}
              onChange={(e) => setForm({ ...form, fee: e.target.value })}
            />
          </div>
          <div className="field" style={{ width: 150 }}>
            <label>Min order (Rs)</label>
            <input
              className="input"
              type="number"
              min={0}
              value={form.minOrder}
              placeholder="none"
              onChange={(e) => setForm({ ...form, minOrder: e.target.value })}
            />
          </div>
          <div className="field" style={{ width: 110 }}>
            <label>Sort</label>
            <input
              className="input"
              type="number"
              value={form.sortOrder}
              onChange={(e) => setForm({ ...form, sortOrder: Number(e.target.value) })}
            />
          </div>
        </div>
        <div style={{ display: 'flex', gap: 8, marginTop: 4 }}>
          <button className="btn btn-primary" disabled={!valid || save.isPending} onClick={() => save.mutate()}>
            {save.isPending ? 'Saving…' : editingId ? 'Save changes' : 'Add area'}
          </button>
          {editingId && (
            <button
              className="btn"
              onClick={() => {
                setEditingId(null);
                setForm(blankZone);
              }}
            >
              Cancel
            </button>
          )}
        </div>
      </div>

      {zones.isLoading && <p>Loading delivery areas…</p>}
      {(zones.data ?? []).length === 0 && !zones.isLoading && (
        <div className="card">No areas yet — the checkout will offer pickup only.</div>
      )}

      {(zones.data ?? []).map((zone) => (
        <div
          className="card"
          key={zone.id}
          style={{ display: 'flex', gap: 14, alignItems: 'center', padding: 14, marginBottom: 10 }}
        >
          <div style={{ flex: 1 }}>
            <strong>{zone.name}</strong>
            {zone.area && <div style={{ fontSize: 13, color: '#5b6b5f' }}>{zone.area}</div>}
          </div>
          <div style={{ fontWeight: 700 }}>{formatRs(zone.fee)}</div>
          <div style={{ fontSize: 13, color: '#5b6b5f', minWidth: 120 }}>
            {zone.minOrder != null ? `min ${formatRs(zone.minOrder)}` : 'no minimum'}
          </div>
          <button className="btn" onClick={() => edit(zone)}>
            Edit
          </button>
          <button
            className="btn"
            style={{ color: 'var(--danger)' }}
            disabled={remove.isPending}
            onClick={() => {
              if (window.confirm(`Delete "${zone.name}"? The checkout stops offering it immediately.`))
                remove.mutate(zone.id);
            }}
          >
            Delete
          </button>
        </div>
      ))}
    </div>
  );
}

// --------------------------------------------------------------- payments

function PaymentsPanel() {
  const modes = useQuery({ queryKey: ['payment-modes'], queryFn: listPaymentModes });

  const providers = (modes.data ?? []).filter((m) => m.code === 'Fonepay' || m.code === 'ESewa');

  return (
    <div>
      <p style={{ color: '#5b6b5f', marginTop: 0 }}>
        Which payment methods the website checkout offers. Cash on delivery is always available;
        an online method appears only when it is switched on <em>and</em> its QR credentials are
        filled in (Settings → Payment Modes).
      </p>

      <div className="card" style={{ padding: 16, marginBottom: 12 }}>
        <div style={{ display: 'flex', gap: 14, alignItems: 'center' }}>
          <span style={pill('Always on', '#2f7d32')}>Cash on delivery</span>
          <span style={{ color: '#5b6b5f', fontSize: 13 }}>
            No money moves online — the rider or the counter collects.
          </span>
        </div>
      </div>

      {providers.map((mode) => {
        const live = mode.isEnabled && mode.isDynamicQrEnabled;
        return (
          <div className="card" key={mode.code} style={{ padding: 16, marginBottom: 12 }}>
            <div style={{ display: 'flex', gap: 14, alignItems: 'center' }}>
              <span style={pill(live ? 'Offered' : 'Not offered', live ? '#2f7d32' : '#7a6a2a')}>
                {mode.code === 'ESewa' ? 'eSewa' : 'Fonepay'}
              </span>
              <span style={{ color: '#5b6b5f', fontSize: 13 }}>
                {live
                  ? 'Live on the website checkout.'
                  : mode.isEnabled
                    ? 'Switched on, but QR credentials are not configured yet.'
                    : 'Switched off.'}
              </span>
            </div>
          </div>
        );
      })}

      <a className="btn btn-primary" href="/settings">
        Configure in Settings → Payment Modes
      </a>
    </div>
  );
}

export default WebsiteHomePage;
