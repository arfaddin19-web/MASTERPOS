import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { createDiscountOffer, deleteDiscountOffer, listDiscountOffers, setDiscountOfferActive, updateDiscountOffer } from '../../api/sales';
import { listGroups, listProducts } from '../../api/masters';
import type { DiscountOfferDto, ProductDto, ProductGroupDto } from '../../api/types';
import { Banner, Switch, useBanner } from '../../components/Shared';
import { useConfirmDialog } from '../../components/ConfirmDialog';
import { formatDate } from '../../lib/format';

interface FormState {
  name: string;
  discountType: 'Percent' | 'Amount';
  value: string;
  validFrom: string | null;
  validTo: string | null;
  dailyStartTime: string | null; // "15:00"
  dailyEndTime: string | null; // "17:00"
  applyToAllProducts: boolean;
  productIds: string[];
  productGroupIds: string[];
}

function blank(): FormState {
  return { name: '', discountType: 'Percent', value: '10', validFrom: null, validTo: null, dailyStartTime: null, dailyEndTime: null, applyToAllProducts: true, productIds: [], productGroupIds: [] };
}
function toForm(o: DiscountOfferDto): FormState {
  return {
    name: o.name,
    discountType: o.discountType,
    value: String(o.value),
    validFrom: o.validFrom || null,
    validTo: o.validTo || null,
    dailyStartTime: o.dailyStartTime ? o.dailyStartTime.slice(0, 5) : null,
    dailyEndTime: o.dailyEndTime ? o.dailyEndTime.slice(0, 5) : null,
    applyToAllProducts: o.applyToAllProducts,
    productIds: o.productIds,
    productGroupIds: o.productGroupIds,
  };
}
function toRequest(f: FormState): Parameters<typeof createDiscountOffer>[0] {
  return {
    name: f.name.trim(),
    discountType: f.discountType,
    value: Number(f.value) || 0,
    validFrom: f.validFrom || null,
    validTo: f.validTo || null,
    dailyStartTime: f.dailyStartTime ? `${f.dailyStartTime}:00` : null,
    dailyEndTime: f.dailyEndTime ? `${f.dailyEndTime}:00` : null,
    applyToAllProducts: f.applyToAllProducts,
    productIds: f.applyToAllProducts ? [] : f.productIds,
    productGroupIds: f.applyToAllProducts ? [] : f.productGroupIds,
  };
}

const AVAIL_BADGE: Record<string, string> = {
  Active: 'badge-success',
  Upcoming: 'badge-gold',
  Closed: 'badge-gold',
  Expired: 'badge-neutral',
  Inactive: 'badge-neutral',
};

function fmtTime(t: string | null): string {
  if (!t) return 'All day';
  const [h, m] = t.split(':').map(Number);
  const hr = h % 12 === 0 ? 12 : h % 12;
  return `${hr}:${String(m).padStart(2, '0')} ${h < 12 ? 'AM' : 'PM'}`;
}
function fmtScope(o: DiscountOfferDto): string {
  if (o.applyToAllProducts) return 'All Products';
  const bits: string[] = [];
  if (o.productGroupNames.length) bits.push(`${o.productGroupNames.length} Group${o.productGroupNames.length > 1 ? 's' : ''}`);
  if (o.productNames.length) bits.push(`${o.productNames.length} Item${o.productNames.length > 1 ? 's' : ''}`);
  return bits.join(' · ') || 'None';
}

type PaneMode = 'locked' | 'new' | 'view' | 'edit';

export function DiscountOffersTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const confirmDlg = useConfirmDialog();
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [mode, setMode] = useState<PaneMode>('locked');
  const [form, setForm] = useState<FormState>(blank());

  const offersQuery = useQuery({ queryKey: ['masters-discount-offers'], queryFn: () => listDiscountOffers(false) });
  const productsQuery = useQuery({ queryKey: ['masters-products'], queryFn: () => listProducts() });
  const groupsQuery = useQuery({ queryKey: ['masters-groups'], queryFn: () => listGroups() });
  const selected = (offersQuery.data ?? []).find((o) => o.id === selectedId) ?? null;

  const usableProducts = (productsQuery.data ?? []).filter((p) => p.trackInPos);
  const groups = groupsQuery.data ?? [];
  const locked = mode === 'locked';

  useEffect(() => {
    if (selected) setForm(toForm(selected));
  }, [selectedId]); // eslint-disable-line react-hooks/exhaustive-deps

  function startNew() {
    setSelectedId(null);
    setMode('new');
    setForm(blank());
    clear();
  }

  function openView(id: string) {
    const o = (offersQuery.data ?? []).find((x) => x.id === id);
    if (!o) return;
    setSelectedId(id);
    setMode('view');
    setForm(toForm(o));
    clear();
  }

  function invalidate() {
    queryClient.invalidateQueries({ queryKey: ['masters-discount-offers'] });
    queryClient.invalidateQueries({ queryKey: ['discount-offers'] });
  }

  function toggleIn(list: string[], id: string) {
    return list.includes(id) ? list.filter((x) => x !== id) : [...list, id];
  }

  const saveMutation = useMutation({
    mutationFn: async () => {
      if (!form.name.trim()) throw new Error('Name is required.');
      if (!form.applyToAllProducts && form.productIds.length === 0 && form.productGroupIds.length === 0)
        throw new Error('Pick at least one item or group, or choose All Products.');
      const payload = toRequest(form);
      return selectedId ? updateDiscountOffer(selectedId, payload) : createDiscountOffer(payload);
    },
    onSuccess: (saved) => {
      invalidate();
      setSelectedId(saved.id);
      setMode('view');
      setForm(toForm(saved));
      succeed(selectedId ? `${saved.name} updated.` : `${saved.name} created.`);
    },
    onError: fail,
  });

  const deleteMutation = useMutation({
    mutationFn: () => deleteDiscountOffer(selectedId!),
    onSuccess: () => {
      invalidate();
      succeed('Offer deleted.');
      startNew();
    },
    onError: fail,
  });

  const toggleActiveMutation = useMutation({
    mutationFn: ({ id, isActive }: { id: string; isActive: boolean }) => setDiscountOfferActive(id, isActive),
    onSuccess: invalidate,
    onError: fail,
  });

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      {confirmDlg.dialog}
      <div className="toolbar">
        <div style={{ display: 'flex', gap: 10, alignItems: 'center' }}>
          <div className="chip">{(offersQuery.data ?? []).length} Offers</div>
          <div className="chip">{(offersQuery.data ?? []).filter((o) => o.availability === 'Active').length} Live Now</div>
        </div>
        <button className="btn btn-primary" onClick={startNew}>
          + New Offer
        </button>
      </div>

      <div className="split compact">
        <div className="list-card compact">
          <table>
            <thead>
              <tr>
                <th style={{ width: 26 }}></th>
                <th>Offer</th>
                <th>Value</th>
                <th>Hours</th>
                <th>Valid</th>
                <th>Scope</th>
                <th>Availability</th>
              </tr>
            </thead>
            <tbody>
              {(offersQuery.data ?? []).map((o) => (
                <tr key={o.id} className={`row-clickable${o.id === selectedId ? ' row-selected' : ''}`} onClick={() => openView(o.id)}>
                  <td onClick={(e) => e.stopPropagation()}>
                    <Switch on={o.isActive} onToggle={() => toggleActiveMutation.mutate({ id: o.id, isActive: !o.isActive })} />
                  </td>
                  <td style={{ color: 'var(--text)' }}>{o.name}</td>
                  <td className="tabular">{o.discountType === 'Percent' ? `${o.value}%` : `Rs. ${o.value.toFixed(2)}`}</td>
                  <td>{o.dailyStartTime && o.dailyEndTime ? `${fmtTime(o.dailyStartTime)} – ${fmtTime(o.dailyEndTime)}` : 'All day'}</td>
                  <td>{o.validFrom || o.validTo ? `${formatDate(o.validFrom)} → ${formatDate(o.validTo)}` : 'Always'}</td>
                  <td>{fmtScope(o)}</td>
                  <td>
                    <span className={`badge ${AVAIL_BADGE[o.availability] ?? 'badge-neutral'}`}>{o.availability}</span>
                  </td>
                </tr>
              ))}
              {(offersQuery.data ?? []).length === 0 && (
                <tr>
                  <td colSpan={7} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                    No offers yet.
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>

        <div className="form-card compact">
          <div className="form-head">
            <div className="form-card-title">{mode === 'new' || mode === 'locked' ? 'New Offer' : mode === 'edit' ? 'Edit Offer' : selected?.name ?? 'Offer'}</div>
            {selectedId && (
              <button className="close-x" onClick={mode === 'edit' ? () => setMode('view') : startNew}>
                ✕
              </button>
            )}
          </div>

          {mode === 'view' && selected ? (
            <>
              <div className="view-name" style={{ marginBottom: 2 }}>
                {selected.name}
                <span className={`badge ${AVAIL_BADGE[selected.availability] ?? 'badge-neutral'}`} style={{ marginLeft: 8 }}>
                  {selected.availability}
                </span>
              </div>
              <div className="page-sub">
                {selected.discountType === 'Percent' ? `${selected.value}% off` : `Rs. ${selected.value.toFixed(2)} off`} applied by the billing user from the POS.
              </div>
              <div className="view-grid">
                <div>
                  <span className="view-label">Validity</span>
                  {selected.validFrom || selected.validTo ? `${formatDate(selected.validFrom)} → ${formatDate(selected.validTo)}` : 'Always valid'}
                </div>
                <div>
                  <span className="view-label">Daily Hours</span>
                  {selected.dailyStartTime && selected.dailyEndTime
                    ? `${fmtTime(selected.dailyStartTime)} – ${fmtTime(selected.dailyEndTime)}`
                    : 'All day'}
                </div>
              </div>
              <div className="view-grid" style={{ marginTop: 12 }}>
                <div>
                  <span className="view-label">Applies To</span>
                  {fmtScope(selected)}
                </div>
                <div>
                  <span className="view-label">Status</span>
                  {selected.isActive ? 'Active' : 'Disabled'}
                </div>
              </div>
              {!selected.applyToAllProducts && (selected.productGroupNames.length > 0 || selected.productNames.length > 0) && (
                <div className="scope-chips" style={{ marginTop: 12 }}>
                  {selected.productGroupNames.map((n) => (
                    <span className="chip" key={n} title="Group">
                      {n}
                    </span>
                  ))}
                  {selected.productNames.map((n) => (
                    <span className="chip chip-secondary" key={n} title="Item">
                      {n}
                    </span>
                  ))}
                </div>
              )}
              {selected.availability === 'Upcoming' && <div className="page-sub" style={{ color: 'var(--gold-text)' }}>This offer isn't live yet.</div>}
              {selected.availability === 'Closed' && <div className="page-sub" style={{ color: 'var(--gold-text)' }}>Today's window has already ended.</div>}
              {selected.availability === 'Expired' && <div className="page-sub" style={{ color: 'var(--danger)' }}>This offer's validity dates have passed.</div>}
              <div className="form-foot" style={{ marginTop: 16 }}>
                <button className="btn btn-primary" style={{ flex: 1, justifyContent: 'center' }} onClick={() => setMode('edit')}>
                  Edit
                </button>
              </div>
            </>
          ) : (
            <>
              {locked && (
                <div className="page-sub" style={{ color: 'var(--gold-text)' }}>
                  Click "+ New Offer" above to start entering a new offer.
                </div>
              )}
              <div className="field">
                <label>Offer Name</label>
                <input className="input" value={form.name} disabled={locked} onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))} placeholder="e.g. Happy Hour 5% Off" />
              </div>
              <div className="frow">
                <div className="field">
                  <label>Type</label>
                  <div className="type-seg">
                    <button className={`type-seg-btn${form.discountType === 'Percent' ? ' on' : ''}`} disabled={locked} onClick={() => setForm((f) => ({ ...f, discountType: 'Percent' }))}>
                      Percent
                    </button>
                    <button className={`type-seg-btn${form.discountType === 'Amount' ? ' on' : ''}`} disabled={locked} onClick={() => setForm((f) => ({ ...f, discountType: 'Amount' }))}>
                      Flat Amount
                    </button>
                  </div>
                </div>
                <div className="field">
                  <label>Value</label>
                  <input className="input" type="number" step="0.01" value={form.value} disabled={locked} onChange={(e) => setForm((f) => ({ ...f, value: e.target.value }))} />
                </div>
              </div>
              <div className="frow">
                <div className="field">
                  <label>Valid From</label>
                  <input className="input" type="date" value={form.validFrom ?? ''} disabled={locked} onChange={(e) => setForm((f) => ({ ...f, validFrom: e.target.value || null }))} />
                </div>
                <div className="field">
                  <label>Valid To</label>
                  <input className="input" type="date" value={form.validTo ?? ''} disabled={locked} onChange={(e) => setForm((f) => ({ ...f, validTo: e.target.value || null }))} />
                </div>
              </div>
              <div className="page-sub">Leave both dates blank for an offer that's always valid while active.</div>
              <div className="frow">
                <div className="field">
                  <label>Daily From</label>
                  <input className="input" type="time" value={form.dailyStartTime ?? ''} disabled={locked} onChange={(e) => setForm((f) => ({ ...f, dailyStartTime: e.target.value || null }))} />
                </div>
                <div className="field">
                  <label>Daily To</label>
                  <input className="input" type="time" value={form.dailyEndTime ?? ''} disabled={locked} onChange={(e) => setForm((f) => ({ ...f, dailyEndTime: e.target.value || null }))} />
                </div>
              </div>
              <div className="page-sub">Set both for a limited-hours offer (e.g. Happy Hour 3 PM – 5 PM). Leave both blank for all day.</div>

              <div className="field" style={{ marginTop: 4 }}>
                <label>Applies To</label>
                <div className="type-seg">
                  <button className={`type-seg-btn${form.applyToAllProducts ? ' on' : ''}`} disabled={locked} onClick={() => setForm((f) => ({ ...f, applyToAllProducts: true }))}>
                    All Products
                  </button>
                  <button className={`type-seg-btn${!form.applyToAllProducts ? ' on' : ''}`} disabled={locked} onClick={() => setForm((f) => ({ ...f, applyToAllProducts: false }))}>
                    Selected
                  </button>
                </div>
              </div>

              {!form.applyToAllProducts && (
                <div className="frow">
                  <div className="field">
                    <label>Groups</label>
                    <div className="check-list">
                      {groups.length === 0 && <div className="muted" style={{ padding: 8, fontSize: 12.5 }}>No groups found.</div>}
                      {groups.map((g: ProductGroupDto) => (
                        <label key={g.id}>
                          <input type="checkbox" checked={form.productGroupIds.includes(g.id)} disabled={locked} onChange={() => setForm((f) => ({ ...f, productGroupIds: toggleIn(f.productGroupIds, g.id) }))} />
                          {g.name}
                        </label>
                      ))}
                    </div>
                    <div className="page-sub" style={{ marginTop: 4 }}>Every product in a picked group qualifies.</div>
                  </div>
                  <div className="field">
                    <label>Items</label>
                    <div className="check-list">
                      {usableProducts.length === 0 && <div className="muted" style={{ padding: 8, fontSize: 12.5 }}>No products found.</div>}
                      {usableProducts.map((p: ProductDto) => (
                        <label key={p.id}>
                          <input type="checkbox" checked={form.productIds.includes(p.id)} disabled={locked} onChange={() => setForm((f) => ({ ...f, productIds: toggleIn(f.productIds, p.id) }))} />
                          {p.name}
                        </label>
                      ))}
                    </div>
                  </div>
                </div>
              )}

              <div className="form-foot">
                <button className="btn btn-primary" style={{ flex: 1, justifyContent: 'center' }} disabled={saveMutation.isPending || locked} onClick={() => saveMutation.mutate()}>
                  {saveMutation.isPending ? <span className="spinner" /> : selectedId ? 'Save Changes' : 'Create Offer'}
                </button>
                {selectedId && (
                  <button
                    className="btn btn-danger"
                    onClick={() => {
                      confirmDlg.ask(`Delete "${form.name}"?`, () => deleteMutation.mutate());
                    }}
                  >
                    Delete
                  </button>
                )}
              </div>
            </>
          )}
        </div>
      </div>
    </>
  );
}