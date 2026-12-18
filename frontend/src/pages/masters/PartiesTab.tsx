import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { createParty, deleteParty, listParties, setPartyActive, setPartyMember, updateParty, type UpsertPartyRequest } from '../../api/masters';
import type { PartyDto, PartyType } from '../../api/types';
import { Banner, Switch, useBanner } from '../../components/Shared';
import { useConfirmDialog } from '../../components/ConfirmDialog';

const PARTY_TYPES: PartyType[] = ['Supplier', 'Customer', 'Both'];

type PaneMode = 'new' | 'view' | 'edit';

function blank(): UpsertPartyRequest {
  return { partyType: 'Customer', name: '', phone: '', email: '', address: '', vatOrPanNumber: '', openingBalanceAmount: 0, openingBalanceType: 'Dr', creditLimit: null };
}
function toForm(p: PartyDto): UpsertPartyRequest {
  return {
    partyType: p.partyType,
    name: p.name,
    phone: p.phone ?? '',
    email: p.email ?? '',
    address: p.address ?? '',
    vatOrPanNumber: p.vatOrPanNumber ?? '',
    openingBalanceAmount: p.openingBalanceAmount,
    openingBalanceType: p.openingBalanceType,
    creditLimit: p.creditLimit ?? null,
  };
}

export function PartiesTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const confirmDlg = useConfirmDialog();
  const [filterType, setFilterType] = useState('');
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [mode, setMode] = useState<PaneMode>('new');
  const [form, setForm] = useState<UpsertPartyRequest>(blank());

  const partiesQuery = useQuery({
    queryKey: ['parties', filterType],
    queryFn: () => listParties({ partyType: filterType || undefined, activeOnly: false }),
  });
  const selected = (partiesQuery.data ?? []).find((p) => p.id === selectedId) ?? null;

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
    const p = (partiesQuery.data ?? []).find((x) => x.id === id);
    if (!p) return;
    setSelectedId(id);
    setMode('view');
    setForm(toForm(p));
    clear();
  }

  const saveMutation = useMutation({
    mutationFn: async () => {
      if (!form.name.trim()) throw new Error('Name is required.');
      const wasCreate = !selectedId;
      const payload: UpsertPartyRequest = {
        ...form,
        name: form.name.trim(),
        phone: form.phone?.trim() || null,
        email: form.email?.trim() || null,
        address: form.address?.trim() || null,
        vatOrPanNumber: form.vatOrPanNumber?.trim() || null,
        openingBalanceAmount: Number(form.openingBalanceAmount) || 0,
        creditLimit: form.creditLimit != null && !Number.isNaN(form.creditLimit) ? Number(form.creditLimit) || 0 : null,
      };
      const saved = selectedId ? await updateParty(selectedId, payload) : await createParty(payload);
      return { saved, wasCreate };
    },
    onSuccess: ({ saved, wasCreate }) => {
      queryClient.invalidateQueries({ queryKey: ['parties'] });
      queryClient.invalidateQueries({ queryKey: ['members'] });
      succeed(wasCreate ? `${saved.name} created.` : `${saved.name} updated.`);
      if (wasCreate) {
        startNew();
      } else {
        setSelectedId(saved.id);
        setMode('view');
        setForm(toForm(saved));
      }
    },
    onError: fail,
  });

  const deleteMutation = useMutation({
    mutationFn: () => deleteParty(selectedId!),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['parties'] });
      queryClient.invalidateQueries({ queryKey: ['members'] });
      succeed('Party deleted.');
      startNew();
    },
    onError: fail,
  });

  const toggleActiveMutation = useMutation({
    mutationFn: ({ id, isActive }: { id: string; isActive: boolean }) => setPartyActive(id, isActive),
    onSuccess: (updated) => {
      queryClient.invalidateQueries({ queryKey: ['parties'] });
      succeed(`${updated.name} ${updated.isActive ? 'activated.' : 'deactivated.'}`);
      if (updated.id === selectedId) setForm((f) => ({ ...f }));
    },
    onError: fail,
  });

  const toggleMemberMutation = useMutation({
    mutationFn: ({ id, isMember }: { id: string; isMember: boolean }) => setPartyMember(id, isMember),
    onSuccess: (updated) => {
      queryClient.invalidateQueries({ queryKey: ['parties'] });
      queryClient.invalidateQueries({ queryKey: ['members'] });
      succeed(updated.isMember ? `"${updated.name}" added to Members.` : `"${updated.name}" removed from Members.`);
      if (updated.id === selectedId) setForm((f) => ({ ...f }));
    },
    onError: fail,
  });

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      {confirmDlg.dialog}
      <div className="toolbar">
        <div style={{ display: 'flex', gap: 10 }}>
          <select className="input" style={{ width: 160 }} value={filterType} onChange={(e) => setFilterType(e.target.value)}>
            <option value="">All Parties</option>
            {PARTY_TYPES.map((t) => (
              <option key={t} value={t}>
                {t}
              </option>
            ))}
          </select>
          <div className="chip">{(partiesQuery.data ?? []).length} Parties</div>
        </div>
        <button className="btn btn-primary" onClick={startNew}>
          + New Party
        </button>
      </div>

      <div className="split compact">
        <div className="list-card compact">
          <table>
            <thead>
              <tr>
                <th style={{ width: 26 }}></th>
                <th>Name</th>
                <th>Type</th>
                <th>Phone</th>
                <th style={{ textAlign: 'right' }}>Opening Bal.</th>
                <th style={{ textAlign: 'right' }}>Credit Limit</th>
                <th style={{ textAlign: 'center' }}>Member</th>
                <th>Status</th>
              </tr>
            </thead>
            <tbody>
              {(partiesQuery.data ?? []).map((p) => (
                <tr key={p.id} className={`row-clickable${p.id === selectedId ? ' row-selected' : ''}`} onClick={() => openView(p.id)}>
                  <td onClick={(e) => e.stopPropagation()}>
                    <Switch on={p.isActive} onToggle={() => toggleActiveMutation.mutate({ id: p.id, isActive: !p.isActive })} />
                  </td>
                  <td style={{ color: 'var(--text)' }}>{p.name}</td>
                  <td>{p.partyType}</td>
                  <td>{p.phone ?? '—'}</td>
                  <td style={{ textAlign: 'right' }} className="tabular">
                    Rs. {p.openingBalanceAmount.toFixed(2)} {p.openingBalanceType}
                  </td>
                  <td style={{ textAlign: 'right' }} className="tabular">
                    {p.creditLimit != null ? `Rs. ${p.creditLimit.toFixed(2)}` : '—'}
                  </td>
                  <td style={{ textAlign: 'center' }} onClick={(e) => e.stopPropagation()}>
                    {p.partyType === 'Supplier' ? (
                      <span className="muted">—</span>
                    ) : (
                      <Switch on={p.isMember} onToggle={() => toggleMemberMutation.mutate({ id: p.id, isMember: !p.isMember })} />
                    )}
                  </td>
                  <td>
                    <span className={`badge ${p.isActive ? 'badge-success' : 'badge-neutral'}`}>{p.isActive ? 'Active' : 'Inactive'}</span>
                  </td>
                </tr>
              ))}
              {(partiesQuery.data ?? []).length === 0 && (
                <tr>
                  <td colSpan={8} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                    No parties yet.
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>

        <div className="form-card compact">
          <div className="form-head">
            <div className="form-card-title">{mode === 'new' ? 'New Party' : mode === 'edit' ? 'Edit Party' : selected?.name ?? 'Party'}</div>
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
                <span className={`badge ${selected.isActive ? 'badge-success' : 'badge-neutral'}`} style={{ marginLeft: 8 }}>
                  {selected.isActive ? 'Active' : 'Inactive'}
                </span>
              </div>
              <div className="view-grid">
                <div>
                  <span className="view-label">Party Type</span>
                  {selected.partyType}
                </div>
                <div>
                  <span className="view-label">Phone</span>
                  {selected.phone ?? '—'}
                </div>
                <div>
                  <span className="view-label">Email</span>
                  {selected.email ?? '—'}
                </div>
                <div>
                  <span className="view-label">Address</span>
                  {selected.address ?? '—'}
                </div>
                <div>
                  <span className="view-label">VAT / PAN</span>
                  {selected.vatOrPanNumber ?? '—'}
                </div>
                <div>
                  <span className="view-label">Opening Balance</span>
                  Rs. {selected.openingBalanceAmount.toFixed(2)} {selected.openingBalanceType}
                </div>
                <div>
                  <span className="view-label">Credit Limit</span>
                  {selected.creditLimit != null ? `Rs. ${selected.creditLimit.toFixed(2)}` : 'No limit'}
                </div>
                <div>
                  <span className="view-label">Member</span>
                  {selected.isMember ? `Yes${selected.grade ? ` — ${selected.grade}` : ''}` : 'No'}
                </div>
                <div>
                  <span className="view-label">Loyalty Points</span>
                  {selected.loyaltyPoints}
                </div>
              </div>
              <div className="form-foot" style={{ marginTop: 16 }}>
                <button className="btn btn-primary" style={{ flex: 1, justifyContent: 'center' }} onClick={() => setMode('edit')}>
                  Edit
                </button>
              </div>
            </>
          ) : (
            <>
              <div className="field">
                <label>Name</label>
                <input className="input" value={form.name} onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))} />
              </div>
              <div className="field">
                <label>Party Type</label>
                <div className="type-seg">
                  {PARTY_TYPES.map((t) => (
                    <button key={t} className={`type-seg-btn${form.partyType === t ? ' on' : ''}`} onClick={() => setForm((f) => ({ ...f, partyType: t }))}>
                      {t}
                    </button>
                  ))}
                </div>
              </div>
              <div className="frow">
                <div className="field">
                  <label>Phone</label>
                  <input className="input" value={form.phone ?? ''} onChange={(e) => setForm((f) => ({ ...f, phone: e.target.value }))} />
                </div>
                <div className="field">
                  <label>Email</label>
                  <input className="input" value={form.email ?? ''} onChange={(e) => setForm((f) => ({ ...f, email: e.target.value }))} />
                </div>
              </div>
              <div className="field">
                <label>Address</label>
                <input className="input" value={form.address ?? ''} onChange={(e) => setForm((f) => ({ ...f, address: e.target.value }))} />
              </div>
              <div className="field">
                <label>VAT / PAN Number</label>
                <input className="input" value={form.vatOrPanNumber ?? ''} onChange={(e) => setForm((f) => ({ ...f, vatOrPanNumber: e.target.value }))} />
              </div>
              <div className="frow">
                <div className="field">
                  <label>Opening Balance</label>
                  <input
                    className="input"
                    type="number"
                    step="0.01"
                    value={form.openingBalanceAmount}
                    onChange={(e) => setForm((f) => ({ ...f, openingBalanceAmount: Number(e.target.value) }))}
                  />
                </div>
                <div className="field">
                  <label>Balance Type</label>
                  <select className="input" value={form.openingBalanceType} onChange={(e) => setForm((f) => ({ ...f, openingBalanceType: e.target.value as 'Dr' | 'Cr' }))}>
                    <option value="Dr">Debit (Dr)</option>
                    <option value="Cr">Credit (Cr)</option>
                  </select>
                </div>
              </div>
              <div className="field">
                <label>Credit Limit</label>
                <input
                  className="input"
                  type="number"
                  step="0.01"
                  min="0"
                  placeholder="Blank = no limit"
                  value={form.creditLimit ?? ''}
                  onChange={(e) => setForm((f) => ({ ...f, creditLimit: e.target.value === '' ? null : Number(e.target.value) }))}
                />
                <div className="muted" style={{ fontSize: 11, marginTop: 4 }}>Maximum outstanding balance allowed on credit sales. Leave blank for no limit.</div>
              </div>
              <div className="form-foot">
                <button className="btn btn-primary" style={{ flex: 1, justifyContent: 'center' }} disabled={saveMutation.isPending} onClick={() => saveMutation.mutate()}>
                  {saveMutation.isPending ? <span className="spinner" /> : selectedId ? 'Save Changes' : 'Create Party'}
                </button>
                {selectedId && (
                  <button
                    className="btn btn-danger"
                    onClick={() => {
                      confirmDlg.ask(`Delete "${form.name}"? This only works if it has no transaction history.`, () => deleteMutation.mutate());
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