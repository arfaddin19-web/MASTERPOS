import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Banner, useBanner } from '../../components/Shared';
import * as hotel from '../../api/hotel';

const DAY_ORDER = [1, 2, 3, 4, 5, 6, 0];
const DAY_LABELS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
const ALL_DAYS = 0b1111111;

interface Form {
  name: string;
  mealPlan: string;
  guestCategoryId: string;
  companyName: string;
  validFrom: string;
  validTo: string;
  mask: number;
  cancellationPolicyId: string;
  priority: string;
  taxInclusive: boolean;
  isDefault: boolean;
  isActive: boolean;
  rates: Record<string, string>;
}
const blank = (): Form => ({
  name: '', mealPlan: 'EP', guestCategoryId: '', companyName: '', validFrom: '', validTo: '',
  mask: ALL_DAYS, cancellationPolicyId: '', priority: '100', taxInclusive: true, isDefault: false,
  isActive: true, rates: {},
});

function fmtDate(d: string | null | undefined): string | null {
  if (!d) return null;
  const dt = new Date(`${d}T00:00:00`);
  return Number.isNaN(dt.getTime()) ? null : dt.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
}

function validity(p: hotel.RatePlanDto): string | null {
  const from = fmtDate(p.validFrom);
  const to = fmtDate(p.validTo);
  if (from && to) return `${from} – ${to}`;
  return from ?? to;
}

export function RatePlansTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const [editingId, setEditingId] = useState<string | null>(null);
  const [form, setForm] = useState<Form>(blank());

  const plansQuery = useQuery({ queryKey: ['hotel-rate-plans'], queryFn: () => hotel.listRatePlans(false) });
  const categoriesQuery = useQuery({ queryKey: ['hotel-guest-categories'], queryFn: () => hotel.listGuestCategories(true) });
  const policiesQuery = useQuery({ queryKey: ['hotel-cancellation-policies'], queryFn: () => hotel.listCancellationPolicies(true) });
  const roomTypesQuery = useQuery({ queryKey: ['hotel-room-types'], queryFn: () => hotel.listRoomTypes(true) });
  const plans = plansQuery.data ?? [];
  const categories = categoriesQuery.data ?? [];
  const policies = policiesQuery.data ?? [];
  const roomTypes = roomTypesQuery.data ?? [];

  const selected = plans.find((p) => p.id === editingId) ?? null;
  const currency = selected?.guestCategoryCurrencyCode
    ?? categories.find((c) => c.id === form.guestCategoryId)?.currencyCode
    ?? '';

  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['hotel-rate-plans'] });

  const save = useMutation({
    mutationFn: () => {
      const rates: hotel.RatePlanRateInput[] = Object.entries(form.rates)
        .map(([roomTypeId, v]) => ({ roomTypeId, nightlyRate: Number(v) }))
        .filter((r) => !Number.isNaN(r.nightlyRate));
      const body: hotel.UpsertRatePlanRequest = {
        name: form.name.trim(),
        mealPlan: form.mealPlan,
        guestCategoryId: form.guestCategoryId,
        validFrom: form.validFrom || null,
        validTo: form.validTo || null,
        applicableDaysMask: form.mask,
        cancellationPolicyId: form.cancellationPolicyId || null,
        companyName: form.companyName.trim() || null,
        priority: Number(form.priority) || 0,
        taxInclusive: form.taxInclusive,
        isDefault: form.isDefault,
        isActive: form.isActive,
        rates,
      };
      if (!body.name) throw new Error('Plan name is required.');
      if (!body.guestCategoryId) throw new Error('Guest category is required.');
      if (rates.length === 0) throw new Error('Enter at least one room rate.');
      return editingId ? hotel.updateRatePlan(editingId, body) : hotel.createRatePlan(body);
    },
    onSuccess: (saved) => {
      invalidate();
      succeed(editingId ? 'Rate plan updated.' : 'Rate plan created.');
      setEditingId(saved.id);
      load(saved);
    },
    onError: fail,
  });

  function load(p: hotel.RatePlanDto) {
    const rates: Record<string, string> = {};
    p.rates.forEach((r) => { rates[r.roomTypeId] = String(r.nightlyRate); });
    setEditingId(p.id);
    setForm({
      name: p.name, mealPlan: p.mealPlan, guestCategoryId: p.guestCategoryId,
      companyName: p.companyName ?? '', validFrom: p.validFrom ?? '', validTo: p.validTo ?? '',
      mask: p.applicableDaysMask, cancellationPolicyId: p.cancellationPolicyId ?? '',
      priority: String(p.priority), taxInclusive: p.taxInclusive, isDefault: p.isDefault,
      isActive: p.isActive, rates,
    });
  }

  function copyPlan(p: hotel.RatePlanDto) {
    const rates: Record<string, string> = {};
    p.rates.forEach((r) => { rates[r.roomTypeId] = String(r.nightlyRate); });
    setEditingId(null);
    setForm({
      name: `${p.name} (copy)`, mealPlan: p.mealPlan, guestCategoryId: p.guestCategoryId,
      companyName: p.companyName ?? '', validFrom: p.validFrom ?? '', validTo: p.validTo ?? '',
      mask: p.applicableDaysMask, cancellationPolicyId: p.cancellationPolicyId ?? '',
      priority: String(p.priority), taxInclusive: p.taxInclusive, isDefault: false,
      isActive: p.isActive, rates,
    });
  }

  function newPlan() {
    setEditingId(null);
    setForm(blank());
  }

  const active = useMutation({
    mutationFn: ({ id, isActive }: { id: string; isActive: boolean }) => hotel.setRatePlanActive(id, isActive),
    onSuccess: () => { invalidate(); succeed('Updated.'); },
    onError: fail,
  });

  const formTitle = editingId ? (selected?.name ?? 'Rate plan') : 'New rate plan';

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="cols">
        <div className="sd" style={{ maxWidth: 300 }}>
          <div className="tp">
            <h2 style={{ margin: 0 }}>Rate plans</h2>
            <button className="bt bo" onClick={newPlan}>+ New plan</button>
          </div>
          {plans.length === 0 && <div className="empty-state">No rate plans yet.</div>}
          {plans.map((p) => (
            <button
              key={p.id}
              type="button"
              className={`ar${p.id === editingId ? ' on' : ''}`}
              style={{ width: '100%', textAlign: 'left', cursor: 'pointer', border: 'none' }}
              onClick={() => load(p)}
            >
              <b>{p.name}{p.isDefault ? ' · Default' : ''}</b>
              <small>{p.guestCategoryName} · {p.guestCategoryCurrencyCode}{validity(p) ? ` · ${validity(p)}` : ''}{p.companyName ? ` · ${p.companyName}` : ''}</small>
            </button>
          ))}
        </div>

        <div className="mainc">
          <div className="tp">
            <span className="doc-sub">{formTitle}</span>
            <div className="tbs">
              {selected && <button className="bt bo" onClick={() => copyPlan(selected)}>Copy plan</button>}
              {editingId && (
                <button className="bt bo" onClick={() => active.mutate({ id: editingId, isActive: !selected?.isActive })}>
                  {selected?.isActive ? 'Deactivate' : 'Activate'}
                </button>
              )}
              <button className="bt" disabled={save.isPending} onClick={() => save.mutate()}>
                {save.isPending ? <span className="spinner" /> : 'Save'}
              </button>
            </div>
          </div>

          <div className="cd">
            <h2>Plan</h2>
            <div className="fm">
              <div className="fd">
                <label>Plan name</label>
                <input className="input" value={form.name} onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))} placeholder="Winter CP · Foreign" />
              </div>
              <div className="fd">
                <label>Meal plan</label>
                <select className="input" value={form.mealPlan} onChange={(e) => setForm((f) => ({ ...f, mealPlan: e.target.value }))}>
                  {hotel.MEAL_PLANS.map((m) => <option key={m} value={m}>{m}</option>)}
                </select>
              </div>
              <div className="fd">
                <label>Guest category</label>
                <select className="input" value={form.guestCategoryId} onChange={(e) => setForm((f) => ({ ...f, guestCategoryId: e.target.value }))}>
                  <option value="">—</option>
                  {categories.map((c) => <option key={c.id} value={c.id}>{c.name} · {c.currencyCode}</option>)}
                </select>
              </div>
              <div className="fd">
                <label>Company (optional)</label>
                <input className="input" value={form.companyName} onChange={(e) => setForm((f) => ({ ...f, companyName: e.target.value }))} placeholder="ABC Tours" />
              </div>
              <div className="fd">
                <label>Valid from</label>
                <input className="input" type="date" value={form.validFrom} onChange={(e) => setForm((f) => ({ ...f, validFrom: e.target.value }))} />
              </div>
              <div className="fd">
                <label>Valid to</label>
                <input className="input" type="date" value={form.validTo} onChange={(e) => setForm((f) => ({ ...f, validTo: e.target.value }))} />
              </div>
              <div className="fd">
                <label>Cancellation policy</label>
                <select className="input" value={form.cancellationPolicyId} onChange={(e) => setForm((f) => ({ ...f, cancellationPolicyId: e.target.value }))}>
                  <option value="">—</option>
                  {policies.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
                </select>
              </div>
              <div className="fd">
                <label>Priority (lower wins)</label>
                <input className="input" type="number" value={form.priority} onChange={(e) => setForm((f) => ({ ...f, priority: e.target.value }))} />
              </div>
            </div>

            <h2 style={{ marginTop: 16 }}>Days</h2>
            <div className="tbs">
              {DAY_ORDER.map((i) => {
                const on = (form.mask & (1 << i)) !== 0;
                return (
                  <button
                    key={i}
                    type="button"
                    className={`rm${on ? ' on' : ''}`}
                    onClick={() => setForm((f) => ({ ...f, mask: on ? f.mask & ~(1 << i) : f.mask | (1 << i) }))}
                  >
                    {DAY_LABELS[i]}
                  </button>
                );
              })}
            </div>
            <div className="tbs" style={{ marginTop: 12 }}>
              <button type="button" className={`rm${form.taxInclusive ? ' on' : ''}`} onClick={() => setForm((f) => ({ ...f, taxInclusive: !f.taxInclusive }))}>Tax inclusive</button>
              <button type="button" className={`rm${form.isDefault ? ' on' : ''}`} onClick={() => setForm((f) => ({ ...f, isDefault: !f.isDefault }))}>Default plan</button>
              <button type="button" className={`rm${form.isActive ? ' on' : ''}`} onClick={() => setForm((f) => ({ ...f, isActive: !f.isActive }))}>Active</button>
            </div>
          </div>

          <div className="cd">
            <h2>Rate per night{currency ? ` · ${currency}` : ''}</h2>
            <div className="fm">
              {roomTypes.map((rt) => (
                <div className="fd" key={rt.id}>
                  <label>{rt.name}</label>
                  <input
                    className="input"
                    type="number"
                    step="0.01"
                    placeholder="0.00"
                    value={form.rates[rt.id] ?? ''}
                    onChange={(e) => setForm((f) => ({ ...f, rates: { ...f.rates, [rt.id]: e.target.value } }))}
                  />
                </div>
              ))}
              {roomTypes.length === 0 && <div className="empty-state">Add room types first.</div>}
            </div>
          </div>
        </div>
      </div>
    </>
  );
}
