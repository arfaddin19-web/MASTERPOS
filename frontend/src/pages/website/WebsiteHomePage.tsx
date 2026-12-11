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

const FULFILMENT_STEPS = [
  { status: 'Preparing', label: 'Preparing' },
  { status: 'OutForDelivery', label: 'Out for delivery' },
  { status: 'Delivered', label: 'Delivered' },
] as const;

const STATUS_COLOURS: Record<WebOrderAdminDto['fulfilmentStatus'], string> = {
  Received: '#8a6d1a',
  Preparing: '#1d5fa8',
  OutForDelivery: '#6b3fa0',
  Delivered: '#2f7d32',
  Cancelled: '#8a1f1f',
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

function OrdersPanel() {
  const queryClient = useQueryClient();
  const orders = useQuery({ queryKey: ['web-orders'], queryFn: listWebOrders, refetchInterval: 15000 });
  // The board's filter: what still needs the kitchen (open) vs what is done
  // (paid/delivered) vs what died (cancelled). "Open" is the default because
  // that is the list a busy kitchen actually works through.
  const [filter, setFilter] = useState<'open' | 'all' | 'paid' | 'cancelled'>('open');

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
  const rows = all.filter((o) =>
    filter === 'all'
      ? true
      : filter === 'cancelled'
        ? o.fulfilmentStatus === 'Cancelled'
        : filter === 'paid'
          ? o.paymentStatus === 'Paid'
          : o.fulfilmentStatus !== 'Cancelled' && o.paymentStatus !== 'Paid',
  );

  const counts = {
    open: all.filter((o) => o.fulfilmentStatus !== 'Cancelled' && o.paymentStatus !== 'Paid').length,
    paid: all.filter((o) => o.paymentStatus === 'Paid').length,
    cancelled: all.filter((o) => o.fulfilmentStatus === 'Cancelled').length,
  };

  return (
    <div>
      <p style={{ color: '#5b6b5f', marginTop: 0 }}>
        Orders placed on the website, newest first. Refreshes every 15 seconds.
        Cancelling here cancels the bill in the POS too.
      </p>

      <div style={{ display: 'flex', gap: 8, marginBottom: 14 }}>
        {([
          ['open', `Needs action (${counts.open})`],
          ['paid', `Paid (${counts.paid})`],
          ['cancelled', `Cancelled (${counts.cancelled})`],
          ['all', `All (${all.length})`],
        ] as const).map(([key, label]) => (
          <button
            key={key}
            className={filter === key ? 'btn btn-primary' : 'btn'}
            onClick={() => setFilter(key)}
          >
            {label}
          </button>
        ))}
      </div>

      {rows.length === 0 && <div className="card">No website orders in this view.</div>}

      {rows.map((order) => (
        <div className="card" key={order.id} style={{ marginBottom: 12, padding: 16 }}>
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: 12, alignItems: 'center' }}>
            <strong style={{ fontSize: 16 }}>{order.orderNumber}</strong>
            <span style={pill(order.fulfilmentStatus, STATUS_COLOURS[order.fulfilmentStatus])}>
              {order.fulfilmentStatus}
            </span>
            <span
              style={pill(
                order.paymentStatus,
                order.paymentStatus === 'Paid' ? '#2f7d32'
                  : order.paymentStatus === 'Failed' ? '#8a1f1f'
                  : order.paymentStatus === 'Refunded' ? '#5b6b5f'
                  : '#7a6a2a',
              )}
            >
              {order.paymentStatus} · {order.paymentMethod}
            </span>
            <span style={{ marginLeft: 'auto', fontWeight: 700 }}>{formatRs(order.grandTotal)}</span>
          </div>

          <div style={{ display: 'flex', flexWrap: 'wrap', gap: 16, marginTop: 10, fontSize: 13, color: '#44514a' }}>
            <span>
              <strong>{order.customerName}</strong> · {order.phone}
            </span>
            <span>{order.deliveryAddress ? `Deliver: ${order.deliveryAddress}` : 'Pickup'}</span>
            {order.deliveryFee > 0 && <span>Delivery {formatRs(order.deliveryFee)}</span>}
            <span>{new Date(order.placedAtUtc).toLocaleString()}</span>
          </div>

          {(order.customerNote || order.fulfilmentNote || order.lastPaymentDetail) && (
            <div style={{ marginTop: 8, fontSize: 13, color: '#5b6b5f' }}>
              {order.customerNote && <div>Note: {order.customerNote}</div>}
              {order.fulfilmentNote && <div>Staff: {order.fulfilmentNote}</div>}
              {order.lastPaymentDetail && <div>Provider: {order.lastPaymentDetail}</div>}
            </div>
          )}

          <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8, marginTop: 12 }}>
            {FULFILMENT_STEPS.map((step) => (
              <button
                key={step.status}
                className="btn"
                disabled={move.isPending || order.fulfilmentStatus === step.status}
                onClick={() => move.mutate({ id: order.id, status: step.status })}
              >
                {step.label}
              </button>
            ))}
            <button
              className="btn"
              disabled={move.isPending || order.fulfilmentStatus === 'Cancelled'}
              onClick={() => cancel(order)}
              style={{ color: '#8a1f1f' }}
            >
              Cancel order
            </button>
            {order.paymentStatus === 'Paid' && (
              <button
                className="btn"
                disabled={refund.isPending}
                onClick={() => {
                  if (
                    window.confirm(
                      `Refund ${order.orderNumber} (${order.grandTotal})? ` +
                        'This takes the payment back off the POS bill.',
                    )
                  ) {
                    refund.mutate(order.id);
                  }
                }}
                style={{ color: '#8a1f1f' }}
              >
                Refund payment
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
        </div>
      ))}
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
            style={{ color: '#8a1f1f' }}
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
