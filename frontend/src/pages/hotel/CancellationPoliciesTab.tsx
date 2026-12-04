import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Banner, useBanner } from '../../components/Shared';
import * as hotel from '../../api/hotel';

interface Form {
  name: string;
  freeCancelUnit: string;
  freeCancelValue: string;
  lateChargeType: string;
  lateChargeValue: string;
  noShowChargeType: string;
  noShowChargeValue: string;
  isDefault: boolean;
  isActive: boolean;
}
const blank = (): Form => ({
  name: '', freeCancelUnit: 'Days', freeCancelValue: '1', lateChargeType: 'FirstNight', lateChargeValue: '',
  noShowChargeType: 'FirstNight', noShowChargeValue: '', isDefault: false, isActive: true,
});

const numOrNull = (v: string) => (v.trim() === '' ? null : Number(v));

export function CancellationPoliciesTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const [editingId, setEditingId] = useState<string | null>(null);
  const [form, setForm] = useState<Form>(blank());

  const policiesQuery = useQuery({ queryKey: ['hotel-cancellation-policies'], queryFn: () => hotel.listCancellationPolicies(false) });
  const policies = policiesQuery.data ?? [];

  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['hotel-cancellation-policies'] });

  const save = useMutation({
    mutationFn: () => {
      const body: hotel.UpsertCancellationPolicyRequest = {
        name: form.name.trim(),
        freeCancelUnit: form.freeCancelUnit,
        freeCancelValue: Number(form.freeCancelValue) || 0,
        lateChargeType: form.lateChargeType,
        lateChargeValue: numOrNull(form.lateChargeValue),
        noShowChargeType: form.noShowChargeType,
        noShowChargeValue: numOrNull(form.noShowChargeValue),
        isDefault: form.isDefault,
        isActive: form.isActive,
      };
      if (!body.name) throw new Error('Name is required.');
      return editingId ? hotel.updateCancellationPolicy(editingId, body) : hotel.createCancellationPolicy(body);
    },
    onSuccess: () => {
      invalidate();
      succeed(editingId ? 'Policy updated.' : 'Policy created.');
      setEditingId(null);
      setForm(blank());
    },
    onError: fail,
  });

  const active = useMutation({
    mutationFn: ({ id, isActive }: { id: string; isActive: boolean }) => hotel.setCancellationPolicyActive(id, isActive),
    onSuccess: () => { invalidate(); succeed('Updated.'); },
    onError: fail,
  });

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="split compact">
        <div className="list-card compact">
          <table>
            <thead>
              <tr>
                <th>Policy</th>
                <th style={{ width: 110 }}>Free Cancel</th>
                <th style={{ width: 110 }}>Late</th>
                <th style={{ width: 90 }}>Status</th>
              </tr>
            </thead>
            <tbody>
              {policies.map((p) => (
                <tr key={p.id} className={`row-clickable${p.id === editingId ? ' row-selected' : ''}`} onClick={() => {
                  setEditingId(p.id);
                  setForm({
                    name: p.name, freeCancelUnit: p.freeCancelUnit, freeCancelValue: String(p.freeCancelValue),
                    lateChargeType: p.lateChargeType, lateChargeValue: p.lateChargeValue == null ? '' : String(p.lateChargeValue),
                    noShowChargeType: p.noShowChargeType, noShowChargeValue: p.noShowChargeValue == null ? '' : String(p.noShowChargeValue),
                    isDefault: p.isDefault, isActive: p.isActive,
                  });
                }}>
                  <td style={{ color: 'var(--text)' }}>
                    {p.name}
                    {p.isDefault && <span className="badge badge-gold" style={{ marginLeft: 8 }}>Default</span>}
                  </td>
                  <td>{p.freeCancelValue} {p.freeCancelUnit === 'Days' ? 'day(s)' : 'hr(s)'}</td>
                  <td>{p.lateChargeType === 'None' ? 'None' : p.lateChargeType}</td>
                  <td><span className={`badge ${p.isActive ? 'badge-success' : 'badge-neutral'}`}>{p.isActive ? 'Active' : 'Inactive'}</span></td>
                </tr>
              ))}
              {policies.length === 0 && (
                <tr><td colSpan={4} className="muted" style={{ textAlign: 'center', padding: 30 }}>No cancellation policies yet.</td></tr>
              )}
            </tbody>
          </table>
        </div>

        <div className="form-card compact">
          <div className="form-head">
            <div className="form-card-title">{editingId ? 'Edit Policy' : 'New Policy'}</div>
            {editingId && <button className="close-x" onClick={() => { setEditingId(null); setForm(blank()); }}>✕</button>}
          </div>
          <div className="field">
            <label>Name</label>
            <input className="input" value={form.name} onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))} placeholder="Standard 24h" />
          </div>
          <div className="frow">
            <div className="field">
              <label>Free Cancel Unit</label>
              <select className="input" value={form.freeCancelUnit} onChange={(e) => setForm((f) => ({ ...f, freeCancelUnit: e.target.value }))}>
                {hotel.FREE_CANCEL_UNITS.map((u) => <option key={u} value={u}>{u}</option>)}
              </select>
            </div>
            <div className="field">
              <label>Free Cancel Value</label>
              <input className="input" type="number" value={form.freeCancelValue} onChange={(e) => setForm((f) => ({ ...f, freeCancelValue: e.target.value }))} />
            </div>
          </div>
          <div className="frow">
            <div className="field">
              <label>Late Cancel Charge</label>
              <select className="input" value={form.lateChargeType} onChange={(e) => setForm((f) => ({ ...f, lateChargeType: e.target.value }))}>
                {hotel.CANCELLATION_CHARGE_TYPES.map((t) => <option key={t} value={t}>{t}</option>)}
              </select>
            </div>
            <div className="field">
              <label>Value</label>
              <input className="input" type="number" placeholder="n / %" value={form.lateChargeValue} onChange={(e) => setForm((f) => ({ ...f, lateChargeValue: e.target.value }))} />
            </div>
          </div>
          <div className="frow">
            <div className="field">
              <label>No-Show Charge</label>
              <select className="input" value={form.noShowChargeType} onChange={(e) => setForm((f) => ({ ...f, noShowChargeType: e.target.value }))}>
                {hotel.CANCELLATION_CHARGE_TYPES.map((t) => <option key={t} value={t}>{t}</option>)}
              </select>
            </div>
            <div className="field">
              <label>Value</label>
              <input className="input" type="number" placeholder="n / %" value={form.noShowChargeValue} onChange={(e) => setForm((f) => ({ ...f, noShowChargeValue: e.target.value }))} />
            </div>
          </div>
          <div className="toggle-field">
            <span>Default policy</span>
            <button type="button" className={`switch${form.isDefault ? '' : ' off'}`} onClick={() => setForm((f) => ({ ...f, isDefault: !f.isDefault }))} />
          </div>
          <div className="toggle-field">
            <span>Active</span>
            <button type="button" className={`switch${form.isActive ? '' : ' off'}`} onClick={() => setForm((f) => ({ ...f, isActive: !f.isActive }))} />
          </div>
          <div className="form-foot">
            <button className="btn btn-primary" style={{ flex: 1, justifyContent: 'center' }} disabled={save.isPending} onClick={() => save.mutate()}>
              {save.isPending ? <span className="spinner" /> : editingId ? 'Save Changes' : 'Create Policy'}
            </button>
            {editingId && (
              <button className="btn" onClick={() => active.mutate({ id: editingId, isActive: !(policies.find((p) => p.id === editingId)?.isActive ?? true) })}>
                {policies.find((p) => p.id === editingId)?.isActive ? 'Deactivate' : 'Activate'}
              </button>
            )}
          </div>
        </div>
      </div>
    </>
  );
}
