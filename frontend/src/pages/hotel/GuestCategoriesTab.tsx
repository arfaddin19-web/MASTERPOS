import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Banner, useBanner } from '../../components/Shared';
import * as hotel from '../../api/hotel';

export function GuestCategoriesTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const [editingId, setEditingId] = useState<string | null>(null);
  const [form, setForm] = useState({ name: '', currencyId: '', isActive: true });

  const catsQuery = useQuery({ queryKey: ['hotel-guest-categories'], queryFn: () => hotel.listGuestCategories(false) });
  const currenciesQuery = useQuery({ queryKey: ['hotel-currencies'], queryFn: () => hotel.listCurrencies(true) });
  const cats = catsQuery.data ?? [];
  const currencies = currenciesQuery.data ?? [];

  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['hotel-guest-categories'] });

  const save = useMutation({
    mutationFn: () => {
      const body: hotel.UpsertGuestCategoryRequest = {
        name: form.name.trim(),
        currencyId: form.currencyId,
        isActive: form.isActive,
      };
      if (!body.name) throw new Error('Name is required.');
      if (!body.currencyId) throw new Error('Currency is required.');
      return editingId ? hotel.updateGuestCategory(editingId, body) : hotel.createGuestCategory(body);
    },
    onSuccess: () => {
      invalidate();
      succeed(editingId ? 'Guest category updated.' : 'Guest category created.');
      setEditingId(null);
      setForm({ name: '', currencyId: '', isActive: true });
    },
    onError: fail,
  });

  const active = useMutation({
    mutationFn: ({ id, isActive }: { id: string; isActive: boolean }) => hotel.setGuestCategoryActive(id, isActive),
    onSuccess: () => { invalidate(); succeed('Updated.'); },
    onError: fail,
  });

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="two-col">
        <div className="list-card" style={{ maxHeight: 520 }}>
          <table className="list-compact">
            <thead>
              <tr>
                <th>Category</th>
                <th style={{ width: 90 }}>Currency</th>
                <th style={{ width: 90 }}>Status</th>
                <th style={{ width: 150 }} />
              </tr>
            </thead>
            <tbody>
              {cats.map((c) => (
                <tr key={c.id} className={`row-clickable${c.id === editingId ? ' row-selected' : ''}`}>
                  <td style={{ color: 'var(--text)' }}>{c.name}</td>
                  <td className="mono">{c.currencyCode}</td>
                  <td><span className={`badge ${c.isActive ? 'badge-success' : 'badge-neutral'}`}>{c.isActive ? 'Active' : 'Inactive'}</span></td>
                  <td>
                    <div style={{ display: 'flex', gap: 6, justifyContent: 'flex-end' }}>
                      <button className="btn" onClick={() => { setEditingId(c.id); setForm({ name: c.name, currencyId: c.currencyId, isActive: c.isActive }); }}>Edit</button>
                      <button className="btn" onClick={() => active.mutate({ id: c.id, isActive: !c.isActive })}>{c.isActive ? 'Deactivate' : 'Activate'}</button>
                    </div>
                  </td>
                </tr>
              ))}
              {cats.length === 0 && (
                <tr><td colSpan={4} className="muted" style={{ textAlign: 'center', padding: 30 }}>No guest categories yet.</td></tr>
              )}
            </tbody>
          </table>
        </div>

        <div className="form-card">
          <div className="form-head">
            <div className="form-card-title">{editingId ? 'Edit Guest Category' : 'New Guest Category'}</div>
            {editingId && <button className="close-x" onClick={() => { setEditingId(null); setForm({ name: '', currencyId: '', isActive: true }); }}>✕</button>}
          </div>
          <div className="field">
            <label>Name</label>
            <input className="input" value={form.name} onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))} placeholder="Foreign — USD" />
          </div>
          <div className="field">
            <label>Currency</label>
            <select className="input" value={form.currencyId} onChange={(e) => setForm((f) => ({ ...f, currencyId: e.target.value }))}>
              <option value="">—</option>
              {currencies.map((c) => <option key={c.id} value={c.id}>{c.code} — {c.name}</option>)}
            </select>
          </div>
          <div className="toggle-field">
            <span>Active</span>
            <button type="button" className={`switch${form.isActive ? '' : ' off'}`} onClick={() => setForm((f) => ({ ...f, isActive: !f.isActive }))} />
          </div>
          <button className="btn btn-primary btn-block" disabled={save.isPending} onClick={() => save.mutate()}>
            {save.isPending ? <span className="spinner" /> : editingId ? 'Save Changes' : 'Create Category'}
          </button>
        </div>
      </div>
    </>
  );
}
