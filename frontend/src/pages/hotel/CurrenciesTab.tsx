import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Banner, useBanner } from '../../components/Shared';
import * as hotel from '../../api/hotel';

interface CurForm {
  code: string;
  name: string;
  symbol: string;
  decimalPlaces: string;
  isBaseCurrency: boolean;
  isActive: boolean;
}
const blankCur = (): CurForm => ({ code: '', name: '', symbol: '', decimalPlaces: '2', isBaseCurrency: false, isActive: true });

export function CurrenciesTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const [editingId, setEditingId] = useState<string | null>(null);
  const [form, setForm] = useState<CurForm>(blankCur());

  const currenciesQuery = useQuery({ queryKey: ['hotel-currencies'], queryFn: () => hotel.listCurrencies(false) });
  const currencies = currenciesQuery.data ?? [];

  const invalidateCur = () => queryClient.invalidateQueries({ queryKey: ['hotel-currencies'] });

  const saveCurrency = useMutation({
    mutationFn: () => {
      const body: hotel.UpsertCurrencyRequest = {
        code: form.code.trim().toUpperCase(),
        name: form.name.trim(),
        symbol: form.symbol.trim() || null,
        decimalPlaces: Number(form.decimalPlaces) || 2,
        isBaseCurrency: form.isBaseCurrency,
        isActive: form.isActive,
      };
      if (!body.code || !body.name) throw new Error('Code and name are required.');
      return editingId ? hotel.updateCurrency(editingId, body) : hotel.createCurrency(body);
    },
    onSuccess: () => {
      invalidateCur();
      succeed(editingId ? 'Currency updated.' : 'Currency created.');
      setEditingId(null);
      setForm(blankCur());
    },
    onError: fail,
  });

  const activeCurrency = useMutation({
    mutationFn: ({ id, isActive }: { id: string; isActive: boolean }) => hotel.setCurrencyActive(id, isActive),
    onSuccess: () => { invalidateCur(); succeed('Updated.'); },
    onError: fail,
  });

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="two-col">
        <div className="list-card" style={{ maxHeight: 460 }}>
          <table className="list-compact">
            <thead>
              <tr>
                <th style={{ width: 60 }}>Code</th>
                <th>Name</th>
                <th style={{ width: 60 }}>Sym</th>
                <th style={{ width: 90 }}>Status</th>
                <th style={{ width: 150 }} />
              </tr>
            </thead>
            <tbody>
              {currencies.map((c) => (
                <tr key={c.id}>
                  <td className="mono">{c.code}</td>
                  <td style={{ color: 'var(--text)' }}>
                    {c.name}
                    {c.isBaseCurrency && <span className="badge badge-gold" style={{ marginLeft: 8 }}>Base</span>}
                  </td>
                  <td>{c.symbol ?? '—'}</td>
                  <td><span className={`badge ${c.isActive ? 'badge-success' : 'badge-neutral'}`}>{c.isActive ? 'Active' : 'Inactive'}</span></td>
                  <td>
                    <div style={{ display: 'flex', gap: 6, justifyContent: 'flex-end' }}>
                      <button
                        className="btn"
                        onClick={() => {
                          setEditingId(c.id);
                          setForm({
                            code: c.code, name: c.name, symbol: c.symbol ?? '',
                            decimalPlaces: String(c.decimalPlaces), isBaseCurrency: c.isBaseCurrency, isActive: c.isActive,
                          });
                        }}
                      >
                        Edit
                      </button>
                      <button className="btn" onClick={() => activeCurrency.mutate({ id: c.id, isActive: !c.isActive })}>
                        {c.isActive ? 'Deactivate' : 'Activate'}
                      </button>
                    </div>
                  </td>
                </tr>
              ))}
              {currencies.length === 0 && (
                <tr><td colSpan={5} className="muted" style={{ textAlign: 'center', padding: 30 }}>No currencies yet.</td></tr>
              )}
            </tbody>
          </table>
        </div>

        <div className="form-card">
          <div className="form-head">
            <div className="form-card-title">{editingId ? 'Edit Currency' : 'New Currency'}</div>
            {editingId && <button className="close-x" onClick={() => { setEditingId(null); setForm(blankCur()); }}>✕</button>}
          </div>
          <div className="frow">
            <div className="field">
              <label>Code</label>
              <input className="input mono" maxLength={3} value={form.code} onChange={(e) => setForm((f) => ({ ...f, code: e.target.value.toUpperCase() }))} placeholder="USD" />
            </div>
            <div className="field">
              <label>Symbol</label>
              <input className="input" value={form.symbol} onChange={(e) => setForm((f) => ({ ...f, symbol: e.target.value }))} placeholder="$" />
            </div>
          </div>
          <div className="field">
            <label>Name</label>
            <input className="input" value={form.name} onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))} placeholder="US Dollar" />
          </div>
          <div className="field">
            <label>Decimal Places</label>
            <input className="input" type="number" value={form.decimalPlaces} onChange={(e) => setForm((f) => ({ ...f, decimalPlaces: e.target.value }))} />
          </div>
          <div className="toggle-field">
            <span>Base currency (rate = 1)</span>
            <button type="button" className={`switch${form.isBaseCurrency ? '' : ' off'}`} onClick={() => setForm((f) => ({ ...f, isBaseCurrency: !f.isBaseCurrency }))} />
          </div>
          <div className="toggle-field">
            <span>Active</span>
            <button type="button" className={`switch${form.isActive ? '' : ' off'}`} onClick={() => setForm((f) => ({ ...f, isActive: !f.isActive }))} />
          </div>
          <button className="btn btn-primary btn-block" disabled={saveCurrency.isPending} onClick={() => saveCurrency.mutate()}>
            {saveCurrency.isPending ? <span className="spinner" /> : editingId ? 'Save Changes' : 'Create Currency'}
          </button>
        </div>
      </div>
    </>
  );
}
